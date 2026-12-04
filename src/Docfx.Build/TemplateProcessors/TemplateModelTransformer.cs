// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Web;
using Docfx.Common;
using Docfx.Plugins;
using HtmlAgilityPack;

namespace Docfx.Build.Engine;

public class TemplateModelTransformer
{
    private const string GlobalVariableKey = "__global";
    private const string LangKey = "_lang";
    private const int MaxInvalidXrefMessagePerFile = 10;

    private readonly DocumentBuildContext _context;
    private readonly ApplyTemplateSettings _settings;
    private readonly TemplateCollection _templateCollection;
    private readonly RendererLoader _rendererLoader;
    private readonly IDictionary<string, object> _globalVariables;
    private readonly ConcurrentDictionary<string, IDictionary<string, object>> _localeGlobalVariables = new(StringComparer.OrdinalIgnoreCase);

    public TemplateModelTransformer(DocumentBuildContext context, TemplateCollection templateCollection, ApplyTemplateSettings settings, IDictionary<string, object> globals)
    {
        ArgumentNullException.ThrowIfNull(context);

        _context = context;
        _templateCollection = templateCollection;
        _settings = settings;
        _globalVariables = globals;
        _rendererLoader = new RendererLoader(templateCollection.Reader, templateCollection.MaxParallelism);
    }

    /// <summary>
    /// Must guarantee thread safety
    /// </summary>
    /// <param name="item"></param>
    /// <returns></returns>
    internal ManifestItem Transform(InternalManifestItem item)
    {
        if (item?.Content == null)
        {
            throw new ArgumentNullException(nameof(item), "Content for item.Model should not be null!");
        }

        var model = ConvertObjectToDictionary(item.Content);
        AppendGlobalMetadata(model);
        TextDirection.AppendTo(model);
        var monikers = AppendMonikers(model, item);

        if (_settings.Options.HasFlag(ApplyTemplateOptions.ExportRawModel))
        {
            ExportModel(model, item.FileWithoutExtension, _settings.RawModelExportSettings);
        }

        // The group the file was collected for in a one-round build, the one of the round
        // otherwise
        var fileGroup = _context.GetFileGroup(item.Key);
        var manifestItem = new ManifestItem
        {
            Type = item.DocumentType,
            SourceRelativePath = item.LocalPathFromRoot,
            Metadata = item.Metadata,
            Version = fileGroup?.Group?.Name ?? _context.VersionName,
            Group = fileGroup?.Group?.Name ?? _context.GroupInfo?.Name,
            Monikers = monikers,
        };

        // 1. process resource
        if (item.ResourceFile != null)
        {
            // Resource file has already been processed in its plugin
            var ofi = new OutputFileInfo
            {
                RelativePath = item.ResourceFile,
                LinkToPath = GetLinkToPath(item.ResourceFile),
            };
            manifestItem.Output.Add("resource", ofi);
        }

        // 2. process model
        var templateBundle = _templateCollection[item.DocumentType];
        if (templateBundle == null)
        {
            return manifestItem;
        }

        var unresolvedXRefs = new List<XRefDetails>();

        // Must convert to JObject first as we leverage JsonProperty as the property name for the model
        foreach (var template in templateBundle.Templates)
        {
            if (template.Renderer == null)
            {
                continue;
            }

            var extension = template.Extension;
            string outputFile = item.FileWithoutExtension + extension;
            object viewModel;
            try
            {
                viewModel = template.TransformModel(model);
            }
            catch (Exception e)
            {
                string message;
                if (_settings.DebugMode)
                {
                    // save raw model for further investigation:
                    var rawModelPath = ExportModel(model, item.FileWithoutExtension, _settings.RawModelExportSettingsForDebug);
                    message = $"Error transforming model \"{rawModelPath}\" generated from \"{item.LocalPathFromRoot}\" using \"{template.ScriptName}\". {e.Message}";
                }
                else
                {
                    message = $"Error transforming model generated from \"{item.LocalPathFromRoot}\" using \"{template.ScriptName}\". To get the detailed raw model, please run docfx with debug mode --debug. {e.Message} ";
                }

                Logger.LogError(message, code: ErrorCodes.Template.ApplyTemplatePreprocessorError);
                throw new DocumentException(message, e);
            }

            string result;
            try
            {
                result = template.Transform(viewModel);
            }
            catch (Exception e)
            {
                string message;
                if (_settings.DebugMode)
                {
                    // save view model for further investigation:
                    var viewModelPath = ExportModel(viewModel, outputFile, _settings.ViewModelExportSettingsForDebug);
                    message = $"Error applying template \"{template.Name}\" to view model \"{viewModelPath}\" generated from \"{item.LocalPathFromRoot}\". {e.Message}";
                }
                else
                {
                    message = $"Error applying template \"{template.Name}\" generated from \"{item.LocalPathFromRoot}\". To get the detailed view model, please run docfx with debug mode --debug. {e.Message}";
                }

                Logger.LogError(message, code: ErrorCodes.Template.ApplyTemplateRendererError);
                throw new DocumentException(message, e);
            }

            if (_settings.Options.HasFlag(ApplyTemplateOptions.ExportViewModel))
            {
                ExportModel(viewModel, outputFile, _settings.ViewModelExportSettings);
            }

            if (_settings.Options.HasFlag(ApplyTemplateOptions.TransformDocument))
            {
                if (string.IsNullOrWhiteSpace(result) && _settings.DebugMode)
                {
                    ExportModel(viewModel, outputFile, _settings.ViewModelExportSettingsForDebug);
                }

                TransformDocument(result ?? string.Empty, extension, _context, outputFile, manifestItem, out List<XRefDetails> invalidXRefs);
                unresolvedXRefs.AddRange(invalidXRefs);
                Logger.LogDiagnostic($"Transformed model \"{item.LocalPathFromRoot}\" to \"{outputFile}\".");
            }
        }

        item.Content = null;

        LogInvalidXRefs(unresolvedXRefs);

        return manifestItem;
    }

    private static void LogInvalidXRefs(List<XRefDetails> unresolvedXRefs)
    {
        if (unresolvedXRefs == null || unresolvedXRefs.Count == 0)
        {
            return;
        }

        var distinctUids = unresolvedXRefs.Select(i => i.RawSource ?? i.Uid).Distinct().Select(s => $"\"{HttpUtility.HtmlDecode(s)}\"").ToList();
        Logger.LogWarning(
            $"{distinctUids.Count} invalid cross reference(s) {distinctUids.ToDelimitedString(", ")}.",
            code: WarningCodes.Build.UidNotFound);
        foreach (var group in unresolvedXRefs.GroupBy(i => i.SourceFile))
        {
            // For each source file, print the first 10 invalid cross reference
            var details = group.Take(MaxInvalidXrefMessagePerFile).Select(i => $"\"{HttpUtility.HtmlDecode(i.RawSource ?? i.Uid)}\" in line {i.SourceStartLineNumber}").Distinct().ToList();
            var prefix = details.Count > MaxInvalidXrefMessagePerFile ? $"top {MaxInvalidXrefMessagePerFile} " : string.Empty;
            var message = $"Details for {prefix}invalid cross reference(s): {details.ToDelimitedString(", ")}";

            if (group.Key != null)
            {
                Logger.LogInfo(message, file: group.Key);
            }
            else
            {
                Logger.LogInfo(message);
            }
        }
    }

    private string GetLinkToPath(string fileName)
    {
        if (EnvironmentContext.FileAbstractLayerImpl == null)
        {
            return null;
        }
        string pp;
        try
        {
            pp = ((FileAbstractLayer)EnvironmentContext.FileAbstractLayerImpl).GetOutputPhysicalPath(fileName);
        }
        catch (FileNotFoundException)
        {
            pp = ((FileAbstractLayer)EnvironmentContext.FileAbstractLayerImpl).GetPhysicalPath(fileName);
        }
        var expandPP = Path.GetFullPath(Environment.ExpandEnvironmentVariables(pp));
        var outputPath = Path.GetFullPath(_context.BuildOutputFolder);
        if (expandPP.Length > outputPath.Length &&
            (expandPP[outputPath.Length] == '\\' || expandPP[outputPath.Length] == '/') &&
            FilePathComparer.OSPlatformSensitiveStringComparer.Equals(outputPath, expandPP.Remove(outputPath.Length)))
        {
            return null;
        }
        else
        {
            return pp;
        }
    }

    /// <summary>
    /// Adds the <c>monikers</c> of the page to its model and returns them: the monikers the
    /// <c>monikerRange</c> map assigns its file by its path, unioned with the ones its zones
    /// cover, in the order they first appear — as registered on the build context, computed
    /// once per page before the templates run. Nothing is added when the model already has
    /// monikers, or when the page covers none — the zones are not evaluated without a
    /// moniker definition.
    /// </summary>
    private List<string> AppendMonikers(IDictionary<string, object> model, InternalManifestItem item)
    {
        if (model.ContainsKey(MonikerZones.MonikersKey))
        {
            return model.TryGetValue(MonikerZones.MonikersKey, out var existing) && existing is List<string> monikers ? monikers : null;
        }

        if (_context.GetFileMonikers(item.Key)?.ToList() is { Count: > 0 } fileMonikers)
        {
            model[MonikerZones.MonikersKey] = fileMonikers;
            return fileMonikers;
        }

        return null;
    }

    private void AppendGlobalMetadata(IDictionary<string, object> model)
    {
        if (_globalVariables == null)
        {
            return;
        }

        if (model.ContainsKey(GlobalVariableKey))
        {
            Logger.LogWarning($"Data model contains key {GlobalVariableKey}, {GlobalVariableKey} is to keep system level global metadata and is not allowed to overwrite. The {GlobalVariableKey} property inside data model will be ignored.");
        }

        model[GlobalVariableKey] = new Dictionary<string, object>(GetGlobalVariables(model));
    }

    /// <summary>
    /// The global variables of a page: the UI strings of the build, or the UI strings of the
    /// locale of the page when the template defines them — a
    /// <c>token.&lt;locale&gt;.json</c> next to its <c>token.json</c>, e.g. <c>token.ja.json</c>
    /// for a page whose <c>_lang</c> is <c>ja</c>, which overrides the strings it defines.
    /// </summary>
    private IDictionary<string, object> GetGlobalVariables(IDictionary<string, object> model)
    {
        if (model.TryGetValue(LangKey, out var value) && value is string { Length: > 0 } locale)
        {
            return _localeGlobalVariables.GetOrAdd(locale, LoadLocaleGlobalVariables);
        }

        return _globalVariables;

        IDictionary<string, object> LoadLocaleGlobalVariables(string lang)
        {
            var tokens = TemplateProcessorUtility.LoadLocaleTokens(_templateCollection.Reader, lang);
            if (tokens is not { Count: > 0 })
            {
                return _globalVariables;
            }

            var merged = new Dictionary<string, object>(_globalVariables);
            foreach (var (key, value) in tokens)
            {
                merged[key] = value;
            }
            return merged;
        }
    }

    private static IDictionary<string, object> ConvertObjectToDictionary(object model)
    {
        if (model is IDictionary<string, object> dictionary)
        {
            return dictionary;
        }

        if (ConvertToObjectHelper.ConvertStrongTypeToObject(model) is not IDictionary<string, object> objectModel)
        {
            throw new ArgumentException("Only object model is supported for template transformation.");
        }

        return objectModel;
    }

    private static string ExportModel(object model, string modelFileRelativePath, ExportSettings settings)
    {
        if (model == null)
        {
            return null;
        }
        var outputFolder = settings.OutputFolder ?? string.Empty;
        var modelPath = Path.GetFullPath(Path.Combine(outputFolder, settings.PathRewriter(modelFileRelativePath)));

        JsonUtility.Serialize(modelPath, model, indented: true);
        return StringExtension.ToDisplayPath(modelPath);
    }

    private void TransformDocument(string result, string extension, IDocumentBuildContext context, string destFilePath, ManifestItem manifestItem, out List<XRefDetails> unresolvedXRefs)
    {
        unresolvedXRefs = [];
        using (var stream = EnvironmentContext.FileAbstractLayer.Create(destFilePath))
        {
            using var sw = new StreamWriter(stream);
            if (extension.Equals(".html", StringComparison.OrdinalIgnoreCase))
            {
                TransformHtml(context, result, manifestItem.SourceRelativePath, destFilePath, manifestItem.Version, sw, out unresolvedXRefs);
            }
            else
            {
                sw.Write(result);
            }
        }

        var ofi = new OutputFileInfo
        {
            RelativePath = destFilePath,
            LinkToPath = GetLinkToPath(destFilePath),
        };
        manifestItem.Output.Add(extension, ofi);
    }

    private void TransformHtml(IDocumentBuildContext context, string html, string sourceFilePath, string destFilePath, string group, StreamWriter outputWriter, out List<XRefDetails> unresolvedXRefs)
    {
        // Update href and xref
        HtmlDocument document = new();
        document.LoadHtml(html);

        unresolvedXRefs = [];
        TransformXrefInHtml(context, sourceFilePath, destFilePath, group, document.DocumentNode, unresolvedXRefs);
        TransformLinkInHtml(context, sourceFilePath, destFilePath, document.DocumentNode);

        document.Save(outputWriter);
    }

    private void TransformXrefInHtml(IDocumentBuildContext context, string sourceFilePath, string destFilePath, string group, HtmlNode node, List<XRefDetails> unresolvedXRefs)
    {
        var xrefLinkNodes = node.SelectNodes("//a[starts-with(@href, 'xref:')]");
        if (xrefLinkNodes != null)
        {
            foreach (var xref in xrefLinkNodes)
            {
                TransformXrefLink(xref, context);
            }
        }

        var xrefNodes = node.SelectNodes("//xref");
        var hasResolved = false;
        if (xrefNodes != null)
        {
            foreach (var xref in xrefNodes)
            {
                var (resolved, warn) = UpdateXref(xref, context, "csharp", group, out var xrefDetails);
                if (warn)
                {
                    unresolvedXRefs.Add(xrefDetails);
                }
                hasResolved = hasResolved || resolved;
            }
        }

        if (hasResolved)
        {
            // transform again as the resolved content may also contain xref to resolve
            TransformXrefInHtml(context, sourceFilePath, destFilePath, group, node, unresolvedXRefs);
        }
    }

    private void TransformLinkInHtml(IDocumentBuildContext context, string sourceFilePath, string destFilePath, HtmlNode node)
    {
        var srcNodes = node.SelectNodes("//*/@src");
        if (srcNodes != null)
        {
            foreach (var link in srcNodes)
            {
                UpdateHref(link, "src", context, sourceFilePath, destFilePath);
            }
        }

        var hrefNodes = node.SelectNodes("//*/@href");
        if (hrefNodes != null)
        {
            foreach (var link in hrefNodes)
            {
                UpdateHref(link, "href", context, sourceFilePath, destFilePath);
            }
        }
    }

    private static void TransformXrefLink(HtmlNode node, IDocumentBuildContext context)
    {
        var convertedNode = XRefDetails.ConvertXrefLinkNodeToXrefNode(node);
        node.ParentNode.ReplaceChild(convertedNode, node);
    }

    private (bool resolved, bool warn) UpdateXref(HtmlNode node, IDocumentBuildContext context, string language, string group, out XRefDetails xref)
    {
        xref = XRefDetails.From(node);
        XRefSpec xrefSpec = null;
        if (!string.IsNullOrEmpty(xref.Uid))
        {
            // Resolve external xref map first, and then internal xref map.
            // Internal one overrides external one. In a one-round build, the uid resolves
            // from the group of the page first, then from the default group.
            xrefSpec = _context.GetXrefSpec(HttpUtility.HtmlDecode(xref.Uid), group);
            xref.ApplyXrefSpec(xrefSpec);
        }

        var renderer = xref.TemplatePath == null ? null : _rendererLoader.Load(xref.TemplatePath);
        var (convertedNode, resolved) = xref.ConvertToHtmlNode(language, renderer);
        node.ParentNode.ReplaceChild(convertedNode, node);
        var warn = xrefSpec == null && xref.ThrowIfNotResolved;
        return (resolved, warn);
    }

    private void UpdateHref(HtmlNode link, string attribute, IDocumentBuildContext context, string sourceFilePath, string destFilePath)
    {
        var originalHref = link.GetAttributeValue(attribute, null);
        var path = UriUtility.GetPath(originalHref);
        var anchorFromNode = link.GetAttributeValue("anchor", null);
        var segments = anchorFromNode ?? UriUtility.GetQueryStringAndFragment(originalHref);
        link.Attributes.Remove("anchor");

        // The view of a link, e.g. `?view=net-8.0`, tells the moniker selection of the
        // target page which moniker it applies to: check it against the moniker definition
        ValidateViewMoniker(link, segments, sourceFilePath);

        if (RelativePath.TryParse(path) == null)
        {
            if (!string.IsNullOrEmpty(anchorFromNode))
            {
                link.SetAttributeValue(attribute, originalHref + anchorFromNode);
            }
            return;
        }
        var fli = new FileLinkInfo(sourceFilePath, destFilePath, path, context);

        // fragment and query in original href takes precedence over the one from hrefGenerator
        var href = _settings.HrefGenerator?.GenerateHref(fli);
        link.SetAttributeValue(
            attribute,
            href == null ? fli.Href + segments : UriUtility.MergeHref(href, segments));
    }

    /// <summary>
    /// Reports a `view` query string of a link that the moniker definition doesn't contain,
    /// e.g. <c>?view=net-9.0</c> for a definition of <c>net-7.0</c> and <c>net-8.0</c>: the
    /// reader's moniker selection of the target page would not follow the link.
    /// </summary>
    private void ValidateViewMoniker(HtmlNode link, string segments, string sourceFilePath)
    {
        var definition = _context.MonikerDefinition;
        if (definition == null || string.IsNullOrEmpty(segments))
        {
            return;
        }

        var view = GetView(segments);
        if (view == null)
        {
            return;
        }

        if (definition.Monikers.Any(moniker => string.Equals(moniker.MonikerName, view, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var file = link.GetAttributeValue("sourceFile", null) ?? sourceFilePath;
        var line = link.GetAttributeValue("sourceStartLineNumber", 0);
        Logger.LogWarning(
            $"The view \"{view}\" of the link is not a moniker the moniker definition contains.",
            null,
            file,
            line > 0 ? line.ToString() : null,
            WarningCodes.Build.UndefinedViewMoniker);
    }

    /// <summary>
    /// The value of the `view` parameter of a query string, e.g. `net-8.0` for
    /// <c>?view=net-8.0</c>. Null when the query string has none.
    /// </summary>
    private static string GetView(string segments)
    {
        var parameters = HttpUtility.UrlDecode(UriUtility.GetQueryString(segments));
        if (string.IsNullOrEmpty(parameters))
        {
            return null;
        }

        foreach (var parameter in parameters.TrimStart('?').Split('&'))
        {
            var index = parameter.IndexOf('=');
            if (index > 0 && parameter[..index].Equals("view", StringComparison.OrdinalIgnoreCase))
            {
                return parameter[(index + 1)..];
            }
        }

        return null;
    }
}

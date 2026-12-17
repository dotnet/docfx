// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;

using Docfx.Common;
using Docfx.DataContracts.Common;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

internal class ManifestProcessor
{
    private readonly List<ManifestItemWithContext> _manifestWithContext;
    private readonly DocumentBuildContext _context;
    private readonly TemplateProcessor _templateProcessor;
    private readonly IDictionary<string, object> _globalMetadata;

    public ManifestProcessor(List<ManifestItemWithContext> manifestWithContext, DocumentBuildContext context, TemplateProcessor templateProcessor)
    {
        ArgumentNullException.ThrowIfNull(manifestWithContext);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(templateProcessor);

        _manifestWithContext = manifestWithContext;
        _context = context;
        _templateProcessor = templateProcessor;

        // E.g. we can set TOC model to be globally shared by every data model
        // Make sure it is single thread
        _globalMetadata = _templateProcessor.Tokens?.ToDictionary(pair => pair.Key, pair => (object)pair.Value)
            ?? [];
    }

    public void Process()
    {
        UpdateTocName();

        UpdateContext();

        // Afterwards, m.Item.Model.Content is always IDictionary
        NormalizeToObject();

        RegisterPageMonikers();

        // The one-shot topic divergence: the files the routes publish at one path with
        // exclusive monikers merge into one page, before anything resolves through the
        // file map or transforms the models
        TopicDivergence.Merge(_manifestWithContext, _context);

        // Run getOptions from Template and feed options back to context
        // Template can feed back xref map, actually, the anchor # location can only be determined in template
        FeedOptions();

        UpdateHref();

        // Afterwards, m.Item.Model.Content is always IDictionary
        ApplySystemMetadata();

        foreach (var item in ProcessTemplate())
        {
            _context.ManifestItems.Add(item);
        }
    }

    private void UpdateContext()
    {
        _context.ResolveExternalXRefSpec();
    }

    /// <summary>
    /// Registers the monikers each page covers, for the TOC entries that link to the pages
    /// and for the models of the pages: the monikers the <c>monikerRange</c> map assigns its
    /// file by its path, unioned with the ones its moniker zones evaluate to. A page whose
    /// zones are all dropped and whose file the map doesn't match covers no moniker: it is
    /// registered with an empty list, so that the TOC can tell it from a page without zones,
    /// which is registered not at all.
    /// </summary>
    private void RegisterPageMonikers()
    {
        if (_context.MonikerDefinition == null)
        {
            return;
        }

        foreach (var m in _manifestWithContext)
        {
            List<string> monikers = null;

            // The monikers the monikerRange map assigns the file of the page, by its path
            if (_context.MonikerRangeMap?.GetMonikers(m.Item.LocalPathFromRoot) is { Count: > 0 } fileMonikers)
            {
                monikers = fileMonikers;
            }

            if (m.Item.Content is IDictionary<string, object> model
                && model.TryGetValue(DataContracts.Common.Constants.PropertyName.Conceptual, out var content)
                && content is string html)
            {
                if (MonikerZones.GetMonikers(html) is { Count: > 0 } zones)
                {
                    monikers ??= [];
                    foreach (var name in zones)
                    {
                        if (!monikers.Contains(name))
                        {
                            monikers.Add(name);
                        }
                    }
                }
                else if (monikers == null && HasZonesInSource(m.FileModel))
                {
                    // Every zone of the page is dropped: the page covers no moniker, its
                    // remaining content is the one outside the zones
                    monikers = [];
                }
            }

            if (monikers != null)
            {
                _context.FileMonikers[m.FileModel.Key] = monikers;
            }
        }

        static bool HasZonesInSource(FileModel fileModel)
        {
            var path = fileModel.OriginalFileAndType.FullPath;
            return File.Exists(path) && MonikerZones.HasZones(File.ReadAllText(path));
        }
    }

    private void NormalizeToObject()
    {
        Logger.LogVerbose("Normalizing all the object to weak type");

        _manifestWithContext.RunAll(m =>
        {
            using (new LoggerFileScope(m.FileModel.LocalPathFromRoot))
            {
                var model = m.Item.Content;
                // Change file model to weak type
                // Go through the convert even if it is IDictionary as the inner object might be of strong type
                var modelAsObject = model == null ? new Dictionary<string, object>() : ConvertToObjectHelper.ConvertStrongTypeToObject(model);
                if (modelAsObject is IDictionary<string, object>)
                {
                    m.Item.Content = modelAsObject;
                }
                else
                {
                    Logger.LogWarning("Input model is not an Object model, it will be wrapped into an Object model. Please use --exportRawModel to view the wrapped model");
                    m.Item.Content = new Dictionary<string, object>
                    {
                        ["model"] = modelAsObject
                    };
                }
            }
        },
        _context.MaxParallelism,
        _context.CancellationToken);
    }

    private void FeedOptions()
    {
        Logger.LogVerbose("Feeding options from template...");
        _manifestWithContext.RunAll(m =>
        {
            if (m.TemplateBundle == null)
            {
                return;
            }

            using (new LoggerFileScope(m.FileModel.LocalPathFromRoot))
            {
                Logger.LogDiagnostic($"Feed options from template for {m.Item.DocumentType}...");
                m.Options = m.TemplateBundle.GetOptions(m.Item, _context);
                if (m.Options?.Bookmarks != null)
                {
                    foreach (var pair in m.Options.Bookmarks)
                    {
                        _context.RegisterXrefSpecBookmark(pair.Key, pair.Value, _context.GetFileGroup(m.Item.Key)?.Group?.Name);
                    }
                }
            }
        },
        _context.MaxParallelism,
        _context.CancellationToken);
    }

    private void UpdateHref()
    {
        Logger.LogVerbose("Updating href...");
        _manifestWithContext.RunAll(m =>
        {
            using (new LoggerFileScope(m.FileModel.LocalPathFromRoot))
            {
                Logger.LogDiagnostic($"Plug-in {m.Processor.Name}: Updating href...");
                m.Processor.UpdateHref(m.FileModel, _context);

                // reset model after updating href
                m.Item.Content = m.FileModel.Content;
            }
        },
        _context.MaxParallelism,
        _context.CancellationToken);
    }

    private void ApplySystemMetadata()
    {
        Logger.LogVerbose("Applying system metadata to manifest...");

        // Add system attributes
        var systemMetadataGenerator = new SystemMetadataGenerator(_context);

        var sharedObjects = new ConcurrentDictionary<string, object>();

        _manifestWithContext.RunAll(m =>
        {
            if (m.FileModel.Type != DocumentType.Article)
            {
                return;
            }
            using (new LoggerFileScope(m.FileModel.LocalPathFromRoot))
            {
                Logger.LogDiagnostic("Generating system metadata...");

                // TODO: use weak type for system attributes from the beginning
                var systemAttrs = systemMetadataGenerator.Generate(m.Item);
                var metadata = (IDictionary<string, object>)ConvertToObjectHelper.ConvertStrongTypeToObject(systemAttrs);
                var model = (IDictionary<string, object>)ConvertToObjectHelper.ConvertStrongTypeToObject(m.Item.Content);
                m.Item.Content = model;

                foreach (var (key, value) in metadata.OrderBy(item => item.Key))
                {
                    model[key] = value;
                }

                Logger.LogDiagnostic($"Load shared model from template for {m.Item.DocumentType}...");
                if (m.Options?.IsShared == true)
                {
                    // Take a snapshot of current model as shared object
                    sharedObjects[m.Item.Key] = new Dictionary<string, object>(model);
                }
            }
        },
        _context.MaxParallelism,
        _context.CancellationToken);

        _globalMetadata["_shared"] = sharedObjects;
    }

    private List<ManifestItem> ProcessTemplate()
    {
        // processor to add global variable to the model
        return _templateProcessor.Process(_manifestWithContext.Select(s => s.Item).ToList(), _context.ApplyTemplateSettings, _globalMetadata);
    }

    private void UpdateTocName()
    {
        var titles = (
            from item in _manifestWithContext
            let title = GetTitle(item)
            where !string.IsNullOrEmpty(title)
            group title
            by item.FileModel.Key).ToDictionary(g => g.Key, g => g.First());

        foreach (var item in _manifestWithContext)
        {
            if (item.FileModel.Content is not TocItemViewModel toc)
                continue;

            UpdateTocNameCore(toc.Items);
        }

        void UpdateTocNameCore(List<TocItemViewModel> items)
        {
            if (items is null)
                return;

            foreach (var node in items)
            {
                if (string.IsNullOrEmpty(node.Name))
                {
                    // Try to get title from href
                    if (node.Href is not null && titles.TryGetValue(UriUtility.GetPath(node.Href), out var title))
                        node.Name = title;
                    // If topicUid exists. Name is resolved by TocDocumentProcessor
                    else if (node.TopicUid != null)
                    {
                    }
                    else
                        Logger.LogWarning(
                            $"TOC item ({node}) with empty name found. Missing a name?",
                            code: WarningCodes.Build.EmptyTocItemName);
                }

                UpdateTocNameCore(node.Items);
            }
        }

        string GetTitle(ManifestItemWithContext item)
        {
            return item.FileModel.Content is Dictionary<string, object> dict &&
                dict.TryGetValue("title", out var title) &&
                title is string result ? result : null;
        }
    }
}

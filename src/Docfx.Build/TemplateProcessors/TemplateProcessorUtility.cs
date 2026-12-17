// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Docfx.Common;

namespace Docfx.Build.Engine;

public static class TemplateProcessorUtility
{
    private const string TokenFileName = "token.json";

    public static IDictionary<string, string> LoadTokens(ResourceFileReader resource)
    {
        if (resource is CompositeResourceReader compositeResourceReader)
        {
            return Merge(compositeResourceReader.Select(reader => LoadCore(reader, TokenFileName)));
        }

        return LoadCore(resource, TokenFileName);
    }

    /// <summary>
    /// Loads the UI strings of a locale, from a <c>token.&lt;locale&gt;.json</c> of the template,
    /// e.g. <c>token.ja.json</c> for the locale <c>ja</c>. The file name is also tried in lower
    /// case, for a locale like <c>zh-CN</c>. Returns null when the template defines no strings
    /// for the locale: the strings of <see cref="LoadTokens"/> apply.
    /// </summary>
    public static IDictionary<string, string> LoadLocaleTokens(ResourceFileReader resource, string locale)
    {
        ArgumentException.ThrowIfNullOrEmpty(locale);

        if (LoadLocale(resource, locale) is { Count: > 0 } tokens)
        {
            return tokens;
        }

        var lowerInvariant = locale.ToLowerInvariant();
        return lowerInvariant == locale ? null : LoadLocale(resource, lowerInvariant);

        static IDictionary<string, string> LoadLocale(ResourceFileReader resource, string locale)
        {
            if (resource is CompositeResourceReader compositeResourceReader)
            {
                return Merge(compositeResourceReader.Select(reader => LoadCore(reader, $"token.{locale}.json")));
            }

            return LoadCore(resource, $"token.{locale}.json");
        }
    }

    private static Dictionary<string, string> LoadCore(ResourceFileReader resource, string fileName)
    {
        var tokenJson = resource.GetResource(fileName);
        if (string.IsNullOrEmpty(tokenJson))
        {
            if (fileName != TokenFileName)
            {
                return null;
            }

            // also load `global.json` for backward compatibility
            // TODO: remove this
            tokenJson = resource.GetResource("global.json");
            if (string.IsNullOrEmpty(tokenJson))
            {
                return null;
            }
        }

        return JsonUtility.FromJsonString<Dictionary<string, string>>(tokenJson);
    }

    private static Dictionary<string, string> Merge(IEnumerable<Dictionary<string, string>> items)
    {
        var result = new Dictionary<string, string>();
        foreach (var item in items)
        {
            if (item != null)
            {
                foreach (var (key, value) in item)
                {
                    result[key] = value;
                }
            }
        }
        return result;
    }
}

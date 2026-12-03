// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Docfx.Common;

namespace Docfx.Build.Engine;

/// <summary>
/// Resolves the text direction of pages, to render right-to-left languages such as Arabic, Hebrew and Persian.
/// </summary>
internal static class TextDirection
{
    /// <summary>The text direction of the pages, <c>rtl</c> or <c>ltr</c>.</summary>
    public const string DirKey = "_dir";

    /// <summary>Set to <c>true</c> for right-to-left pages, for templates that can't compare strings.</summary>
    public const string IsRtlKey = "_isRtl";

    private const string LangKey = "_lang";
    private const string Rtl = "rtl";
    private const string Ltr = "ltr";

    // Languages whose default script is right-to-left, from the culture data of ICU.
    // docfx runs in globalization-invariant mode, where this data is not available.
    private static readonly HashSet<string> s_rightToLeftLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        // Arabic
        "ar", "ara", "ars",
        // Aramaic, Avestan
        "arc", "ae",
        // Baluchi
        "bal", "bcc", "bqi",
        // Brahui
        "brh",
        // Kurdish
        "ckb",
        // Divehi
        "dv", "div",
        // Persian, Dari
        "fa", "fas", "per", "prs",
        // Gilaki
        "glk",
        // Hebrew, Yiddish
        "he", "heb", "iw", "yi", "yid",
        // Kashmiri, Khowar
        "kas", "ks", "khw",
        // Luri
        "lrc",
        // Mazanderani
        "mzn",
        // N'Ko
        "nqo",
        // Pashto
        "ps", "pus",
        // Western Punjabi
        "pnb",
        // Rohingya
        "rhg",
        // Sindhi, Saraiki
        "sd", "snd", "skr",
        // Syriac
        "syr",
        // Uyghur
        "ug", "uig",
        // Urdu
        "ur", "urd",
    };

    // Scripts that are written right-to-left
    private static readonly HashSet<string> s_rightToLeftScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Adlm", "Arab", "Hebr", "Mand", "Nkoo", "Rohg", "Samr", "Syrc", "Thaa",
    };

    /// <summary>
    /// Reports an invalid <c>_dir</c> in the global metadata of a docset once and removes it.
    /// The direction of the pages is determined from their own metadata by
    /// <see cref="AppendTo(IDictionary{string, object})"/>.
    /// </summary>
    public static ImmutableDictionary<string, object> RemoveInvalidDir(ImmutableDictionary<string, object> metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        if (metadata.TryGetValue(DirKey, out var value) && value is string { Length: > 0 } dir && !IsDirection(dir))
        {
            Logger.LogWarning(
                $"Invalid value \"{dir}\" for {DirKey}, expected \"{Rtl}\" or \"{Ltr}\".",
                code: WarningCodes.Build.InvalidTextDirection);

            return metadata.Remove(DirKey);
        }

        return metadata;
    }

    /// <summary>
    /// Adds <c>_dir</c> to the model of a page when it is right-to-left or <c>_dir</c> is set
    /// explicitly, and <c>_isRtl</c> when it is right-to-left. Other pages are not changed:
    /// they keep the browser default and get no <c>dir</c> attribute.
    /// </summary>
    /// <remarks>
    /// The direction is determined from the metadata of the page, which has the metadata of
    /// its file and its YAML header merged into the global metadata. A page that is written
    /// in another language than the docset is laid out in its own direction.
    /// </remarks>
    public static void AppendTo(IDictionary<string, object> model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var direction = Resolve(model.TryGetValue(DirKey, out var dir) ? dir as string : null, model.TryGetValue(LangKey, out var lang) ? lang as string : null);
        if (direction is null)
        {
            model.Remove(DirKey);
        }
        else
        {
            model[DirKey] = direction;
        }
        if (direction == Rtl)
        {
            model[IsRtlKey] = true;
        }
        else
        {
            model.Remove(IsRtlKey);
        }
    }

    /// <summary>
    /// Returns the direction given by <paramref name="dir"/>, or <c>rtl</c> when <paramref name="lang"/>
    /// is a right-to-left language such as Arabic, Hebrew or Persian. Returns null for other
    /// languages, so that the page keeps the browser default. An invalid <paramref name="dir"/>
    /// is reported and treated as not set.
    /// </summary>
    public static string Resolve(string dir, string lang)
    {
        if (IsDirection(dir))
        {
            return dir.Equals(Rtl, StringComparison.OrdinalIgnoreCase) ? Rtl : Ltr;
        }

        if (!string.IsNullOrEmpty(dir))
        {
            Logger.LogWarning(
                $"Invalid value \"{dir}\" for {DirKey}, expected \"{Rtl}\" or \"{Ltr}\".",
                code: WarningCodes.Build.InvalidTextDirection);
        }

        return IsRightToLeft(lang) ? Rtl : null;
    }

    private static bool IsDirection(string dir)
    {
        return dir is not null && (dir.Equals(Rtl, StringComparison.OrdinalIgnoreCase) || dir.Equals(Ltr, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a language tag is right-to-left, e.g. <c>fa</c>, <c>ar-SA</c> or <c>pa-Arab</c>.
    /// The script decides when the tag has one, otherwise the language does.
    /// </summary>
    public static bool IsRightToLeft(string lang)
    {
        if (string.IsNullOrEmpty(lang))
        {
            return false;
        }

        var subtags = lang.Split('-', '_');

        // The script subtag is the first subtag after the language that has four letters
        var script = subtags.Skip(1).FirstOrDefault(s => s.Length == 4 && s.All(char.IsAsciiLetter));
        return script is null
            ? s_rightToLeftLanguages.Contains(subtags[0])
            : s_rightToLeftScripts.Contains(script);
    }
}

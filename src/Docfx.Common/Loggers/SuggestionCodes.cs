// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Docfx.Common;

public static class SuggestionCodes
{
    public static class Build
    {
        public const string EmptyInputFiles = "EmptyInputFiles";
        public const string EmptyInputContents = "EmptyInputContents";
    }

    public static class Versioning
    {
        /// <summary>
        /// Pages of the default group that are missing from another version or locale group.
        /// </summary>
        public const string MissingPages = "MissingPages";

        /// <summary>
        /// Pages of a version or locale that are served untranslated from a fallback folder.
        /// </summary>
        public const string UntranslatedPages = "UntranslatedPages";
    }
}

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using Docfx.Plugins;

namespace Docfx.Build.Engine;

/// <summary>
/// The group a file of a one-round build belongs to: the group of the build it was
/// collected for, with the metadata its files are loaded with and the root TOC of the
/// group. Null for a file that belongs to no group.
/// </summary>
/// <param name="Group">The group of the build the file was collected for, or null.</param>
/// <param name="Metadata">The metadata the files of the group are loaded with.</param>
/// <param name="RootTocPath">The root TOC path of the group.</param>
internal sealed record FileGroup(GroupInfo Group, ImmutableDictionary<string, object> Metadata, string RootTocPath);

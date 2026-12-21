# Config Reference

The `docfx.json` file indicates that the directory is the root of a docfx project.

> [!IMPORTANT]
> All relative paths specified in config file are relative to the location of `docfx.json`

```json
{
  "build": { },
  "metadata": { },
  "pdf": { }
}
```

## Global properties

## `rules`

Overrides default log message severity level. Key is the log code, supported values are `verbose`, `info`, `suggestion`, `warning`, `error`:

```json
{
  "rules": {
    "InvalidHref": "info"
  }
}
```

## `assemblyUids`

The assemblies whose APIs carry the assembly they are declared in as a component of their UID, separated
from the namespace qualified name by `::`. Use it when a single docfx project documents several assemblies
that share namespaces, which would otherwise produce colliding UIDs. Assemblies that are not listed are
left unchanged.

An array qualifies each assembly by its own name:

```json
{
  "assemblyUids": [ "MyLib", "MyLib.Ef8" ],
  "metadata": [
    { "src": [ "src/MyLib/MyLib.csproj" ],         "dest": "api/core" },
    { "src": [ "src/MyLib.Ef8/MyLib.Ef8.csproj" ], "dest": "api/ef8" }
  ]
}
```

`MyLib.Widget` from `MyLib.dll` gets the UID `MyLib::MyLib.Widget` and the same type name from
`MyLib.Ef8.dll` gets `MyLib.Ef8::MyLib.Widget`, so each keeps its own page, TOC entry and cross
references. In the output file name the `::` becomes `--`, as `:` is not a legal file name character:
`MyLib--MyLib.Widget.html`.

An object names the component to use instead, where `null` means the assembly's own name:

```json
{
  "assemblyUids": {
    "MyLib": null,
    "MyLib.Ef8": "Ef8"
  }
}
```

A component may contain letters, digits, underscores and dashes, separated by dots, e.g. `MyLib.Tools`,
`my-lib` or `net8.0`. Unlike a namespace, it may start with a digit, and it is never displayed as part of
a namespace — see [`assemblyLabel`](#assemblylabel) for how the assembly is shown.

**It is a project level setting, not a per `metadata` entry one, and it has to be.** An entry mints UIDs
not only for the APIs it documents but also for the APIs it *references*, and those must come out
identical to the UIDs produced by the entry that documents them, or the links break — so every entry has
to agree on which assemblies are qualified. Declaring the same assembly twice with different components is
reported as an `InvalidAssemblyUid` warning and the first one wins.

Only affects the `docfx metadata` stage. See
[Assemblies that share namespaces](../docs/dotnet-api-docs.md#assemblies-that-share-namespaces).

## `build`

Configuration options that are applied for `docfx build` command:

```json
{
  "build": {
    "content": ["**/*.{md|yml}"],
    "resource": ["**/media/**"],
    "globalMetadata": {
      "_appTitle": "My App"
    }
  }
}
```

### `content`

Specifies an array of content files to include in the project. Supports [File Mappings](#file-mappings)

```json
{
  "build": {
    "content": ["**/*.{md,yml}"]
  }
}
```

### `resource`

Specifies an array of resource files to include in the project. Supports [File Mappings](#file-mappings).

```json
{
  "build": {
    "resource": ["**/*.png"]
  }
}
```

### `overwrite`

Contains all the conceptual files that contain yaml headers with `uid` values and is intended to override the existing metadata `yml` files. Supports [File Mappings](#file-mappings).

### `xref`

Specifies the urls of xrefmap used by content files. Currently, it supports following scheme: http, https, file.

### `dest`

Specifies the output folder of the generated metadata files relative to `docfx.json` directory.
Command line --output argument prepends this value.

### `output`

Defines the output folder of the generated build files.
Command line --output argument override this value.

### `globalMetadata`

Contains metadata that will be applied to every file, in key-value pair format. For example, you can define `"_appTitle": "This is the title"` in this section, and when applying template `default`, it will be part of the page title as defined in the template.

```json
{
  "build": {
    "globalMetadata": {
      "_appTitle": "DocFX website",
      "_enableSearch": "true"
    }
  }
}
```

See [Predefined Metadata](#predefined-metadata) section for a list of predefined metadata.

### `globalMetadataFiles`

Set [`globalMetadata`](#globalmetadata) from external files.

```json
{
  "build": {
    "globalMetadataFiles":  ["global1.json", "global2.json"]
  }
}
```
### `fileMetadata`

Specifies metadata associated with a particular file in order of metadata name, file [glob patterns](#glob-patterns) and metadata value:

```json
{
  "build": {
    "fileMetadata": {
        "priority": {
            "**.md": 2.5,
            "spec/**.md": 3
        },
        "keywords": {
            "obj/docfx/**": ["API", "Reference"],
            "spec/**.md": ["Spec", "Conceptual"]
        },
        "_noindex": {
            "articles/**/article.md": true
        }
    }
  }
}
```

See [Predefined Metadata](#predefined-metadata) section for a list of predefined metadata.


### `fileMetadataFiles`

Set [`fileMetadata`](#filemetadata) from external files.

```json
{
  "build": {
    "fileMetadataFiles": ["file1.json", "file2.json"],
  }
}
```

### `template`

The templates applied to each file in the documentation. Specify a string or an array. The latter ones will override the former ones if the name of the file inside the template collides. If omitted, the embedded `default` template will be used.

Templates are used to transform YAML files generated by `docfx` to human-readable pages. A page can be a markdown file, an html file or a plain text file. Each YAML file will be transformed to one page and be exported to the output folder preserving its relative path to `src`. For example, if pages are in HTML format, a static website will be generated in the output folder.

```json
{
  "build": {
    "template": "custom",
  }
}
```

```json
{
  "build": {
    "template": ["default", "my-custom-template"],
  }
}
```

> [!NOTE]
> Docfx provides several builtin has embedded templates: `default`, `default(zh-cn)`, `statictoc` and `common`.
> Please avoid using these as template folder name.

### `theme`

The themes applied to the documentation. Theme is used to customize the styles generated by `template`. It can be a string or an array. The latter ones will override the former ones if the name of the file inside the template collides. If omitted, no theme will be applied, the default theme inside the template will be used.

Theme is to provide general styles for all the generated pages. Files inside a theme will be generally copied to the output folder. A typical usage is, after YAML files are transformed to HTML pages, well-designed CSS style files in a Theme can then overwrite the default styles defined in template, e.g. `main.css`.

### `postProcessors`

Specify PostProcessor array.
Built-in HtmlProcessor is automatically added by default.

### `debug`

Run in debug mode. With debug mode, raw model and view model will be exported
automatically when it encounters error when applying templates.

### `debugOutput`

The output folder for files generated for debugging purpose when in debug mode.

### `exportRawModel`

If set to true, data model to run template script will be extracted in `.raw.json` extension.

### `rawModelOutputFolder`

Specifies the output folder for the raw model. If not set, the raw model will appear in the same folder as the output documentation.

### `exportViewModel`

If set to true, data model to apply template will be extracted in `.view.json` extension.

### `viewModelOutputFolder`

Specifies the output folder for the view model. If not set, the view model will appear in the same folder as the output documentation.

### `dryRun`

If set to true, the template will not be applied to the documents. This option is always used with `--exportRawModel` or `--exportViewModel` so that only raw model files or view model files will be generated.

### `maxParallelism`

Sets the max parallelism. Setting 0 (default) is the same as setting to the count of CPU cores.

### `markdownEngineProperties`

Sets the parameters for the markdown engine, value is a JSON object.

For example.
It can enable additional `FootNotes` markdig extensions with following settings.

```json
{
  "build": {
    "markdownEngineProperties": {
      "markdigExtensions": [
        "FootNotes"
      ]
    }
  }
}
```

List of available built-in markdig extensions are available at [this URL](https://github.com/xoofx/markdig/blob/master/src/Markdig/MarkdownExtensions.cs#L552-L668).

### `customLinkResolver`

Set the name of the `ICustomHrefGenerator` derived class.

### `groups`

Specifies the output folder and metadata of specified group name.

```json
"groups": {
  "v1": {
    "dest": "output_dir_v1",
    "moniker_range": "v1"
  }
}
```

All files of the same content [group](#group) are built together, into the output folder defined
by `dest`. Any other key of a group, such as `moniker_range`, is applied as metadata to every file
built in that group, overriding global metadata and being overridden by file metadata.

A group can be marked as the default one with `"default": true`: the pages of the other groups
are compared against it while building, and the pages missing from a version or locale are
suggested with the `MissingPages` code. See
[report missing pages](../docs/versioning.md#report-missing-pages) and
[report missing translations](../docs/locales.md#report-missing-translations).

See [multiple versions and languages](../docs/versioning.md) for more information.

### `monikerDefinition`

Defines the monikers a documentation set covers, either the path of a JSON moniker definition
file or the definition inline. [`::: moniker range="..."`](../docs/markdown.md#evaluate-moniker-ranges)
zones are evaluated against it at build time, so operators like `>=` resolve to the monikers
they cover:

```json
{
  "build": {
    "monikerDefinition": "monikers.json"
  }
}
```

```json
{
  "build": {
    "monikerDefinition": {
      "monikers": [
        { "moniker_name": "net-8.0", "product_name": ".NET", "order": 80 },
        { "moniker_name": "net-9.0", "product_name": ".NET", "order": 90 }
      ]
    }
  }
}
```

Each moniker has a unique `moniker_name`, and the `product_name` it belongs to with its
`order`: moniker ranges compare the monikers of the same product, by the order of their
`order` values (default 0), and monikers of the same order keep the order of the list. A
definition file holds either the same object or the moniker list directly.

### `sitemap`

Specifies the options for generating [sitemap.xml](https://www.sitemaps.org/protocol.html) file:

```json
{
  "build": {
    "sitemap":{
        "baseUrl": "https://dotnet.github.io/docfx",
        "priority": 0.1,
        "changefreq": "monthly",
        "fileOptions":{
            "**/api/**.yml": {
                "priority": 0.3,
                "lastmod": "2001-01-01",
            },
            "**/GettingStarted.md": {
                "baseUrl": "https://dotnet.github.io/docfx/conceptual",
                "priority": 0.8,
                "changefreq": "daily"
            }
        }
    }
  }
}
```

Generated sitemap.xml:

```xml
<?xml version="1.0" encoding="utf-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
  <url>
    <loc>https://dotnet.github.io/docfx/api/System.String.html</loc>
    <lastmod>2001-01-01T00:00:00.00+08:00</lastmod>
    <changefreq>monthly</changefreq>
    <priority>0.3</priority>
  </url>
  <url>
    <loc>https://dotnet.github.io/docfx/conceptual/GettingStarted.html</loc>
    <lastmod>2017-09-21T10:00:00.00+08:00</lastmod>
    <changefreq>daily</changefreq>
    <priority>0.3</priority>
  </url>
  <url>
    <loc>https://dotnet.github.io/docfx/ReadMe.html</loc>
    <lastmod>2017-09-21T10:00:00.00+08:00</lastmod>
    <changefreq>monthly</changefreq>
    <priority>0.1</priority>
  </url>
</urlset>
```

#### `baseUrl`

Specifies the base url for the website to be published. It MUST begin with the protocol (such as http) and end with a trailing slash. For example, `https://dotnet.github.io/docfx/`. If the value is not specified, sitemap.xml will NOT be generated.

#### `lastmod`

Specifies the date of last modification of the file. If not specified, docfx automatically set the value to the time the file is built.

#### `changefreq`

Specifies the value of [changefreq](https://www.sitemaps.org/protocol.html#changefreqdef) in sitemap.xml. Valid values are `always`, `hourly`, `daily`, `weekly`, `monthly`, `yearly`, `never`. If not specified, the default value is `daily`

#### `priority`

Specifies the value of [priority](https://www.sitemaps.org/protocol.html#prioritydef) in sitemap.xml. Valid values between `0.0` and `1.0`. If not specified, the default value is `0.5`

#### `fileOptions`

This property can be used when some specific files have different sitemap settings. It is a set of key-value pairs, where key is the [glob patterns](#glob-patterns) for input files, and value is the sitemap options. Order matters and the latter matching option overwrites the former ones.

### `disableGitFeatures`

Disable fetching Git related information for articles. Set to `true` if fetching Git related information is slow for huge Git repositories. Default value is `false`.

## `metadata`

Configuration options that are applied for `docfx metadata` command:

```json
{
  "metadata": [
    {
      "src": [
        {
          "files": ["**/*.csproj"],
          "exclude": [ "**/bin/**", "**/obj/**" ],
          "src": "../src"
        }
      ],
      "dest": "api"
    }
  ]
}
```

### `src`

Specifies the source projects using [File Mappings](#file-mappings).

### `output`

Specifies the output folder of the generated metadata files relative to `docfx.json` directory. The `docfx metadata --output <outdir>` command line argument overrides this value.

### `outputFormat`

Specifies the generated output file format.

- `mref` (default): output as ManagedReference YAML files.
- `apiPage`: Output as ApiPage YAML files.
- `markdown`: Output as common-mark compliant markdown file.

### `dest`

Specifies the output folder of the generated metadata files relative to `docfx.json` directory.  The `docfx metadata --output <outdir>` command line argument prepends this value.

### `shouldSkipMarkup`

If set to true, DocFX would not render triple-slash-comments in source code as markdown.

### `references`

Specify additinal assembly reference files.
This setting is used when generating metadata from DLLs or source files.
Solution or project file-based metadata generation does not use this property.

### `filter`

Specifies the filter configuration file, please go to [How to filter out unwanted apis attributes](../tutorial/howto_filter_out_unwanted_apis_attributes.md) for more details.

### `disableDefaultFilter`

Disables the default filter configuration file.

### `disableGitFeatures`

Disables generation of view source links.

### `sourceLinkExclude`

Hides **View Source** links for matching **source document paths**, without removing APIs or their documentation. Defaults to `[]` (no additional exclusions).

| Input to Docfx | Path matched |
| --- | --- |
| Source files or projects | The source file path supplied by the compiler |
| DLLs | The source document path recorded in the portable PDB, possibly from another build machine |

**These are path-string matches, not directory searches.** Docfx does not scan `obj` or require the source files to exist locally. Patterns are **not relative to `docfx.json` or `metadata.src`**, and do not match GitHub URLs.

For example, `**/ExampleGenerator/**` matches a PDB path such as `MyLibrary/obj/Release/net10.0/ExampleGenerator/Generated.g.cs`:

```json
{
  "metadata": [
    {
      "src": [{ "files": ["**/bin/Release/**/MyLibrary.dll"] }],
      "dest": "api",
      "sourceLinkExclude": [
        "**/ExampleGenerator/**"
      ]
    }
  ]
}
```

Use `/` in patterns; both `/` and `\` in document paths are supported. A leading `**/` matches any directory prefix. Matching uses the [file-mapping glob syntax](#glob-patterns), ignores case, and includes hidden directories.

A document is excluded if **any** pattern matches; these are not ordered include/exclude rules. Another non-excluded PDB document can still provide a partial type's link. API reference links are unchanged.

For source or project input, a partial type uses the last declaration remaining after applying these rules and the existing `obj` directory exclusion. This lets a type extended by a source generator link to its handwritten declaration. If every declaration is excluded, the source information is retained without a link. Relative `<code source="...">` includes continue to use their original source directory.

`metadata.src[].exclude` instead excludes **input files**, and `disableGitFeatures` disables all View Source links. This setting only applies your path rules; it does not classify generated code from attributes or comments, or verify URL availability. See the [examples](../docs/dotnet-api-docs.md#exclude-selected-view-source-links) for combining input exclusions with source-link rules.

### `codeSourceBasePath`

Specify the base directory that is used to resolve code source (e.g. `<code source="Example.cs">`).

### `properties`

Specifies an optional set of MSBuild properties used when interpreting project files. These are the same properties that are passed to msbuild via the `/property:name=value` command line argument.

```json
{
  "metadata": [
    {
      "properties": {
          "Configuration": "Debug"
      }
    }
  ]
}
```
> [!Note]
> MSBuild applies these properties to every project it loads, including the projects referenced by the ones being documented. A `TargetFramework` property chooses which framework of a multi-targeted project is documented, but also loads the projects it references for that framework; see [Projects that target multiple frameworks](../docs/dotnet-api-docs.md#projects-that-target-multiple-frameworks).

> [!Note]
> When generating metadata from source code files.
> Supported properties are limited to the following.
>   - `DefineConstants`
>   - `AllowUnsafeBlocks`
> If other properties are specified. These properties are ignored silently.

### `noRestore`

Do not run `dotnet restore` before building the projects. Use this option when the projects have already been restored.

By default, docfx restores projects automatically and stops metadata generation if restore fails.

### `categoryLayout`

Specifies how categories in TOC are organized:

- `flattened` (default): Renders the namespaces as a plain label.
- `nested`: Renders the categories in a nested tree form.
- `none`: Don't render category labels.

> [!NOTE]
> This setting is valid when using `apiPage` or `markdown` output format. `mref` format don't support categories.

### `namespaceLayout`

Specifies how namespaces in TOC are organized:

- `flattened` (default): Renders namespaces as a single flat list.
- `nested`: Renders namespaces in a nested tree form.

For `mref` output, local namespace references are resolved by UID during the build, using generated API pages, other build inputs, or configured xref maps. Unresolved namespaces are rendered as plain text. This applies to both source and assembly inputs; external namespace URLs are unchanged.

### `memberLayout`

Specifies how member pages are organized:

- `samePage` (default): Places members in the same page as their containing type.
- `separatePages`: Places members in separate pages.

### `allowCompilationErrors`

When enabled, continues documentation generation in case of compilation errors.

### `enumSortOrder`

Specifies how enum members are sorted:

- `alphabetic` (default): Sort enum members in alphabetic order.
- `declaringOrder`: Sort enum members in the order as they are declared in the source code.

### `includePrivateMembers`

Specifies whether private or internal APIs are included in the generated docs. The default value is `false`.

### `includeExplicitInterfaceImplementations`

Specifies whether explicit interface implementations are included in the generated docs. The default value is `false`.

### `globalNamespaceId`

Specify the name to use for the global namespace. The default value is an empty string.

### `assemblyUidOverride`

The assembly component to use in the UIDs of the assemblies documented by this entry, instead of their
assembly name.

Use it **only** when several entries document assemblies that share an *assembly name* and so cannot be
told apart by name — most often per target version builds of one project, which share an `AssemblyName`
and differ only by target framework:

```json
{
  "assemblyUids": [ "MyLib" ],
  "metadata": [
    {
      "src": [ "src/MyLib/MyLib.csproj" ],
      "dest": "api/core"
    },
    {
      "src": [ "src/MyLib.Ef/MyLib.Ef.Ef8.csproj" ],
      "dest": "api/ef8",
      "assemblyUidOverride": "Ef8"
    },
    {
      "src": [ "src/MyLib.Ef/MyLib.Ef.Ef9.csproj" ],
      "dest": "api/ef9",
      "assemblyUidOverride": "Ef9"
    }
  ]
}
```

Both `MyLib.Ef` projects build `MyLib.Ef.dll`, so qualifying by assembly name cannot give them different
components.

The override has two limits, both following from the fact that it names an *entry* rather than an
assembly:

- **Other entries cannot see it.** An entry referencing `MyLib.Ef.dll` has no way to know whether you
  meant `Ef8` or `Ef9`, so its references come out unqualified and silently render without a link. To give
  those references somewhere to go, also give the assembly a component in
  [`assemblyUids`](#assemblyuids), naming the version they should point at. The two settings compose,
  because the override only applies to the assemblies its own entry documents — see
  [Nominate a default version for links from
  elsewhere](../docs/dotnet-api-docs.md#nominate-a-default-version-for-links-from-elsewhere).
- **It does not disambiguate within one entry.** All the assemblies an entry documents get the same
  component, so if one entry compiles two assemblies with the same name — a glob matching several target
  framework folders, for instance — they still collide.

See [Assemblies that share namespaces](../docs/dotnet-api-docs.md#assemblies-that-share-namespaces)
for a worked example.

### `assemblyLabel`

Specifies how the assembly of a namespace is shown, for assemblies listed in
[`assemblyUids`](#assemblyuids). Assemblies that are not listed there are unaffected.

| value | what a namespace looks like |
|---|---|
| `none` (default) | `MyLib` — the namespace alone |
| `shared` | `MyLib (MyLib.Ef8)`, but only for the namespaces more than one assembly of this entry declares |
| `suffix` | `MyLib (MyLib.Ef8)` for every namespace of a qualified assembly |
| `page` | `MyLib`, with `Assembly: MyLib.Ef8.dll` named on the page, the way type pages do |

The assembly is never part of the namespace itself: a page always names the namespace as it is declared in
the source, whatever this is set to. Only the UID carries the assembly.

`shared` compares the namespaces of its own `metadata` entry, so an entry documenting a single assembly never
labels anything. `"namespaceLayout": "nested"` is the alternative: it groups the namespaces of each qualified
assembly under a node naming that assembly, which needs no label at all.

See [Showing which assembly a namespace comes from](../docs/dotnet-api-docs.md#showing-which-assembly-a-namespace-comes-from)
for what each value renders.

## File Mappings

In the short-hand form, these filenames are resolved relative to the directory containing the `docfx.json` file:

```json
{
  "build": {
    "content": ["**/*.md", "TOC.yml"]
  }
}
```

In the expanded form, the `files` are resolved relative to `src` directory, or the directory containing the `docfx.json` file in absence of the `src` property:

```json
{
  "build": {
    "content": [
      {"files": "docs/**/*.md", "dest": "docs"},
      {"files": ["**/*.yml", "*.md"], "exclude": ["**/*Private*"], "src": "../api", "dest": "api" }
    ]
  }
}
```

### `files`

The file or file array, supports [glob patterns](#glob-patterns).

### `exclude`

The files to be excluded, supports [glob patterns](#glob-patterns).

### `src`

Specifies the source directory relative to the `docfx.json` directory, supports relative directory outside of the `docfx.json` directory such as `..`.

### `dest`

The folder name for the generated files.

### `group`

Assigns the files to a group, files of the same group are built together. The output folder and
metadata of each group is defined in [`groups`](#groups). See
[multiple versions and languages](../docs/versioning.md) for more information.

### `rootTocPath`

The root TOC path of the group, used as the navbar of the group.

### Glob Patterns

- `*`: Matches 0 or more characters in a single path portion.
- `?`: Matches 1 character in a sigle path portion.
- `**`: Matches 0 or more directories and subdirectories.
- `{}`: Expands the comma-delimited sections within the braces into a set.

## Predefined Metadata

These are the standard metadata predefined by docfx. They are supported by builtin templates and SHOULD be supported by 3rd-party templates:

### `_appTitle`

A string suffix appended to the title of every page.

### `_appName`

The name of the site displayed after the logo.

### `_appFooter`

The footer text. Shows Docfx's Copyright text if not specified.

### `_appLogoPath`

Logo file's path from output root. Will show DocFX's logo if not specified. Remember to add file to resource.

### `_appFaviconPath`

Favicon file's path from output root. Will show DocFX's favicon if not specified. Remember to add file to resource.

### `_enableSearch`

Indicate whether to show the search box on the top of page.

### `_enableNewTab`

Indicate whether to open a new tab when clicking an external link. (internal link always shows within the current tab)

### `_disableNavbar`

Indicate whether to show the navigation bar on the top of page.

### `_disableBreadcrumb`

Indicate whether to show breadcrumb on the top of page.

### `_disableToc`

Indicate whether to show table of contents on the left of page.

### `_disableAffix`

Indicate whether to show the affix bar on the right of page.

### `_disableContribution`

Indicate whether to show the `View Source` and `Improve this Doc` buttons.

### `_gitContribute`

Customize the `Improve this Doc` URL button for public contributors. Use `repo` to specify the contribution repository URL. Use `branch` to specify the contribution branch. Use `apiSpecFolder` to specify the folder for new overwrite files. If not set, the git URL and branch of the current git repository will be used.

### `_gitUrlPattern`

Choose the URL pattern of the generated link for `View Source` and `Improve this Doc`. Supports `github` and `vso` currently. If not set, DocFX will try speculating the pattern from domain name of the git URL.

### `_noindex`

File(s) specified are not returned in search results

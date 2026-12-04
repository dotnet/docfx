# Multiple versions and locales

DocFX supports publishing documentation for multiple versions of a product, or in multiple
locales, with selectors in the navbar that behave like the ones on
[learn.microsoft.com](https://learn.microsoft.com):

- Each version or locale is built into its own folder, e.g. `/repo/main/`, `/repo/v2.0/`
  or `/repo/en/`, `/repo/ja/`, using [content groups](#build-each-version-into-its-own-folder).
- The [version selector](#configure-the-version-selector) and the
  [locale selector](locales.md#configure-the-locale-selector) let readers switch between them,
  landing on the same page when it exists in the selected version or locale, on the same page
  of the default locale when a translation is missing, and on the nearest page of the
  selected target otherwise.
- [Moniker sections](#write-version-specific-content-with-monikers) mark version-specific
  content within a page.
- [Moniker sections](#write-version-specific-content-with-monikers) mark version-specific
  content within a page.

## Write version-specific content with monikers

Use [DocFX Markdown moniker sections](markdown.md#moniker-sections) to write
version-specific content in a single page:

````md
## How to create a widget

::: moniker range="v1.0"
Use the `CreateWidget` method.

```csharp
var widget = Widget.CreateWidget(name);
```
::: moniker-end

::: moniker range="v2.0 || v3.0"
Use the `WidgetBuilder` class.

```csharp
var widget = new WidgetBuilder(name).Build();
```
::: moniker-end
````

Each moniker section is rendered as a `<div class="monikerRange" data-moniker="...">` element,
where `data-moniker` contains a space-separated list of moniker names, for example a range of
`v2.0 || v3.0` is normalized to `data-moniker="v2.0 v3.0"`, and a range with operators such as
`>= net-8.0` is evaluated to the monikers it covers when a
[moniker definition](markdown.md#evaluate-moniker-ranges) is declared. When a page contains
moniker sections, a [moniker selector](#selecting-a-moniker) in the navbar lets readers pick a
moniker directly. When the current version of the [version selector](#configure-the-version-selector)
declares the monikers it covers, moniker sections that don't apply to it are hidden by default.
Custom templates and scripts can also use this attribute to show or hide version-specific
content.

A whole folder tree can carry its monikers instead of one zone per page: the
[`monikerRange`](../reference/docfx-json-reference.md#monikerrange) build option maps glob
patterns to moniker ranges, and every file under a pattern covers the monikers its range
evaluates to. With the [`routes`](../reference/docfx-json-reference.md#routes) option mapping
the same folder to a shared output folder, the pages of the versions of one topic merge
into one page: the content of each version becomes a moniker zone of the page, which
covers the union of their monikers, and the [moniker selector](#selecting-a-moniker)
switches between the versions:

```json
{
  "build": {
    "monikerDefinition": "monikers.json",
    "monikerRange": {
      "docs/v1/**": "v1.0",
      "docs/v2/**": ">= v2.0"
    },
    "routes": {
      "docs/v1/": "docs/",
      "docs/v2/": "docs/"
    }
  }
}
```

The pages merge only when the monikers they cover are exclusive — a page of one version
applies to no version of another. Pages that share a moniker, or a page that covers no
moniker at all, are reported as duplicates when routed to one path, as files collected
into the same `dest` are. Pages that apply to every version, like shared assets, route
without a `monikerRange` entry.

The merged page carries the title and the metadata of the first of its files in the order
of the build, and its manifest entry and `xrefmap` references are the ones of that file:
the links, TOC entries and uids of every merged file resolve to the one page. The versions
can define the same uid — it belongs to the merged page and covers the union of their
monikers, in the `monikers` of its `xrefmap` entry — while the same uid defined by
versioned pages at different paths is an error, as [the moniker
guide](markdown.md#evaluate-moniker-ranges) describes.

## Build each version into its own folder

For documentation where each version is built separately, for example API references generated
from different branches or tags, use content `group`s. Each group is built independently into
its own output folder with its own search index and `xrefmap`. This is the same approach used by
the [PowerShell documentation](https://github.com/MicrosoftDocs/PowerShell-Docs/blob/staging/reference/docfx.json):

```json
{
  "build": {
    "content": [
      { "files": [ "**/*.md" ], "src": "docs-conceptual", "dest": "." },
      { "files": [ "**/*.md" ], "src": "v1.0", "dest": ".", "group": "v1.0" },
      { "files": [ "**/*.md" ], "src": "v2.0", "dest": ".", "group": "v2.0" }
    ],
    "groups": {
      "v1.0": { "dest": "v1.0", "moniker_range": "v1.0" },
      "v2.0": { "dest": "v2.0", "moniker_range": "v2.0" }
    }
  }
}
```

- `group` in a content item assigns its files to a group, all files of the same group are
  built together.
- `dest` in `groups` defines the output folder of a group, relative to the output folder of
  the build. The example above generates:

  ```
  _site
  ├── index.html          # conceptual docs, not part of any group
  ├── v1.0
  │   └── index.html
  └── v2.0
      └── index.html
  ```

- Any other key in a group config, such as `moniker_range`, is applied as metadata to every
  file built in that group. It overrides [global metadata](config.md#metadata) and can be
  overridden by [file metadata](config.md#metadata).

Group metadata is also recorded in the `groups` section of `manifest.json`, and each group's
`xrefmap` is exported as `<group-name>.xrefmap.yml`.

### One build round for the groups

The groups whose file sets are disjoint — the version groups above, whose folders hold one
version each — are built in one round: one compile and one link phase for all of them, each
file keeping the group it was collected for. Every group still gets its own output folder,
its own metadata, its own root TOC and its own `xrefmap`, and a group's `pages.json` still
lists only its pages, so nothing changes for the reader.

Building the groups together changes two things for the writer:

- The same uid can be defined in several groups, as the same API documented per version
  is: a reference resolves to the page of the group it is written in, and a uid only the
  default group defines still resolves to it.
- A link from a page of one group to a page of another resolves, instead of being reported
  as a broken link.

Groups that share files, as the [fallback folders](locales.md) of the locales do, are
always built one round per group: their shared files are built per group, once each. A
build in which a group declares a fallback folder builds one round per group as well, so
that the links of each group resolve between its own folder and that one.

### Report missing pages

Every build writes the list of the pages it generated next to them, as a `pages.json` file in
the output folder of each group and of the site root. The [version selector](#configure-the-version-selector)
reads these page lists to know which page exists in which version, instead of requesting each
page. The list of a group is written even when the group generated no page, as an empty list,
so that a previous build's pages are not served any more.

Mark the default group with `"default": true` to have the build compare the pages of the other
groups against it, and report the pages missing from a version as a build suggestion with the
code `MissingPages`. A version that generated no page at all is reported as missing every page
of the default group:

```json
{
  "build": {
    "groups": {
      "main": { "dest": "main" },
      "v1.0": { "dest": "v1.0" }
    }
  }
}
```

The comparison covers the groups of one build. It uses the pages written to each output
folder, so groups that share an output folder are compared as one documentation set.
Builds that run separately per version each write the page lists of their own groups, so
the lists of all builds combine, but a build can't report the pages of the versions it
doesn't build.

When a version maps the folder of another version into its own output, mark that mapping
with `"fallback": true`: the build then reports the pages that are served from the other
version's folder with the `UntranslatedPages` code, in the same way as
[locales](locales.md#report-pages-served-untranslated).

> [!NOTE]
> Cross references resolve from the [default group](#report-missing-pages): a uid that a
> group doesn't define resolves to the page of the default group, like a page without a
> translation resolves to the page of the default locale. To resolve xrefs between versions
> that are not the default, use
> [`xref`](links-and-cross-references.md#cross-reference-using-xrefmap) to load the
> `xrefmap.yml` of another version or docset.

## Configure the version selector

The version selector reads its list of versions from a `versions.json` manifest at the site root:

```json
[
  { "label": "main", "url": "/repo/main/" },
  { "label": "v2.0 (stable)", "url": "/repo/" },
  { "label": "v1.0", "url": "/repo/v1.0/" }
]
```

Point the template at the manifest with the `versions` option in `main.js`, either by manifest
URL or with the entries inline:

```js
/* file: my-template/public/main.js */
export default {
  versions: '/repo/versions.json',
}
```

```js
/* file: my-template/public/main.js */
export default {
  versions: [
    { label: 'main', url: '/repo/main/' },
    { label: 'v2.0 (stable)', url: '/repo/' },
  ],
}
```

Entry URLs are resolved against the manifest URL, so entries can be site-absolute as above, or
relative to the manifest.

### Write the manifest from the groups

The build can write the manifest for you: when two or more groups don't declare a `locale`
and the site root serves no pages, a `versions.json` is written next to the output with
one entry per group — the [label](../reference/docfx-json-reference.md#groups) of the
group or its name, and the folder the group is built into:

```json
[
  { "label": "main", "url": "./main/" },
  { "label": "v1.0", "url": "./v1.0/" }
]
```

Point the `versions` option at the site-root `versions.json`. The entry of a version
served from the site root can't be derived from the groups — and neither can the
`versions.json` of a [combined version and locale site](#combining-versions-and-locales) —
so those are written by hand.

A `versions.json` that the files of the build provide is never overwritten, and a build of
a single version writes none, so the manifest of sites that run one build per version
keeps working — write the entries such a build can't derive by hand, and the build leaves
the file alone.

### Selecting a version

- The version of the current page is detected from the URL: the entry whose `url` is the
  longest prefix of the page URL. A common layout serves the latest release from the site root
  (`/repo/`) and every other version from a subfolder (`/repo/main/`, `/repo/v1.0/`); pages in
  a subfolder then belong to that subfolder's version, and all other pages belong to the
  version at the root. The current version is marked in the selector.
- Selecting a version opens the same page under the selected version's URL when it exists, and
  the nearest page of that version — the index page of the closest ancestor folder — otherwise,
  falling back to the selected version's home page. The query string and the fragment of the
  current URL are preserved. The selector knows which page exists in which version from the
  `pages.json` file each build writes next to the pages of a version; versions built by
  another tool that doesn't write one are probed with a page request instead.
- An entry can declare the monikers it covers with the optional `moniker` field, e.g.
  `"moniker": "v1.0 v1.1"`. [Moniker sections](#write-version-specific-content-with-monikers)
  of the page that don't apply to the selected version are hidden; sections without monikers
  are always shown, and pages keep all their content when the version doesn't declare monikers.

## Support multiple locales

Sites can also host one documentation set per locale — a translated language of the docs — with
a locale selector that works the same way. Build each locale into its own folder with a content
group and publish a `locales.json` manifest at the site root, see
[locales](locales.md). Versions with incomplete coverage can map the folder of another version
the same way locales do — see [incomplete translations](locales.md#incomplete-translations).

## Selecting a moniker

When a page contains [moniker sections](#write-version-specific-content-with-monikers), the
modern template shows a moniker selector in the navbar listing the monikers of the page:

- Selecting a moniker hides the sections that don't apply to it, and the selection is
  remembered when browsing to other pages that contain it. The page outline ("In this article")
  reflects the content that is visible.
- When the version of the current page declares the monikers it covers (the `moniker` field of
  a [version entry](#configure-the-version-selector)), those monikers apply by default until
  the reader picks one.

The moniker filtering composes with [versions and locales](#combining-versions-and-locales):
every version and locale page keeps its own moniker sections, and the version selector, the
locale selector and the moniker selector work side by side.

## Combining versions and locales

A site can host **both** selectors, with one documentation set per version and locale, e.g.
`/repo/main/en/`, `/repo/main/ja/`, `/repo/v2.0/en/` and `/repo/v2.0/ja/`. Assign a content
group to each combination:

```json
{
  "build": {
    "content": [
      { "files": [ "**/*.md" ], "src": "v2.0/en", "dest": ".", "group": "v2.0-en" },
      { "files": [ "**/*.md" ], "src": "v2.0/ja", "dest": ".", "group": "v2.0-ja" },
      { "files": [ "**/*.md" ], "src": "main/en", "dest": ".", "group": "main-en" },
      { "files": [ "**/*.md" ], "src": "main/ja", "dest": ".", "group": "main-ja" }
    ],
    "groups": {
      "v2.0-en": { "dest": "v2.0/en" },
      "v2.0-ja": { "dest": "v2.0/ja" },
      "main-en": { "dest": "main/en" },
      "main-ja": { "dest": "main/ja" }
    }
  }
}
```

The `versions.json` manifest lists the versions:

```json
[
  { "label": "main", "url": "/repo/main/" },
  { "label": "v2.0 (stable)", "url": "/repo/v2.0/" }
]
```

The `locales.json` manifest lists one entry per version and locale combination, with one label
per locale:

```json
[
  { "label": "English", "url": "/repo/main/en/" },
  { "label": "English", "url": "/repo/v2.0/en/" },
  { "label": "日本語", "url": "/repo/main/ja/" },
  { "label": "日本語", "url": "/repo/v2.0/ja/" }
]
```

Entries with the same label are shown once in the selector. Switching one dimension preserves
the other: when a reader of `/repo/v2.0/en/getting-started.html` switches the locale to
日本語, the selector opens `/repo/v2.0/ja/getting-started.html` — the entry that shares the
most of the current URL is used, keeping the version. Switching the version on
`/repo/v2.0/ja/getting-started.html` opens `/repo/main/ja/getting-started.html`, keeping the
locale. The same fallback applies when the page does not exist in the target: the same page
of the default locale for a missing translation, the nearest page of the target otherwise.

Moniker sections keep working on every version and locale page, and the
[moniker selector](#selecting-a-moniker) can be used alongside the version and locale
selectors.

Finally, add a root `index.html` that redirects to the default version and locale:

```html
<!DOCTYPE html>
<html>
  <head>
    <meta charset="utf-8">
    <meta http-equiv="refresh" content="0;URL='./v2.0/en/'">
  </head>
  <body></body>
</html>
```

## See also

- [Locales](locales.md)
- [Markdown - moniker sections](markdown.md#moniker-sections)
- [docfx.json reference - groups](../reference/docfx-json-reference.md#groups)
- [Customize the modern template](template.md#custom-template)

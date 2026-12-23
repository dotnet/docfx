# Locales

DocFX can publish one documentation set per locale — a translated language of the docs — with
a locale selector in the navbar that behaves like the one on
[learn.microsoft.com](https://learn.microsoft.com):

- Each locale is built into its own folder, e.g. `/repo/en/` and `/repo/ja/`, using
  [content groups](versioning.md#build-each-version-into-its-own-folder).
- The [locale selector](#configure-the-locale-selector) lets readers switch between locales,
  landing on the same page when it exists in the selected locale, on the same page of the
  [default locale](#selecting-a-locale) when the translation is missing, and on the nearest
  page of the selected locale otherwise.

Locales can be combined with [multiple versions](versioning.md#combining-versions-and-locales)
and [moniker sections](markdown.md#moniker-sections), e.g. `/repo/v2.0/en/` and `/repo/v2.0/ja/`,
with one selector for each dimension.

## Build each locale into its own folder

A typical project keeps one folder of translated content per locale:

```
project
├── docfx.json
├── en/
│   ├── index.md
│   └── toc.yml
└── ja/
    ├── index.md
    └── toc.yml
```

Assign each locale to a content `group`. Each group is built independently, and `dest` in
`groups` defines the output folder of the locale, relative to the output folder of the build:

```json
{
  "build": {
    "content": [
      { "files": [ "**/*.md" ], "src": "en", "dest": ".", "group": "en" },
      { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" }
    ],
    "groups": {
      "en": { "dest": "en" },
      "ja": { "dest": "ja" }
    }
  }
}
```

The generated `_site` contains one documentation set per locale:

```
_site
├── en
│   ├── index.html
│   └── toc.html
└── ja
    ├── index.html
    └── toc.html
```

## Configure the locale selector

The locale selector reads its list of locales from a `locales.json` manifest at the site root:

```json
[
  { "label": "English", "url": "/repo/en/" },
  { "label": "日本語", "url": "/repo/ja/" }
]
```

Point the template at the manifest with the `locales` option in `main.js`, either by manifest
URL or with the entries inline. Entry URLs are resolved against the manifest URL, so entries
can be site-absolute as above, or relative to the manifest:

```js
/* file: my-template/public/main.js */
export default {
  locales: '/repo/locales.json',
}
```

```js
/* file: my-template/public/main.js */
export default {
  locales: [
    { label: 'English', url: '/repo/en/', default: true },
    { label: '日本語', url: '/repo/ja/' },
  ],
}
```

Mark the fallback locale of the site with `"default": true` on one of its entries, as above
with English: it is the locale opened when a page has no translation in the selected one.

### Selecting a locale

- The locale of the current page is detected from the URL: the entry whose `url` is the
  longest prefix of the page URL. The current locale is marked in the selector.
- Selecting a locale opens the same page under the selected locale's URL when it is
  translated. When it is not:
  - with a default locale declared, the same page of the default locale is opened — the
    reader stays on the untranslated page —, falling back to the nearest page of the
    selected locale (the index page of the closest ancestor folder) when the page exists in
    no locale,
  - without a default locale declared, the nearest page of the selected locale is opened,
    falling back to its home page.

  The query string and the fragment of the current URL are preserved. The selector knows
  which page is translated from the `pages.json` file each build writes next to the pages
  of a locale, so no page has to be requested.

Every build writes the page lists of its own groups, so locales built by separate
`docfx build` runs into the same site combine. Keep the file sets of each locale in sync to
minimize such fallbacks. The [docfx-companion-tools](https://github.com/Ellerbach/docfx-companion-tools)
from the community include tooling that helps maintain a proper symmetry between locale
folders.

### Report missing translations

Mark the default locale's group with `"default": true` to have the build compare the pages
of the other locale groups against it, and report the pages missing a translation as a
build suggestion with the code `MissingPages`. A locale that generated no translated page at
all is reported as missing every page of the default locale:

```json
{
  "build": {
    "content": [
      { "files": [ "**/*.md" ], "src": "en", "dest": ".", "group": "en" },
      { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" }
    ],
    "groups": {
      "en": { "dest": "en", "default": true },
      "ja": { "dest": "ja" }
    }
  }
}
```

The comparison covers the locale groups of one build. It uses the pages written to each
output folder, so locale groups that share an output folder — for example a locale that
maps the folder of the default locale, see
[links to mapped resources](links-and-cross-references.md#links-to-mapped-resources) — are
compared as one documentation set. Builds that run separately per locale combine their page
lists, but a build can't report the pages of the locales it doesn't build.

### Report pages served untranslated

When a locale maps the folder of the default locale into its own output, mark that mapping
with `"fallback": true`: the build then knows which pages of the site come from the default
locale's folder, and reports them as served untranslated with the `UntranslatedPages` code:

```json
{
  "build": {
    "content": [
      { "files": [ "**/*.md" ], "src": "ja", "dest": ".", "group": "ja" },
      { "files": [ "**/*.md" ], "src": "en", "dest": ".", "exclude": [ "index.md" ], "group": "ja", "fallback": true }
    ],
    "groups": {
      "ja": { "dest": "ja" }
    }
  }
}
```

Exclude the files that the locale's own folder provides, as above with the home page, so
each page is built once. The `fallback` mapping makes the report of the untranslated pages
possible — the pages are part of the group's output either way, and its
[page list](#selecting-a-locale) covers them, so the locale selector opens them like any
other page of the locale.

Both reports complement each other: `MissingPages` for the sites that keep one complete
folder per locale, `UntranslatedPages` for the sites that map the default locale's folder.

## Redirect to the default locale

Add a root `index.html` that redirects to the default locale:

```html
<!DOCTYPE html>
<html>
  <head>
    <meta charset="utf-8">
    <meta http-equiv="refresh" content="0;URL='./en/'">
  </head>
  <body></body>
</html>
```

## Right-to-left locales

Each locale is built from its own folder, so its `_lang` can be set with [file metadata](./config.md#metadata):

```json
{
  "build": {
    "fileMetadata": {
      "_lang": { "fa/**": "fa", "en/**": "en" }
    }
  }
}
```

Docfx renders the pages of a right-to-left language accordingly. See [right-to-left languages](template.md#right-to-left-languages).

## See also

- [Multiple versions](versioning.md)
- [Markdown - moniker sections](markdown.md#moniker-sections)
- [Right-to-left languages](template.md#right-to-left-languages)
- [Customize the modern template](template.md#custom-template)

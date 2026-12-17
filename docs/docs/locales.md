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
- Incomplete translations are covered by [two models](#incomplete-translations): the folder
  of the default locale mapped into each locale, or complete folders with the selector
  falling back to the default locale.
- Pages that exist in several locales declare their translations to
  [search engines](#search-engines) with `hreflang` alternates.
- The [root page](#redirect-to-the-readers-language) of the site redirects the reader to
  the locale of their browser.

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

### Write the manifest from the groups

The build can write the manifest for you: when two or more groups declare a `locale` and
the site root serves no pages, a `locales.json` is written next to the output with one
entry per group — the [label](../reference/docfx-json-reference.md#groups) of the group or
its locale, the folder the group is built into, and `"default": true` for the
[default group](#report-missing-translations):

```json
[
  { "label": "English", "url": "./en/", "default": true },
  { "label": "ja", "url": "./ja/" }
]
```

Point the `locales` option at the site-root `locales.json`, e.g. `locales:
'/repo/locales.json'` for a site served under `/repo/`. A combined version and locale
site gets one entry per version of every locale, with the labels of one locale shared, so
the generated manifest covers its locale dimension; the `versions.json` of such a site
is written by hand, as is the entry of a version or locale served from the site root.

A `locales.json` that the files of the build provide is never overwritten, and a build of
a single locale writes none, so the manifest of sites that run one build per locale keeps
working — write the entries such a build can't derive by hand, and the build leaves the
file alone.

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

## Incomplete translations

Two models cover a site whose translations are incomplete, and each locale picks the one
that fits it:

| | Map the default locale's folder | Complete folder per locale |
|---|---|---|
| Layout | one group per locale, with the default locale's folder mapped into it | one group per locale, each folder a full copy of the site |
| The untranslated page | is served under the locale's own URL | doesn't exist; the selector opens the same page of the default locale, then the nearest page of the locale |
| Selector entries | no default entry needed — every page exists | `"default": true` on the entry of the default locale |
| Reported while building | `UntranslatedPages` — mark the mapping with `"fallback": true` | `MissingPages` — mark the default group with `"default": true` |
| Best when | most pages are translated, or the site should never navigate away from the locale | the folders stay in sync, or the translations are complete |

To map the default locale's folder, add its content to the group of the locale and exclude
the files that the locale translates itself, so each page is built once:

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

The `"fallback"` marker tells the build which mapping provides the default locale's pages,
so it can [report the pages served untranslated](#report-pages-served-untranslated). Links,
images and TOC includes between the folders are resolved — see
[links to mapped resources](links-and-cross-references.md#links-to-mapped-resources). The
pages of the fallback folder are part of the locale's page list, so the
[locale selector](#selecting-a-locale) opens them like any other page of the locale: the
reader stays on the untranslated page, under the locale's own URL.

With a complete folder per locale instead, the
[selector falls back to the default locale](#selecting-a-locale) when a page has no
translation, and the build [reports the missing pages](#report-missing-translations).

The [cross references](links-and-cross-references.md) of a page follow the same fallback: a
`<xref>` or `[link](xref:...)` to a uid that only the default locale defines links to the
page of the default locale. Mark the group of the default locale with `"default": true`
for that.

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

## Search engines

Declare the locale of each group and the base URL of the site, and every page that exists in
more than one locale tells search engines where its translations are, with
[`hreflang` alternates](https://developers.google.com/search/docs/specialty/international/localized-versions)
in its head:

- the locale of each group is declared with the `locale` key of the
  [`groups` config](../reference/docfx-json-reference.md#groups), as a language tag like
  `en` or `zh-CN`;
- the base URL is the `baseUrl` of the [`sitemap` config](../reference/docfx-json-reference.md#sitemap),
  because `hreflang` alternates are absolute URLs: the alternate of a page is
  `<baseUrl>/<dest>/<page>`, the URL the [locale selector](#configure-the-locale-selector)
  would navigate to.

A page gets one alternate per locale that serves it, including its own. Pages that exist in
a single locale get none, and so does a site without a base URL or with fewer than two
locales declared.

The sitemap carries the same information: every URL of the `sitemap.xml` that exists in more
than one locale gets `xhtml:link` elements with the `hreflang` of each locale that serves
it, matching the alternates of the page, so the sitemap and the pages tell search engines
the same translations.

## Redirect to the reader's language

The root page of the site redirects the reader to the locale of their browser: it is
written by the build, next to the locales, when two or more output folders declare a
`locale` and the site root has no `index.html` of its own. It matches the language of the
browser against the locales — `en-GB` matches the locale `en` —, and lands the reader on
the locale of the [default group](#report-missing-translations), or the first locale, when
their language matches none:

```html
<script>
  var locales = [["en", "./en/"], ["ja", "./ja/"]];
  var language = (navigator.language || navigator.userLanguage || "").toLowerCase();
  var match = null;
  for (var i = 0; i < locales.length; i++) { /* … */ }
  window.location.replace(match || "./en/");
</script>
<meta http-equiv="refresh" content="0;URL='./en/'">
```

A site root that has its own `index.html` — from a group whose pages are written to the
root, or from a file copied next to the output — is never overwritten: write your own root
page and docfx leaves it alone.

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

## Translate the UI strings

The UI strings of the template — the labels of the navbar and the search, the outline
heading, the strings of the pagination — follow the locale of each page: a page whose
`_lang` is set takes its strings from a `token.<locale>.json` of the template, e.g. the
pages of the `ja` locale from a `token.ja.json`, which overrides the strings it defines.
The pages of the other locales, and the strings the file doesn't define, keep the strings
of the `token.json`.

Set the `_lang` of each locale [like above](#right-to-left-locales), and add the
`token.<locale>.json` files next to the `token.json` of a
[custom template](template.md#custom-template):

```
my-template
├── token.json          # the strings of the build, English by default
├── token.ja.json       # the strings of the ja locale
└── token.fa.json       # the strings of the fa locale
```

Every locale of one build gets its own UI language this way — the strings of a `token.json`
alone still translate the whole build, which is the right choice for a single-locale
build. See [translate the strings of a template](template.md) for the `token.json` keys.

## See also

- [Multiple versions](versioning.md)
- [Markdown - moniker sections](markdown.md#moniker-sections)
- [Right-to-left languages](template.md#right-to-left-languages)
- [Customize the modern template](template.md#custom-template)

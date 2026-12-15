// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import test from 'node:test'
import assert from 'node:assert'
import { dedupeEntries, findCurrentEntry, findDefaultEntry, findTargetEntry, monikerSectionApplies, normalizePagePath, normalizeUrl, parseEntries, parseMonikerNames, parseMonikers, parsePages, resolveDestination, resolveEntryUrl, resolveSelectedMoniker, SiteEntry } from './selector'

const manifest = [
  { label: 'main', url: '/repo/main/' },
  { label: 'v2.0 (stable)', url: '/repo/' },
  { label: 'v1.0', url: '/repo/v1.0/' },
]

const entries: SiteEntry[] = parseEntries(manifest, 'https://example.com/repo/versions.json')

test('normalize url', () => {
  assert.strictEqual(normalizeUrl('/'), '/')
  assert.strictEqual(normalizeUrl('/repo/v2.0'), '/repo/v2.0/')
  assert.strictEqual(normalizeUrl('/repo/v2.0/'), '/repo/v2.0/')
})

test('parse entries', () => {
  assert.deepStrictEqual(entries, [
    { label: 'main', url: 'https://example.com/repo/main/' },
    { label: 'v2.0 (stable)', url: 'https://example.com/repo/' },
    { label: 'v1.0', url: 'https://example.com/repo/v1.0/' },
  ])

  // Entry URLs are resolved against the manifest URL
  assert.deepStrictEqual(
    parseEntries([{ label: 'main', url: 'main/' }, { label: 'stable', url: '../' }], 'https://example.com/repo/versions.json'),
    [
      { label: 'main', url: 'https://example.com/repo/main/' },
      { label: 'stable', url: 'https://example.com/' },
    ])

  // An entry can be marked as the default locale
  assert.deepStrictEqual(
    parseEntries([{ label: 'English', url: '/repo/en/', default: true }, { label: '日本語', url: '/repo/ja/' }], 'https://example.com/'),
    [
      { label: 'English', url: 'https://example.com/repo/en/', default: true },
      { label: '日本語', url: 'https://example.com/repo/ja/' },
    ])

  // Entries without a label or a URL are ignored
  assert.deepStrictEqual(parseEntries([{ label: 'x' }, { url: '/x/' }, { label: '', url: '/x/' }, 'x'], 'https://example.com/'), [])
  assert.deepStrictEqual(parseEntries({}, 'https://example.com/'), [])
})

test('find current entry', () => {
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/main/a.html'), entries[0])
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/v1.0/a.html'), entries[2])

  // Longest prefix wins, the stable version is served from the site root
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/index.html'), entries[1])
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/'), entries[1])

  // Query strings and fragments are part of the page URL
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/main/a.html?q=1#x'), entries[0])

  // A prefix must not match partially, /repo/v1.0/ does not match /repo/v1.0.2/
  assert.strictEqual(findCurrentEntry(entries, 'https://example.com/repo/v1.0.2/a.html'), entries[1])

  assert.strictEqual(findCurrentEntry([], 'https://example.com/'), undefined)
})

test('dedupe entries', () => {
  // A version or locale hosted under multiple URLs is displayed once
  assert.deepStrictEqual(
    dedupeEntries([
      { label: 'English', url: 'https://example.com/repo/main/en/' },
      { label: 'English', url: 'https://example.com/repo/v2.0/en/' },
      { label: '日本語', url: 'https://example.com/repo/main/ja/' },
    ]),
    [
      { label: 'English', url: 'https://example.com/repo/main/en/' },
      { label: '日本語', url: 'https://example.com/repo/main/ja/' },
    ])
})

test('find target entry', () => {
  const candidates = [
    { label: 'English', url: 'https://example.com/repo/main/en/' },
    { label: 'English', url: 'https://example.com/repo/v2.0/en/' },
  ]

  // Switching locale keeps the version segment of the current page
  assert.strictEqual(findTargetEntry(candidates, 'https://example.com/repo/v2.0/ja/a.html'), candidates[1])
  assert.strictEqual(findTargetEntry(candidates, 'https://example.com/repo/main/ja/a.html'), candidates[0])

  // Falls back to the first entry when nothing matches
  assert.strictEqual(findTargetEntry(candidates, 'https://example.com/other/ja/a.html'), candidates[0])
})

test('find default entry', () => {
  const localeEntries = [
    { label: 'English', url: 'https://example.com/repo/main/en/', default: true },
    { label: 'English', url: 'https://example.com/repo/v2.0/en/' },
    { label: '日本語', url: 'https://example.com/repo/main/ja/' },
    { label: '日本語', url: 'https://example.com/repo/v2.0/ja/' },
  ]

  // The default locale of a page: the entry of the marked label that shares the most
  // of the current page URL, so that the version segment of the URL is preserved
  assert.strictEqual(findDefaultEntry(localeEntries, 'https://example.com/repo/v2.0/ja/a.html'), localeEntries[1])
  assert.strictEqual(findDefaultEntry(localeEntries, 'https://example.com/repo/main/ja/a.html'), localeEntries[0])

  // Only an entry marked as the default names a default locale
  assert.strictEqual(findDefaultEntry(localeEntries.slice(1), 'https://example.com/repo/main/ja/a.html'), null)
})

test('resolve entry url', () => {
  assert.strictEqual(
    resolveEntryUrl(entries[0], entries[2], 'https://example.com/repo/main/a.html'),
    'https://example.com/repo/v1.0/a.html')

  // Query strings and fragments are preserved
  assert.strictEqual(
    resolveEntryUrl(entries[0], entries[2], 'https://example.com/repo/main/a.html?q=1#x'),
    'https://example.com/repo/v1.0/a.html?q=1#x')

  // The current page is not under the current entry's URL
  assert.strictEqual(resolveEntryUrl(entries[0], entries[2], 'https://example.com/other/a.html'), null)
  assert.strictEqual(resolveEntryUrl(undefined, entries[2], 'https://example.com/repo/main/a.html'), null)
})

test('parse monikers', () => {
  assert.deepStrictEqual(parseMonikers('net-5.0'), ['net-5.0'])
  assert.deepStrictEqual(parseMonikers('net-5.0 || net-7.0'), ['net-5.0', 'net-7.0'])
  assert.deepStrictEqual(parseMonikers('net-5.0 net-7.0'), ['net-5.0', 'net-7.0'])
  assert.deepStrictEqual(parseMonikers(''), [])
})

test('moniker section applies', () => {
  // A section applies when it shares a moniker with the version
  assert.ok(monikerSectionApplies('net-5.0', 'net-5.0 net-7.0'))
  assert.ok(monikerSectionApplies('net-5.0 || net-7.0', 'net-7.0'))
  assert.ok(!monikerSectionApplies('net-5.0', 'net-7.0'))

  // Sections without monikers always apply
  assert.ok(monikerSectionApplies('', 'net-7.0'))

  // Versions without monikers keep every section visible
  assert.ok(monikerSectionApplies('net-5.0', ''))
})

test('parse moniker names', () => {
  assert.deepStrictEqual(parseMonikerNames('net-5.0 || net-7.0'), ['net-5.0', 'net-7.0'])
  assert.deepStrictEqual(parseMonikerNames('>= net-5.0 && < net-7.0'), ['net-5.0', 'net-7.0'])
  assert.deepStrictEqual(parseMonikerNames('net-5.0 || net-5.0'), ['net-5.0'])
  assert.deepStrictEqual(parseMonikerNames(''), [])
})

test('resolve selected moniker', () => {
  const monikers = ['net-8.0', 'net-9.0']

  // The moniker picked by the reader wins when it applies to the page
  assert.strictEqual(resolveSelectedMoniker(monikers, 'net-9.0', null), 'net-9.0')
  assert.strictEqual(resolveSelectedMoniker(monikers, 'net-8.0', 'net-9.0'), 'net-8.0')

  // Falls back to the moniker declared by the current version
  assert.strictEqual(resolveSelectedMoniker(monikers, null, 'net-8.0'), 'net-8.0')
  assert.strictEqual(resolveSelectedMoniker(monikers, 'net-7.0', 'net-8.0'), 'net-8.0')

  // No filtering when neither a stored pick nor a declared range applies
  assert.strictEqual(resolveSelectedMoniker(monikers, null, null), null)
  assert.strictEqual(resolveSelectedMoniker(monikers, 'net-7.0', null), null)

  // A stored pick that doesn't cover a moniker of the page is ignored
  assert.strictEqual(resolveSelectedMoniker(['net-8.0'], 'net-9.0', 'net-9.0'), 'net-9.0')
})

test('resolve selected moniker with a declared moniker range', () => {
  const monikers = ['net-8.0', 'net-9.0', 'net-10.0']

  // A declared range that covers at least one moniker of the page is used as the default filter
  assert.strictEqual(resolveSelectedMoniker(monikers, null, 'net-8.0 net-9.0'), 'net-8.0 net-9.0')
  assert.strictEqual(resolveSelectedMoniker(monikers, null, 'net-8.0 || net-9.0'), 'net-8.0 || net-9.0')
  assert.strictEqual(resolveSelectedMoniker(monikers, null, 'net-8.0 net-11.0'), 'net-8.0 net-11.0')

  // A declared range applies even when it covers no moniker of the page,
  // so that sections of other versions stay hidden
  assert.strictEqual(resolveSelectedMoniker(['net-11.0'], null, 'net-8.0 net-9.0'), 'net-8.0 net-9.0')

  // The moniker picked by the reader wins over the declared range
  assert.strictEqual(resolveSelectedMoniker(monikers, 'net-10.0', 'net-8.0 net-9.0'), 'net-10.0')
})

test('normalize page path', () => {
  // The browser URL percent-encodes what the page list writes as it is
  assert.strictEqual(normalizePagePath('hello%20world.html'), 'hello world.html')
  assert.strictEqual(normalizePagePath('%E6%97%A5%E6%9C%AC%E8%AA%9E.html'), '日本語.html')

  // A malformed escape is kept as it is
  assert.strictEqual(normalizePagePath('100%.html'), '100%.html')

  // A folder stands for its index page
  assert.strictEqual(normalizePagePath('guide/'), 'guide/index.html')
  assert.strictEqual(normalizePagePath(''), 'index.html')

  // A page is left as it is
  assert.strictEqual(normalizePagePath('guide/advanced/x.html'), 'guide/advanced/x.html')
})

test('resolve destination by probing walks up to the nearest existing folder', async() => {
  const current = { label: 'main', url: 'https://example.com/repo/main/' }
  const target = { label: 'v1.0', url: 'https://example.com/repo/v1.0/' }

  // A site built by another tool can serve the index page of a folder under another
  // name than `index.html`: its folders are found by probing them as they are
  const exists = new Set(['/repo/v1.0/en/', '/repo/v1.0/'])
  const probe = url => Promise.resolve(exists.has(new URL(url).pathname))

  // A page below a folder that exists lands on that folder
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/en/a/b/page.html', { probe }),
    'https://example.com/repo/v1.0/en/')

  // A page in the root of the version falls back to the home page
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/page.html', { probe }),
    'https://example.com/repo/v1.0/')
})

test('resolve destination from the page list follows the pages the browser URL names differently', async() => {
  const current = entries[0]
  const target = entries[2]
  const pages = {
    [target.url]: new Set(['index.html', 'hello world.html', 'guide/index.html']),
  }

  // The browser URL percent-encodes the space of the page name the list writes as it is:
  // the page is found, and the URL is kept as the browser holds it
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/hello%20world.html', { getPages: entry => Promise.resolve(pages[entry.url]) }),
    'https://example.com/repo/v1.0/hello%20world.html')

  // A folder stands for its index page: the page is found instead of falling back
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/guide/', { getPages: entry => Promise.resolve(pages[entry.url]) }),
    'https://example.com/repo/v1.0/guide/')

  // The home page is the index page of the version
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/', { getPages: entry => Promise.resolve(pages[entry.url]) }),
    'https://example.com/repo/v1.0/')
})

test('parse pages', () => {
  // The page list docfx writes next to the pages of each version or locale site
  assert.deepStrictEqual(parsePages({ pages: ['index.html', 'guide/index.html'] }), new Set(['index.html', 'guide/index.html']))

  // A bare array of pages is also accepted
  assert.deepStrictEqual(parsePages(['index.html']), new Set(['index.html']))

  // Empty page lists are valid: no page of the site exists
  assert.deepStrictEqual(parsePages({ pages: [] }), new Set())

  // Invalid entries are ignored
  assert.deepStrictEqual(parsePages({ pages: ['index.html', 1, null, ''] }), new Set(['index.html']))

  // Anything else is not a page list
  assert.strictEqual(parsePages(null), null)
  assert.strictEqual(parsePages('index.html'), null)
  assert.strictEqual(parsePages({}), null)
})

test('resolve destination', async() => {
  const current = entries[0]
  const target = entries[2]
  const exists = new Set(['https://example.com/repo/v1.0/a.html', 'https://example.com/repo/v1.0/en/'])
  const probe = url => Promise.resolve(exists.has(url))

  // The same page exists in the target version
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a.html', { probe }),
    'https://example.com/repo/v1.0/a.html')

  // The same page is missing: walk up to the nearest existing ancestor so that
  // other URL segments are preserved
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/en/b.html', { probe }),
    'https://example.com/repo/v1.0/en/')

  // Falls back to the target's home page when nothing exists
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/en/b.html', { probe: () => Promise.resolve(false) }),
    'https://example.com/repo/v1.0/')

  // Falls back to the target's home page when the current page is not under the current entry's URL
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/other/a.html', { probe }),
    'https://example.com/repo/v1.0/')

  // The query string and the fragment are not part of the destination
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a.html?q=1#x', { probe }),
    'https://example.com/repo/v1.0/a.html')

  // A target on another origin keeps its origin
  const mirror = { label: 'mirror', url: 'https://mirror.example.com/repo/' }
  const mirrorExists = new Set(['https://mirror.example.com/repo/en/'])
  assert.strictEqual(
    await resolveDestination(current, mirror, 'https://example.com/repo/main/en/b.html', { probe: url => Promise.resolve(mirrorExists.has(url)) }),
    'https://mirror.example.com/repo/en/')

  // When probing is unavailable (e.g. cross-origin without CORS), the same page is
  // kept like a plain link, instead of falling back to the home page
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a.html', { probe: () => Promise.resolve(null) }),
    'https://example.com/repo/v1.0/a.html')
})

test('resolve destination from the page list', async() => {
  const current = entries[0]
  const target = entries[2]
  const pages = {
    [target.url]: new Set(['index.html', 'a.html', 'guide/index.html', 'guide/advanced/index.html', 'guide/advanced/x.html']),
  }
  const getPages = entry => Promise.resolve(pages[entry.url] ?? null)

  // The same page exists in the target version
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/guide/advanced/x.html', { getPages, probe: () => Promise.reject(new Error('probed')) }),
    'https://example.com/repo/v1.0/guide/advanced/x.html')

  // The same page is missing: the index page of the closest ancestor folder of the
  // target, no probing needed
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/guide/advanced/other.html', { getPages, probe: () => Promise.reject(new Error('probed')) }),
    'https://example.com/repo/v1.0/guide/advanced/index.html')

  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/b.html', { getPages, probe: () => Promise.reject(new Error('probed')) }),
    'https://example.com/repo/v1.0/index.html')

  // Falls back to the target's home page when no page of the path exists
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/other/a.html', { getPages }),
    'https://example.com/repo/v1.0/')

  // Falls back to probing when the page list is not served, e.g. a version built by
  // another tool
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a.html', { getPages: () => Promise.resolve(null), probe: url => Promise.resolve(url === 'https://example.com/repo/v1.0/a.html') }),
    'https://example.com/repo/v1.0/a.html')
})

test('resolve destination follows the same fallback rules from page lists and probes', async() => {
  const current = { label: 'English', url: 'https://example.com/repo/en/' }
  const target = { label: '日本語', url: 'https://example.com/repo/ja/' }
  const defaultEntry = { label: 'English', url: 'https://example.com/repo/en/', default: true }
  const pages = {
    [current.url]: new Set(['index.html', 'guide/index.html', 'guide/only-en.html']),
    [target.url]: new Set(['index.html', 'guide/index.html']),
  }
  const getPages = entry => Promise.resolve(pages[entry.url] ?? null)

  // The same pages, served by a site that has no page list
  const served = new Set(Object.entries(pages).flatMap(([url, list]) => [...list].map(page => url + page)))
  const probe = url => Promise.resolve(served.has(url))

  // The page has no translation in the target locale: by probing as by the page list,
  // the same page of the default locale is opened
  const untranslated = 'https://example.com/repo/en/guide/only-en.html'
  assert.strictEqual(await resolveDestination(current, target, untranslated, { getPages, defaultEntry }), untranslated)
  assert.strictEqual(await resolveDestination(current, target, untranslated, { probe, defaultEntry }), untranslated)

  // The page exists in neither locale: by probing as by the page list, the index page
  // of the closest ancestor folder of the target is opened
  const nowhere = 'https://example.com/repo/en/guide/other.html'
  assert.strictEqual(await resolveDestination(current, target, nowhere, { getPages, defaultEntry }), 'https://example.com/repo/ja/guide/index.html')
  assert.strictEqual(await resolveDestination(current, target, nowhere, { probe, defaultEntry }), 'https://example.com/repo/ja/guide/index.html')

  // Without a declared default locale, the nearest page of the target is used
  assert.strictEqual(await resolveDestination(current, target, untranslated, { probe }), 'https://example.com/repo/ja/guide/index.html')
})

test('resolve destination keeps the URL encoded when it walks up to the index page of a folder', async() => {
  const current = entries[0]
  const target = entries[2]

  // A page list holds the names of the pages as they are written, e.g. the folder `C#`
  const pages = { [target.url]: new Set(['index.html', 'C#/index.html', 'C#/topic.html']) }
  const getPages = entry => Promise.resolve(pages[entry.url] ?? null)

  // The page is found by the decoded path, and the URL the browser holds is kept
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/C%23/topic.html', { getPages }),
    'https://example.com/repo/v1.0/C%23/topic.html')

  // The page is missing in the target: the index page of its folder is opened with the URL
  // still percent-encoded. A decoded `C#` would end the path at what the browser reads as
  // a fragment.
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/C%23/other.html', { getPages }),
    'https://example.com/repo/v1.0/C%23/index.html')

  // A folder URL falls back to the index page of the folder, or of the folder above it
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/C%23/', { getPages }),
    'https://example.com/repo/v1.0/C%23/')
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/other%20folder/', { getPages }),
    'https://example.com/repo/v1.0/index.html')

  // The same by probing: the folder of an index page is probed under its encoded name
  const served = new Set(['https://example.com/repo/v1.0/C%23/'])
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/C%23/other.html', { probe: url => Promise.resolve(served.has(url)) }),
    'https://example.com/repo/v1.0/C%23/')
})

test('resolve destination walks up from a path with an empty segment', async() => {
  const current = entries[0]
  const target = entries[2]

  // `a//page.html`: the walk gets shorter at every step, also over the empty segment, and
  // ends at the home page when no index page exists
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a//page.html', { probe: () => Promise.resolve(false) }),
    'https://example.com/repo/v1.0/')

  // The index page of the folder above the empty segment is found
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/main/a//page.html', { getPages: entry => Promise.resolve(new Set(['a/index.html'])) }),
    'https://example.com/repo/v1.0/a/index.html')
})

test('resolve destination falling back to the default locale', async() => {
  const current = { label: 'English', url: 'https://example.com/repo/en/' }
  const target = { label: '日本語', url: 'https://example.com/repo/ja/' }
  const defaultEntry = { label: 'English', url: 'https://example.com/repo/en/', default: true }
  const pages = {
    [current.url]: new Set(['index.html', 'only-en.html']),
    [target.url]: new Set(['index.html']),
  }
  const getPages = entry => Promise.resolve(pages[entry.url] ?? null)

  // The same page exists in the target locale
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/index.html', { getPages, defaultEntry }),
    'https://example.com/repo/ja/index.html')

  // The page has no translation in the target locale: the same page of the default
  // locale is opened
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/only-en.html', { getPages, defaultEntry }),
    'https://example.com/repo/en/only-en.html')

  // Without a default locale, the nearest page of the target is used
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/only-en.html', { getPages }),
    'https://example.com/repo/ja/index.html')

  // The page exists neither in the target nor in the default locale: the nearest page
  // of the target is used
  pages[current.url] = new Set(['index.html'])
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/only-en.html', { getPages, defaultEntry }),
    'https://example.com/repo/ja/index.html')

  // When the default locale serves no page list, its page is probed like the page of a
  // site built without docfx: found, it is opened
  const getPagesOfTargetOnly = entry => entry === target ? getPages(entry) : Promise.resolve(null)
  pages[current.url] = new Set(['only-en.html'])
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/only-en.html', { getPages: getPagesOfTargetOnly, defaultEntry, probe: url => Promise.resolve(url === 'https://example.com/repo/en/only-en.html') }),
    'https://example.com/repo/en/only-en.html')

  // Missing as probed, the nearest page of the target is used
  assert.strictEqual(
    await resolveDestination(current, target, 'https://example.com/repo/en/only-en.html', { getPages: getPagesOfTargetOnly, defaultEntry, probe: () => Promise.resolve(false) }),
    'https://example.com/repo/ja/index.html')
})

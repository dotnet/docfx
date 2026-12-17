// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import test from 'node:test'
import assert from 'node:assert'
import lunr from 'lunr'
import { createIndex, SearchHit, trimmer } from './search-index'
import { lunrQuery, separator } from './search-words'

const trim = (word: string) => trimmer(new lunr.Token(word, {})).toString()

/** The names of the functions of the pipeline that lunr runs on the words of a query */
const functionsOf = (index: lunr.Index) =>
  (index as unknown as { pipeline: lunr.Pipeline }).pipeline.toJSON() as unknown as string[]

/** Runs `action` with the warnings of lunr collected instead of printed */
function collectWarnings(action: () => void) {
  const warnings: string[] = []
  const warn = lunr.utils.warn
  lunr.utils.warn = message => { warnings.push(message) }
  try {
    action()
  } finally {
    lunr.utils.warn = warn
  }
  return warnings
}

const hit = (href: string, title: string, summary = ''): SearchHit => ({ href, title, summary, keywords: '' })

const docs = {
  'fa.html': hit('fa.html', 'شروع به کار', 'برای نصب docfx دستور زیر را اجرا کنید. برنامه‌نویسی'),
  'en.html': hit('en.html', 'Introduction', 'This process runs the installer, Console.WriteLine(logs)'),
  'ru.html': hit('ru.html', 'Привет', 'Здравствуйте'),
  'ja.html': hit('ja.html', 'はじめてのガイド', 'docfx のインストール'),
}

const refs = (index: lunr.Index, query: string) => index.search(query).map(result => result.ref).sort()

test('the trimmer keeps the letters and digits of every script', () => {
  assert.strictEqual(trim('سلام'), 'سلام')
  assert.strictEqual(trim('Привет'), 'Привет')
  assert.strictEqual(trim('站台'), '站台')

  // Combining marks stay attached to the word, e.g. vowel signs and diacritics
  assert.strictEqual(trim('ที่'), 'ที่')
  assert.strictEqual(trim('كِتَابٌ'), 'كِتَابٌ')

  // Punctuation around a word is removed, underscores like in `__init__` are kept
  assert.strictEqual(trim('"hello,"'), 'hello')
  assert.strictEqual(trim('...(docfx)'), 'docfx')
  assert.strictEqual(trim('__init__'), '__init__')
  assert.strictEqual(trim('---'), '')
})

test('words are separated by punctuation and by the zero-width non-joiner', () => {
  lunr.tokenizer.separator = separator
  assert.deepStrictEqual(
    lunr.tokenizer('برنامه‌نویسی می‌شود docfx --version').map(String),
    ['برنامه', 'نویسی', 'می', 'شود', 'docfx', 'version'])
})

test('a word that the index splits up is found by the query for the whole word', () => {
  const index = createIndex(docs)

  // The query is built from the words of the index, as the search box builds it
  assert.deepStrictEqual(refs(index, lunrQuery('برنامه‌نویسی')), ['fa.html'])
  assert.deepStrictEqual(refs(index, lunrQuery('برنامه نویسی')), ['fa.html'])
  assert.deepStrictEqual(refs(index, lunrQuery('نویسی')), ['fa.html'])
  assert.deepStrictEqual(refs(index, lunrQuery('Console.WriteLine')), ['en.html'])
  assert.deepStrictEqual(refs(index, lunrQuery(' Console.WriteLine ')), ['en.html'])

  // A text without words, such as punctuation only, finds nothing
  assert.deepStrictEqual(refs(index, lunrQuery('!!!')), [])
})

test('the words of a query are cleaned like the indexed words', () => {
  const index = createIndex(docs)

  // The punctuation around a word is removed
  assert.deepStrictEqual(refs(index, lunrQuery('«نصب»')), ['fa.html'])
  assert.deepStrictEqual(refs(index, lunrQuery('installer,')), ['en.html'])

  // A term with a wildcard is left to lunr: `int*` finds the indexed word `introduction`
  assert.deepStrictEqual(refs(index, lunrQuery('int*')), ['en.html'])
})

test('the default pipeline indexes the words of languages without a language pack', () => {
  const index = createIndex(docs)

  assert.deepStrictEqual(refs(index, '+شروع'), ['fa.html'])
  assert.deepStrictEqual(refs(index, '+نصب'), ['fa.html'])
  assert.deepStrictEqual(refs(index, '+Привет'), ['ru.html'])

  // Text that is not separated by spaces is indexed by its whitespace separated parts
  assert.deepStrictEqual(refs(index, '+のインストール'), ['ja.html'])

  // The words of a Persian text that are joined by a zero-width non-joiner are found by their parts
  assert.deepStrictEqual(refs(index, '+نویسی'), ['fa.html'])
})

test('the default pipeline still removes English stop words and stems English words', () => {
  const index = createIndex(docs)

  assert.deepStrictEqual(refs(index, '+running'), ['en.html'])
  assert.deepStrictEqual(refs(index, '+installers'), ['en.html'])
  assert.deepStrictEqual(refs(index, '+the'), [])
})

test('English alone keeps the default pipeline', () => {
  const index = createIndex(docs, ['en'])

  assert.deepStrictEqual(refs(index, '+running'), ['en.html'])
  assert.deepStrictEqual(refs(index, '+شروع'), ['fa.html'])
})

test('the search pipeline cleans the words of a query before it stems them', () => {
  const index = createIndex(docs)
  assert.deepStrictEqual(functionsOf(index), ['docfx-trimmer', 'stemmer'])
  assert.deepStrictEqual(refs(index, lunrQuery('installer,')), ['en.html'])

  // lunr warns about a function of a pipeline that is not registered
  assert.deepStrictEqual(collectWarnings(() => createIndex(docs)), [])
})

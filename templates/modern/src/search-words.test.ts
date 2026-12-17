// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import test from 'node:test'
import assert from 'node:assert'
import { chineseWords, lunrQuery, separator, words } from './search-words'

test('words are separated by whitespace and punctuation', () => {
  assert.deepStrictEqual(words('Add(int left)'), ['Add', 'int', 'left'])
  assert.deepStrictEqual(words('docfx --version'), ['docfx', 'version'])
  assert.deepStrictEqual(words('  '), [])
})

test('the parts of a Persian word are separate words', () => {
  // Persian joins the parts of a word with a zero-width non-joiner
  assert.deepStrictEqual(words('برنامه‌نویسی می‌شود'), ['برنامه', 'نویسی', 'می', 'شود'])
  assert.ok('\u200C'.match(separator))
})

test('the ideographs of Chinese become overlapping pairs of characters', () => {
  // A word written inside a longer word is found, without a dictionary
  assert.deepStrictEqual(chineseWords('欢迎使用文档'), ['欢迎', '迎使', '使用', '用文', '文档'])
  assert.deepStrictEqual(chineseWords('文档'), ['文档'])
  assert.deepStrictEqual(chineseWords('文档。'), ['文档'])

  // The parts of a word that mixes scripts are separate words
  assert.deepStrictEqual(chineseWords('API文档'), ['API', '文档'])
  assert.deepStrictEqual(chineseWords('文档文档'), ['文档', '档文', '文档'])

  // A single ideograph stays
  assert.deepStrictEqual(chineseWords('图'), ['图'])
  assert.deepStrictEqual(chineseWords('图。'), ['图'])

  // Words without ideographs stay as they are
  assert.deepStrictEqual(chineseWords('docfx'), ['docfx'])
})

test('the query requires every word of the text', () => {
  assert.strictEqual(lunrQuery('شروع به کار'), '+شروع +به +کار')

  // A word that the index splits up is searched for by all of its parts
  assert.strictEqual(lunrQuery('برنامه‌نویسی'), '+برنامه +نویسی')
  assert.strictEqual(lunrQuery('Console.WriteLine'), '+Console +WriteLine')

  // Empty words are dropped: lunr rejects a "+" that is not followed by a word
  assert.strictEqual(lunrQuery(' Introduction '), '+Introduction')
  assert.strictEqual(lunrQuery('  '), '')
  assert.strictEqual(lunrQuery('- ().'), '')
})

test('the query for Chinese is split into the pairs of its ideographs', () => {
  // Only when the search is configured for Chinese: without it, the words are indexed
  // as they are written
  assert.strictEqual(lunrQuery('欢迎使用文档'), '+欢迎使用文档')
  assert.strictEqual(lunrQuery('欢迎使用文档', ['en', 'zh']), '+欢迎 +迎使 +使用 +用文 +文档')
  assert.strictEqual(lunrQuery('API文档', ['zh']), '+API +文档')
  assert.strictEqual(lunrQuery('文档', ['zh']), '+文档')
})

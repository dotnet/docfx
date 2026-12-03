// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import test from 'node:test'
import assert from 'node:assert'
import { lunrQuery, separator, words } from './search-words'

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

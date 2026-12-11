// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/**
 * The characters that separate the words of a text for the search: whitespace and
 * punctuation, and the zero-width non-joiner that Persian uses to join the parts of a
 * word, e.g. می‌شود.
 */
export const separator = /[\s\-.()\u200C]+/

/**
 * Splits a text into its words. The search index and the queries for it both use these
 * words, so that every word of a query is looked up as it was indexed.
 */
export function words(text: string): string[] {
  return text.split(separator).filter(Boolean)
}

/**
 * The ideographs of Chinese, the CJK Unified Ideographs block. Chinese writes its words
 * without spaces between them, so the words of a text can't be found by splitting it on
 * separators alone.
 */
function isIdeograph(ch: string): boolean {
  const code = ch.codePointAt(0)
  return code >= 0x4e00 && code <= 0x9fa5
}

/**
 * Splits a word into the words the search indexes for Chinese: the parts without
 * ideographs stay as they are, and a run of ideographs becomes its overlapping pairs of
 * characters — a run of a single ideograph stays —, so that a word written inside a
 * longer word is found. Parts that consist of punctuation only, such as `。`, are
 * dropped.
 */
export function chineseWords(word: string): string[] {
  const result: string[] = []
  let ideographs = ''
  let other = ''

  for (const ch of word) {
    if (isIdeograph(ch)) {
      pushOther()
      ideographs += ch
    } else {
      pushIdeographs()
      other += ch
    }
  }

  pushIdeographs()
  pushOther()

  return result

  function pushOther(): void {
    // The punctuation of Chinese is not a word
    if (other && /\p{L}|\p{N}/u.test(other)) {
      result.push(other)
    }
    other = ''
  }

  function pushIdeographs(): void {
    if (ideographs) {
      if (ideographs.length === 1) {
        result.push(ideographs)
      } else {
        for (let i = 0; i + 1 < ideographs.length; i++) {
          result.push(runAt(i))
        }
      }
      ideographs = ''
    }
  }

  function runAt(i: number): string {
    return ideographs.substring(i, i + 2)
  }
}

/**
 * The query for the search index in which every word of the text must be found.
 *
 * A word that the index splits up, such as `برنامه‌نویسی` or `Console.WriteLine`, is
 * searched for by all of its parts. Empty words are dropped: lunr rejects a "+" that
 * is not followed by a word. The index cleans every word like the indexed words, e.g.
 * it removes the punctuation around a word.
 *
 * When the search is configured for Chinese, the ideographs of the text are split into
 * their pairs of characters, like the indexed words: the query of a word inside a
 * longer word finds it.
 */
export function lunrQuery(text: string, languages: string[] = []): string {
  let queryWords = words(text)
  if (languages.includes('zh')) {
    queryWords = queryWords.flatMap(chineseWords)
  }
  return queryWords.map(word => '+' + word).join(' ')
}

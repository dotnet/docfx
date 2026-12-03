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
 * The query for the search index in which every word of the text must be found.
 *
 * A word that the index splits up, such as `برنامه‌نویسی` or `Console.WriteLine`, is
 * searched for by all of its parts. Empty words are dropped: lunr rejects a "+" that
 * is not followed by a word. The index cleans every word like the indexed words, e.g.
 * it removes the punctuation around a word.
 */
export function lunrQuery(text: string): string {
  return words(text).map(word => '+' + word).join(' ')
}

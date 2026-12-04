// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import lunr from 'lunr'
import { multiLanguage } from './search-languages'
import { chineseTokenizer } from './search-zh'
import { separator } from './search-words'

export type SearchHit = {
  href: string
  title: string
  summary: string
  keywords: string
}

/**
 * lunr's trimmer keeps `[A-Za-z0-9_]` only: it trims a token that consists of other
 * letters, such as a Persian or Cyrillic word, to an empty string, so that the word is
 * never indexed. Keep every letter, digit, combining mark and underscore instead.
 */
export function trimmer(token: lunr.Token): lunr.Token {
  return token.update(word => word.replace(/^[^\p{L}\p{N}\p{M}_]+/u, '').replace(/[^\p{L}\p{N}\p{M}_]+$/u, ''))
}

lunr.Pipeline.registerFunction(trimmer, 'docfx-trimmer')

/**
 * The first function of a pipeline. lunr identifies the functions of a pipeline by the names
 * they are registered under.
 */
function firstFunction(pipeline: lunr.Pipeline): lunr.PipelineFunction | undefined {
  const { registeredFunctions } = lunr.Pipeline as unknown as { registeredFunctions: Record<string, lunr.PipelineFunction | undefined> }
  return registeredFunctions[(pipeline.toJSON() as unknown as string[])[0]]
}

/**
 * Puts the trimmer of docfx at the start of a pipeline. lunr only stems the words of a query,
 * so a word typed with punctuation around it, such as `«سلام»` or `word,`, was never found.
 * lunr doesn't run the pipeline on a term with a wildcard.
 */
function prependTrimmer(pipeline: lunr.Pipeline) {
  const first = firstFunction(pipeline)
  if (first === undefined) {
    pipeline.add(trimmer)
  } else {
    pipeline.before(first, trimmer)
  }
}

/**
 * Replaces the trimmer of a pipeline: lunr's own trimmers keep the characters of English
 * or of the configured languages only, and drop the words of every other language.
 */
function useUnicodeTrimmer(pipeline: lunr.Pipeline, oldTrimmer: lunr.PipelineFunction | undefined) {
  prependTrimmer(pipeline)
  if (oldTrimmer !== undefined) {
    pipeline.remove(oldTrimmer)
  }
}

/**
 * Builds the search index of the documents. Their words are analyzed for the given
 * languages, which needs their lunr language packs, or for English by default. Words in
 * other languages are indexed as they are written.
 */
export function createIndex(data: { [key: string]: SearchHit }, languages: string[] = []): lunr.Index {
  lunr.tokenizer.separator = separator

  return lunr(function() {
    this.ref('href')
    this.field('title', { boost: 50 })
    this.field('keywords', { boost: 40 })
    this.field('summary', { boost: 20 })

    // Chinese writes its words without spaces between them: their ideographs are indexed
    // as overlapping pairs of characters, so that a word inside a longer word is found
    if (languages.includes('zh')) {
      this.tokenizer = chineseTokenizer as typeof lunr.tokenizer
    }

    // English alone is the default pipeline. Its trimmer also keeps the words of
    // languages without a language pack, which the multi-language trimmer doesn't.
    if (languages.length > 1 || (languages.length === 1 && languages[0] !== 'en')) {
      this.use(multiLanguage(lunr, languages))

      // The language packs add their trimmer as the first function of the pipeline
      useUnicodeTrimmer(this.pipeline, firstFunction(this.pipeline))
    } else {
      useUnicodeTrimmer(this.pipeline, lunr.trimmer)
    }
    prependTrimmer(this.searchPipeline)

    for (const key in data) {
      this.add(data[key])
    }
  })
}

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import lunr from 'lunr'
import { chineseWords } from './search-words'

/**
 * The stop words of Chinese: the common words every text is made of, that a query is not
 * narrowed by. The pairs of ideographs that the search indexes match the words of one or
 * two characters of this list.
 */
const stopWords = [
  '的', '了', '和', '是', '就', '都', '而', '及', '与', '或',
  '一个', '没有', '我们', '你们', '他们', '她们', '它们', '自己',
  '这', '那', '这个', '那个', '这些', '那些', '这样', '那样',
  '之', '也', '在', '很', '到', '说', '要', '去', '会', '着',
  '看', '好', '自', '里', '后', '大', '些', '什么', '怎么', '哪',
  '因为', '所以', '但是', '如果', '虽然', '还是', '只要', '以及', '等等',
  '被', '让', '给', '从', '对', '向', '把',
]

/**
 * The Chinese language pack of docfx, used like a
 * [lunr language](https://github.com/MihaiValentin/lunr-languages#supported-languages) by
 * `multiLanguage`: it contributes the characters the words of the language consist of, its
 * stop words, and a stemmer — Chinese words are not stemmed.
 *
 * The language pack of lunr-languages needs the segmentation library of Node.js, so the
 * search can't run it in the browser. The words of a text are split into their pairs of
 * ideographs instead — `chineseWords` —, by the tokenizer of the index
 * (`chineseTokenizer`) and by the query, which finds a word written inside a longer word
 * without a dictionary.
 */
export default function chinese(instance: typeof lunr): void {
  const zh = {
    wordCharacters: '\\w\u4e00-\u9fa5',
    stopWordFilter: instance.generateStopWordFilter(stopWords),
    stemmer: (token: lunr.Token) => token,
  }

  instance.Pipeline.registerFunction(zh.stopWordFilter, 'stopWordFilter-zh')
  instance.Pipeline.registerFunction(zh.stemmer, 'stemmer-zh')
  ;(instance as unknown as Record<string, unknown>).zh = zh
}

/**
 * The tokenizer of the search index for Chinese: the words of a text are split like the
 * words of a query — `chineseWords` —, so that a word written inside a longer word is
 * indexed and found.
 */
export function chineseTokenizer(obj?: null | string | object | object[], metadata?: unknown): lunr.Token[] {
  const tokenize = lunr.tokenizer as unknown as (obj?: null | string | object | object[], metadata?: unknown) => lunr.Token[]
  return tokenize(obj, metadata).flatMap(token =>
    chineseWords(token.toString()).map(word => new lunr.Token(word, (token as unknown as { metadata: object }).metadata ?? {})))
}

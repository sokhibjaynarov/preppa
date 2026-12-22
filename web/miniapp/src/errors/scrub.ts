/** What `POST /api/client-errors` accepts, in characters. */
export const limits = { message: 300, stack: 4000, route: 100 }

/** A page URL becomes the asset's file name with its position, the courier's page its pattern, any other page "page". */
function shortUrl(url: string): string {
  const path = url.replace(/^[a-z][a-z0-9+.-]*:\/\/[^/?#]*/i, '').replace(/[?#].*$/, '')
  const asset = /[^/]+\.(?:m?js|css|tsx?|json|html)(?::\d+){0,2}$/i.exec(path)
  if (asset) return asset[0]
  return /(?:^|\/)c\//.test(path) ? path.replace(/^.*\/c\/[^/:]+\/?/, '/c/:token') : 'page'
}

/**
 * The text of an error without anything about a person or a session: no page address, query, hash, initData, token,
 * phone, card number or id, and nothing a JSON parser quotes from an answer. What is left names the code that failed.
 * The server does the same again; this copy keeps the data on the phone.
 */
export function scrub(text: string, limit: number = limits.stack): string {
  // Cut before the patterns run (they are quadratic in the length of a word) and never inside a word: the rest of a cut
  // token is too short to be recognised as one.
  const start = text.length > limit * 2 ? text.slice(0, limit * 2).replace(/\S+$/, '') : text
  return (
    start
      .replace(/\b[a-z][a-z0-9+.-]*:\/\/[^\s"'<>()]+/gi, shortUrl)
      // From the first to the last quote of a line: a parser cuts its quote anywhere, so pairs cannot be trusted.
      .replace(/".*"/g, '"…"')
      .replace(/(^|[^\w])c\/[\w-]{8,}/g, '$1c/:token')
      .replace(/(\/[^\s?#"'()]*)[?#][^\s"'()]+/g, '$1')
      // `a=b&c=d` and percent-encoded data: initData and launch parameters, in any piece of them.
      .replace(/\S*(?:=\S*&|%[0-9a-f]{2})\S*/gi, ':data')
      .replace(/\beyJ[\w-]+(?:\.[\w-]+)*/g, ':token')
      // Any other long random string, but not the hashed file name of a chunk.
      .replace(/(?![\w-]+\.(?:m?js|css|tsx?)\b)[\w-]{24,}/g, ':token')
      .replace(/\+?\d(?:[ ().-]{0,2}\d){6,}/g, '#')
      .slice(0, limit)
  )
}

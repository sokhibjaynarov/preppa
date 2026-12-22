/** Longest message and stack the server takes (`POST /api/client-errors`). */
export const MAX_MESSAGE = 300
export const MAX_STACK = 4000

/** A script or style file name, with the line and column a stack appends. */
const ASSET = /[\w.-]+\.(?:js|mjs|ts|tsx|css)(?::\d+){0,2}$/

/** A URL keeps only its asset file name: a page path, a query or a hash may hold tokens or names. */
function assetOnly(url: string): string {
  const [location = ''] = url.split(/[?#]/)
  const position = /(?::\d+){1,2}$/.exec(url)?.[0] ?? ''
  const file = ASSET.exec(location)?.[0]
  if (!file) return '[url]'
  return /(?::\d+){1,2}$/.test(file) ? file : file + position
}

/**
 * Removes what an error report must never carry: page URLs, query strings and hashes, tokens, quoted data
 * (a JSON parse error quotes the response body) and long digit runs (phones, card numbers, ids).
 */
export function scrub(text: string, max: number): string {
  return text
    .replace(/\b(?:https?|wss?):\/\/[^\s'"()<>]+/g, assetOnly)
    .replace(/\/c\/[^/\s'"()?#]+/g, '/c/:token')
    .replace(/(\/[\w\-./:]*)[?#][^\s'"()]*/g, '$1')
    .replace(/(?:tgWebAppData|initData)=[^\s'"]*/gi, '[initData]')
    .replace(/"[^\n]*"/g, '"…"')
    .replace(/eyJ[\w-]*\.[\w-]+\.[\w-]+/g, '[token]')
    .replace(/\d+:[\w-]{30,}/g, '[token]')
    .replace(/(?=[\w-]*\d)[\w-]{32,}/g, '[token]')
    .replace(/\+\d[\d ()-]{7,}\d/g, '#')
    .replace(/\b\d{2}[ -]\d{3}[ -]\d{2}[ -]\d{2}\b/g, '#')
    .replace(/\d{7,}/g, '#')
    .slice(0, max)
}

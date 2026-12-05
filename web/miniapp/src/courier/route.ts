// Step 13 decisions 1–2: the courier's page is this SPA at /c/<token> (any base path), or ?c=<token> when the host
// cannot send /c/* to index.html. Checked before Telegram sign-in: a courier may have no Telegram at all.

const TOKEN = /^[A-Za-z0-9_-]{32}$/

export function courierToken(location: { pathname: string; search: string }): string | null {
  const path = /(?:^|\/)c\/([^/]+)\/?$/.exec(location.pathname)?.[1]
  if (path && TOKEN.test(path)) return path
  const query = new URLSearchParams(location.search).get('c')
  return query && TOKEN.test(query) ? query : null
}

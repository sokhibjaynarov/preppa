const PAGES = new Set(['/', '/cooks', '/billing', '/broadcasts', '/monitoring', '/orders', '/audit', '/settings'])

/** The route's pattern for an error report: never the real path (an id, or whatever was typed), query or hash. */
export function routePattern(pathname: string): string {
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname
  if (PAGES.has(path)) return path
  return /^\/cooks\/[^/]+$/.test(path) ? '/cooks/:id' : '*'
}

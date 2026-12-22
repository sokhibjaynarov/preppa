// sitemap.xml and robots.txt of the static site (src/pages/sitemap.xml.ts, robots.txt.ts). No import.meta here,
// so `node --test` can import it.
import { alternateLinks, langs, pageUrl } from '../i18n/index.ts'
import type { PageName } from '../i18n/index.ts'

/** Every page in every language, each with the same hreflang set as its <head>. */
export function sitemapXml(siteUrl: string, pages: readonly PageName[]): string {
  const urls = pages.flatMap((page) => {
    const alternates = alternateLinks(siteUrl, page)
      .map((link) => `    <xhtml:link rel="alternate" hreflang="${link.hreflang}" href="${link.href}"/>\n`)
      .join('')
    return langs.map((lang) => `  <url>\n    <loc>${pageUrl(lang, siteUrl, page)}</loc>\n${alternates}  </url>\n`)
  })
  return `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">
${urls.join('')}</urlset>
`
}

export function robotsTxt(siteUrl: string): string {
  return `User-agent: *\nAllow: /\n\nSitemap: ${siteUrl}/sitemap.xml\n`
}

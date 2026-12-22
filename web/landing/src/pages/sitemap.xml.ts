import type { APIRoute } from 'astro'
import { config } from '../config'
import { sitePages } from '../i18n'
import { sitemapXml } from '../lib/sitemap'

export const GET: APIRoute = () => new Response(sitemapXml(config.siteUrl, sitePages(config.legal !== null)))

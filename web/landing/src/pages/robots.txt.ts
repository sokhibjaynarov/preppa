import type { APIRoute } from 'astro'
import { config } from '../config'
import { robotsTxt } from '../lib/sitemap'

export const GET: APIRoute = () => new Response(robotsTxt(config.siteUrl))

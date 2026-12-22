// The landing page's Content-Security-Policy names its inline scripts and styles by hash instead of allowing any inline
// code. The hashes change with every build, so deploy/caddy/Dockerfile runs this on the build it ships and the Caddyfile
// imports the result.
//
//   node csp-hashes.mjs <folder with the built pages> > landing-csp.caddy
//
// Fails on what a hash cannot allow (style="…" and onclick="…" attributes): once the policy is enforced, the browser
// would ignore them without a word to the visitor.
import { createHash } from 'node:crypto'
import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'

const folder = process.argv[2]
const pages = readdirSync(folder, { recursive: true }).filter((file) => file.endsWith('.html'))
if (pages.length === 0) throw new Error(`no .html file in ${folder}`)

// Other types (application/ld+json) are data: the browser never runs them.
const runs = /^(module|importmap|speculationrules|(text|application)\/(java|ecma)script)$/i
const hashes = { script: new Set(), style: new Set() }

for (const page of pages) {
  const html = readFileSync(join(folder, page), 'utf8').replaceAll('\r\n', '\n')
  const markup = html.replace(/<(script|style)\b([^>]*)>([\s\S]*?)<\/\1>/gi, (_, tag, attributes, code) => {
    const type = /\stype=["']?([^\s"'>]+)/i.exec(attributes)?.[1]
    if (!/\ssrc=/i.test(attributes) && (tag.toLowerCase() === 'style' || !type || runs.test(type))) {
      hashes[tag.toLowerCase()].add(`'sha256-${createHash('sha256').update(code).digest('base64')}'`)
    }
    return ''
  })
  const attribute = /<[a-z][^>]*\s(style|on[a-z]+)=/i.exec(markup)
  if (attribute) throw new Error(`${page}: the ${attribute[1]} attribute in ${attribute[0]}… cannot be allowed by a hash`)
}

process.stdout.write(`vars {
	landing_scripts "${[...hashes.script].sort().join(' ')}"
	landing_styles "${[...hashes.style].sort().join(' ')}"
}
`)

import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import type { Plugin } from 'vite'

/** The source files that run when `entry` does: it and what it imports, without imports of types. */
export function filesFrom(entry: string): string[] {
  const seen = new Set<string>()
  const visit = (file: string) => {
    if (seen.has(file) || !/\.tsx?$/.test(file)) return
    seen.add(file)
    for (const [, path] of readFileSync(file, 'utf8').matchAll(/^import (?!type )[^'"]*? from '(\.[^']+)'/gm)) visit(resolve(dirname(file), path!))
  }
  visit(resolve(entry))
  return [...seen]
}

/** Tells which texts those files can show: a key written out (`t('loading')`), or one put together (`cat_${category}`). */
export function shownBy(files: string[], except: string[] = []): (key: string) => boolean {
  const code = files.filter((file) => !/[\\/]i18n[\\/](?:uz|ru|en)\.ts$/.test(file)).map((file) => readFileSync(file, 'utf8')).join('\n')
  const named = new Set([...code.matchAll(/['"`](\w+)['"`]/g)].map((match) => match[1]))
  const beginnings = [...code.matchAll(/`([A-Za-z]+_)\$\{/g)].map((match) => match[1]!).filter((beginning) => !except.includes(beginning))
  return (key) => named.has(key) || beginnings.some((beginning) => key.startsWith(beginning))
}

/**
 * Leaves in i18n/{uz,ru,en}.ts only the texts the build's entry can show. A cook's site shows some sixty of the Mini App's
 * thousand, and people open it from Instagram on mobile data. `except`: beginnings of keys that are looked up for whatever
 * code the server answers (`code_`); the ones the site knows are written out in its own files.
 */
export function onlyUsedTexts(entry: string, except: string[]): Plugin {
  const shown = shownBy(filesFrom(entry), except)
  return {
    name: 'only-used-texts',
    apply: 'build',
    enforce: 'post',
    transform: {
      filter: { id: /[\\/]src[\\/]i18n[\\/](?:uz|ru|en)\.ts$/ },
      async handler(code, id) {
        const language = id.slice(-5, -3)
        const module = (await import(`data:text/javascript;base64,${Buffer.from(code).toString('base64')}`)) as Record<string, Record<string, string>>
        const texts = Object.fromEntries(Object.entries(module[language]!).filter(([key]) => shown(key)))
        return { code: `export const ${language} = ${JSON.stringify(texts)}`, map: null }
      },
    },
  }
}

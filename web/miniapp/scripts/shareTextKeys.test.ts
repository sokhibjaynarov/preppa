import { mkdtempSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { build } from 'vite'
import type { Rolldown } from 'vite'
import { afterEach, describe, expect, it } from 'vitest'
import { en } from '../src/i18n/en.ts'
import { ru } from '../src/i18n/ru.ts'
import { uz } from '../src/i18n/uz.ts'
import { shareTextKeys } from './shareTextKeys.ts'

const dir = mkdtempSync(join(tmpdir(), 'texts-'))

afterEach(() => rmSync(dir, { recursive: true, force: true }))

describe('shareTextKeys', () => {
  it('gives the build every text of each language, and writes a key once', async () => {
    const entry = join(dir, 'texts.js')
    writeFileSync(entry, ['uz', 'ru', 'en'].map((name) => `export { ${name} } from ${JSON.stringify(resolve(`src/i18n/${name}.ts`))}\n`).join(''))

    const [{ output }] = (await build({
      configFile: false,
      logLevel: 'error',
      plugins: [shareTextKeys()],
      build: { write: false, lib: { entry, formats: ['es'] }, minify: false },
    })) as Rolldown.RolldownOutput[]

    const { code } = output[0]
    expect(code.match(/\bcustNeedsPoint\b/g)).toHaveLength(1)
    const built = (await import(/* @vite-ignore */ `data:text/javascript;base64,${Buffer.from(code).toString('base64')}`)) as object
    expect({ ...built }).toEqual({ uz, ru, en })
  })
})

import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { buttonClass } from './helpers.ts'
import { controlBox } from './tokens.ts'

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    if (statSync(path).isDirectory()) return sources(path)
    return /\.tsx$/.test(name) && !/\.test\./.test(name) ? [path] : []
  })
}

// jsdom/happy-dom do no layout, so the size system is checked where it is defined and where it could be bypassed;
// the real heights at 360 and 390 px are checked in the browser (see HANDOFF).
describe('size tokens', () => {
  it('every button variant shares the one control box (height and corners)', () => {
    for (const variant of ['primary', 'secondary', 'soft', 'danger', 'link', 'danger-link'] as const) {
      expect(buttonClass(variant)).toContain(controlBox)
    }
    expect(controlBox).toBe('min-h-11 rounded-control')
  })

  it('no screen sizes a control on its own: only the 44 px control height (and the 56 px tab bar) appear in class names', () => {
    const offenders = sources(join(import.meta.dirname, '..')).flatMap((file) =>
      readFileSync(file, 'utf8')
        .split('\n')
        .filter((line) => /(?<![\w-])(?:min-)?h-(?!11\b|14\b)\d/.test(line) && /<(?:button|input|select|textarea|Button|Field)/.test(line))
        .map((line) => `${file}: ${line.trim()}`),
    )
    expect(offenders).toEqual([])
  })

  it('a button inside a plain two-column grid would stretch to the neighbour: rows with fields use FieldRow or InlineRow', () => {
    const offenders = sources(join(import.meta.dirname, '..')).flatMap((file) => {
      const lines = readFileSync(file, 'utf8').split('\n')
      return lines.flatMap((line, index) => {
        if (!/className="[^"]*\bgrid-cols-[23]\b/.test(line) || /items-start|items-end/.test(line)) return []
        const block = lines.slice(index + 1, index + 12).join('\n').split('</div>')[0]!
        return /<Field\b|<Select\b/.test(block) ? [`${file}:${index + 1}`] : []
      })
    })
    expect(offenders).toEqual([])
  })
})

/// <reference types="node" />
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { afterEach, describe, expect, it } from 'vitest'
import { setLanguage } from '../i18n/index.ts'
import { addressDetails, addressTitle, formatDetail, formatFloor, type DetailField } from './address.ts'

afterEach(() => setLanguage(null))

type DetailCase = { field: DetailField; lang: 'uz' | 'ru' | 'en'; value: string | null; expected: string | null }

// The bot summary's formatter (AddressDetailFormat, tests/Domain.Tests) runs the same cases: one rule for both.
const fixture = JSON.parse(readFileSync(join(import.meta.dirname, '../../../../tests/fixtures/address-details.json'), 'utf8')) as {
  cases: DetailCase[]
}

describe('one rule for entrance, floor and apartment (shared with the bot summary)', () => {
  it('reads the shared cases', () => {
    expect(new Set(fixture.cases.map((row) => row.field))).toEqual(new Set(['entrance', 'floor', 'apartment']))
  })

  it.each(fixture.cases)('$field ($lang) "$value" → $expected', ({ field, lang, value, expected }) => {
    setLanguage(lang)
    expect(formatDetail(field, value)).toBe(expected)
  })
})

describe('one formatter for the floor (every address kind)', () => {
  it('a bare number reads as a floor in the display language', () => {
    expect(formatFloor('4')).toBe('4-qavat')
    setLanguage('ru')
    expect(formatFloor('4')).toBe('4 этаж')
  })

  it('what the cook typed in words stays as typed', () => {
    expect(formatFloor('3-qavat')).toBe('3-qavat')
    expect(formatFloor('yer osti')).toBe('yer osti')
    expect(formatFloor(null)).toBeNull()
    expect(formatFloor('  ')).toBeNull()
  })

  it('titles a personal and a shared address alike', () => {
    expect(addressTitle('Uy', '4')).toBe('Uy, 4-qavat')
    expect(addressTitle('IT Park', '3-qavat')).toBe('IT Park, 3-qavat')
    expect(addressTitle('Ish', null)).toBe('Ish')
    setLanguage('ru')
    expect(addressTitle('Дом', '4')).toBe('Дом, 4 этаж')
  })

  it('the details line does not repeat a label the value already has', () => {
    const address = { addressText: 'Navoiy 12', entrance: '2', floor: '4', apartment: '17', landmark: null }
    expect(addressDetails(address)).toBe('Navoiy 12, kirish 2, 4-qavat, xonadon 17')
    expect(addressDetails({ ...address, entrance: '2-kirish', floor: '3-qavat', apartment: '17-xonadon' })).toBe(
      'Navoiy 12, 2-kirish, 3-qavat, 17-xonadon',
    )
  })

  it('the landmark always keeps its label (free text)', () => {
    const address = { addressText: null, entrance: null, floor: null, apartment: null, landmark: 'Makro yonida' }
    expect(addressDetails(address)).toBe("mo'ljal: Makro yonida")
    setLanguage('ru')
    expect(addressDetails({ ...address, landmark: '5' })).toBe('ориентир: 5')
  })
})

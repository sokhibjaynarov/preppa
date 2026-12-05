import { afterEach, describe, expect, it } from 'vitest'
import { setLanguage } from '../i18n/index.ts'
import { addressDetails, addressTitle, formatFloor } from './address.ts'

afterEach(() => setLanguage(null))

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

  it('the details line does not repeat "qavat" before the floor', () => {
    const address = { addressText: 'Navoiy 12', entrance: '2', floor: '4', apartment: '17', landmark: null }
    expect(addressDetails(address)).toBe('Navoiy 12, kirish 2, 4-qavat, xonadon 17')
    expect(addressDetails({ ...address, floor: '3-qavat' })).toBe('Navoiy 12, kirish 2, 3-qavat, xonadon 17')
  })
})

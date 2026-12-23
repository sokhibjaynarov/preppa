import { describe, expect, it } from 'vitest'
import { kmProblem, toKm } from './checks.ts'

describe('kilometres as people type them', () => {
  it.each([
    ['2,5', 2.5],
    ['2.5', 2.5],
    [' 12 ', 12],
    ['', null],
    ['ikki', Number.NaN],
    ['1 000', Number.NaN],
  ])('reads %j as %d', (text, value) => expect(toKm(text)).toBe(value))

  // The server keeps one decimal: a second one would come back rounded.
  it.each([
    [2.5, null],
    [0.3, null],
    [2.55, "0,1 dan 50 gacha bo'lsin"],
    [0, "0,1 dan 50 gacha bo'lsin"],
    [51, "0,1 dan 50 gacha bo'lsin"],
    [Number.NaN, 'Km ni raqam bilan kiriting, masalan 2,5'],
    [null, null],
  ])('%d is answered with %j', (km, problem) => expect(kmProblem(km, { min: 0.1, max: 50 })).toBe(problem))
})

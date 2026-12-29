import { describe, expect, it } from 'vitest'
import { uz } from '../src/i18n/uz.ts'
import { filesFrom, shownBy } from './onlyUsedTexts.ts'

describe('the texts a site is built with', () => {
  const files = filesFrom('src/store/main.tsx')
  const shown = shownBy(files, ['code_'])

  it('follows imports that run, not types', () => {
    expect(files.some((file) => file.endsWith('customer/setText.ts'))).toBe(true)
    expect(files.some((file) => file.endsWith('api/contract.generated.ts'))).toBe(false)
  })

  it('keeps what the site shows: named, put together from a category, and the refusal it knows', () => {
    expect(['loading', 'sum', 'custAllDishes', 'cat_soup', 'lang_en', 'code_site_unavailable', 'deliveryLineTaxi'].filter((key) => key in uz && !shown(key))).toEqual([])
  })

  it("leaves the cook's and the customer's other texts out", () => {
    expect(['code_dish_not_found', 'retryPost', 'custOrderButton'].filter(shown)).toEqual([])
    expect(Object.keys(uz).filter(shown).length).toBeLessThan(150)
  })
})

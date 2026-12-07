import { describe, expect, it } from 'vitest'
import { dishCategories } from './types.ts'

describe('dishCategories', () => {
  it('lists "other" (bread and the rest) last', () => {
    expect(dishCategories).toEqual(['first_course', 'second_course', 'salad', 'drink', 'dessert', 'other'])
  })
})

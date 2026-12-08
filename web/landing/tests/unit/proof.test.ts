import assert from 'node:assert/strict'
import { describe, it } from 'node:test'
import { cookStories } from '../../src/data/stories.ts'
import { visibleStories } from '../../src/lib/proof.ts'
import type { CookStory } from '../../src/lib/proof.ts'

const story = (patch: Partial<CookStory> = {}): CookStory => ({
  name: 'Malika',
  place: 'Chilonzor',
  quote: { uz: 'Juda qulay', ru: 'Очень удобно' },
  approved: true,
  ...patch,
})

describe('proof section', () => {
  it('is off in production: no stories are shipped until a cook agrees to be quoted', () => {
    assert.deepEqual(cookStories, [])
    assert.deepEqual(visibleStories(cookStories, 'uz'), [])
    assert.deepEqual(visibleStories(cookStories, 'ru'), [])
    assert.deepEqual(visibleStories(cookStories, 'en'), [])
  })

  it('shows an approved story with a name and a quote', () => {
    assert.equal(visibleStories([story()], 'uz').length, 1)
    assert.equal(visibleStories([story()], 'ru').length, 1)
  })

  it('hides a story that is not approved', () => {
    assert.deepEqual(visibleStories([story({ approved: false })], 'uz'), [])
  })

  it('hides a story with no name or no quote in the page language', () => {
    assert.deepEqual(visibleStories([story({ name: ' ' })], 'uz'), [])
    assert.deepEqual(visibleStories([story({ quote: { uz: 'Juda qulay', ru: '' } })], 'ru'), [])
    assert.equal(visibleStories([story({ quote: { uz: 'Juda qulay', ru: '' } })], 'uz').length, 1)
    // no English quote: the story stays off /en/ only
    assert.deepEqual(visibleStories([story()], 'en'), [])
    assert.equal(visibleStories([story({ quote: { uz: 'Juda qulay', ru: 'Очень удобно', en: 'So handy' } })], 'en').length, 1)
  })
})

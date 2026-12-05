import { beforeEach, describe, expect, it } from 'vitest'
import { parseLaunch } from './launch.ts'

const ref = '17_0123456789abcdef'

describe('customer launch', () => {
  beforeEach(() => window.sessionStorage.clear())

  it('reads the group post start parameter: menu and signed group', () => {
    expect(parseLaunch('?b=42', `m_5_g_${ref}`, 42)).toEqual({ menuId: 5, groupRef: ref, page: null })
  })

  it('reads a start parameter with a menu only', () => {
    expect(parseLaunch('?b=42', 'm_5', 42)).toEqual({ menuId: 5, groupRef: null, page: null })
  })

  it("reads the bot button's query (two-click path and /orders)", () => {
    expect(parseLaunch(`?b=42&m=7&g=${ref}`, null, 42)).toEqual({ menuId: 7, groupRef: ref, page: null })
    expect(parseLaunch('?b=42&p=orders', null, 42)).toEqual({ menuId: null, groupRef: null, page: 'orders' })
    // The bot's "Mini App'ga qaytish" button after the map fallback's location.
    expect(parseLaunch('?b=42&p=location', null, 42)).toEqual({ menuId: null, groupRef: null, page: 'location' })
  })

  it('takes the group from the current launch only: a launch without one clears what an earlier launch left', () => {
    window.sessionStorage.setItem('oshpazim.group.42', ref) // left by an earlier group launch in this webview
    expect(parseLaunch('?b=42', 'm_5', 42).groupRef).toBeNull()
    expect(window.sessionStorage.getItem('oshpazim.group.42')).toBeNull()

    expect(parseLaunch('?b=42', `m_5_g_${ref}`, 42).groupRef).toBe(ref)
    expect(parseLaunch('?b=42&p=orders', null, 42).groupRef).toBeNull() // /orders, later in the same session
  })

  it('drops a malformed group ref and anything else in the start parameter', () => {
    expect(parseLaunch('?b=42&g=17', null, 42).groupRef).toBeNull()
    expect(parseLaunch('?b=42', 'm_5_g_17_XYZ', 42)).toEqual({ menuId: null, groupRef: null, page: null })
  })

  it('keeps the group per bot', () => {
    parseLaunch(`?b=42&g=${ref}`, null, 42)
    expect(parseLaunch('?b=43', null, 43).groupRef).toBeNull()
  })
})

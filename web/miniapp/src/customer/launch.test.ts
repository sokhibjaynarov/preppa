import { beforeEach, describe, expect, it } from 'vitest'
import { markWebCartTaken, parseLaunch } from './launch.ts'

const ref = '17_0123456789abcdef'

describe('customer launch', () => {
  beforeEach(() => window.sessionStorage.clear())

  it('reads the group post start parameter: menu and signed group', () => {
    expect(parseLaunch('?b=42', `m_5_g_${ref}`, 42)).toEqual({ menuId: 5, groupRef: ref, page: null, webCart: null })
  })

  it('reads a start parameter with a menu only', () => {
    expect(parseLaunch('?b=42', 'm_5', 42)).toEqual({ menuId: 5, groupRef: null, page: null, webCart: null })
  })

  it("reads the bot button's query (two-click path and /orders)", () => {
    expect(parseLaunch(`?b=42&m=7&g=${ref}`, null, 42)).toEqual({ menuId: 7, groupRef: ref, page: null, webCart: null })
    expect(parseLaunch('?b=42&p=orders', null, 42)).toEqual({ menuId: null, groupRef: null, page: 'orders', webCart: null })
    // The bot's "Mini App'ga qaytish" button after the map fallback's location.
    expect(parseLaunch('?b=42&p=location', null, 42)).toEqual({ menuId: null, groupRef: null, page: 'location', webCart: null })
  })

  it('takes the group from the current launch only: a launch without one clears what an earlier launch left', () => {
    window.sessionStorage.setItem('preppa.group.42', ref) // left by an earlier group launch in this webview
    expect(parseLaunch('?b=42', 'm_5', 42).groupRef).toBeNull()
    expect(window.sessionStorage.getItem('preppa.group.42')).toBeNull()

    expect(parseLaunch('?b=42', `m_5_g_${ref}`, 42).groupRef).toBe(ref)
    expect(parseLaunch('?b=42&p=orders', null, 42).groupRef).toBeNull() // /orders, later in the same session
  })

  it('drops a malformed group ref and anything else in the start parameter', () => {
    expect(parseLaunch('?b=42&g=17', null, 42).groupRef).toBeNull()
    expect(parseLaunch('?b=42', 'm_5_g_17_XYZ', 42)).toEqual({ menuId: null, groupRef: null, page: null, webCart: null })
  })

  it('keeps the group per bot', () => {
    parseLaunch(`?b=42&g=${ref}`, null, 42)
    expect(parseLaunch('?b=43', null, 43).groupRef).toBeNull()
  })

  it("reads a cart of the cook's site from the link and from the bot's button, and nothing that is not a token", () => {
    const token = 'site-cart_site-cart_01'
    expect(parseLaunch('?b=42', `w_${token}`, 42)).toEqual({ menuId: null, groupRef: null, page: null, webCart: token })
    expect(parseLaunch(`?b=42&w=${token}`, null, 42).webCart).toBe(token)
    for (const wrong of ['w_', `w_${token}x`, 'w_../../customer/me00000', `W_${token}`]) expect(parseLaunch('?b=42', wrong, 42).webCart).toBeNull()
    expect(parseLaunch('?b=42&w=..%2Fme', null, 42).webCart).toBeNull()
  })

  it('takes a cart of the site once a session: a reload opens its menu, another cart is a new one', () => {
    const [first, second] = ['site-cart_site-cart_01', 'site-cart_site-cart_02']
    markWebCartTaken(42, first, 5)
    expect(parseLaunch('?b=42', `w_${first}`, 42)).toMatchObject({ menuId: 5, webCart: null })
    expect(parseLaunch('?b=42', `w_${second}`, 42)).toMatchObject({ menuId: null, webCart: second })
    expect(parseLaunch('?b=43', `w_${first}`, 43).webCart).toBe(first)
  })
})

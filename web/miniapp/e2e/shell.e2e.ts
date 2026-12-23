import { expect, test } from '@playwright/test'
import type { Page, Request } from '@playwright/test'
import { openApp } from './kit.ts'
import { customerMenu, me, menuDay, menuDays } from '../src/test/customerFixtures.ts'

// The shell of the Mini App in a real browser: a screen whose file is gone after a deploy (an old page asks for it) never
// leaves a blank page. The page reloads itself once, signs the same person in again (Telegram's launch parameters survive
// the reload) and then offers a button; the courier's page keeps its link.

const customer = {
  '/api/customer/me': me(),
  '/api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
  '/api/customer/menus/5': customerMenu(),
  '/api/customer/addresses': [],
}

const isPost = (path: string) => (request: Request) => request.method() === 'POST' && new URL(request.url()).pathname === path

/** The bodies of every POST to `path`, as they come. */
function posts(page: Page, path: string): Record<string, unknown>[] {
  const bodies: Record<string, unknown>[] = []
  page.on('request', (request) => {
    if (isPost(path)(request)) bodies.push(request.postDataJSON() as Record<string, unknown>)
  })
  return bodies
}

test("a page whose script does not come says what to do: after a few seconds, or at once without the styles too", async ({ page }) => {
  const words = page.getByText('Ochilmasa, yopib, qaytadan oching.')
  await page.route('**/assets/index-*.js', (route) => route.abort())
  await page.goto('/')
  await expect(words).toBeAttached()
  await expect(words).toBeHidden()
  await expect(words).toBeVisible({ timeout: 15_000 })

  await page.route('**/assets/index-*.css', (route) => route.abort())
  await page.reload()
  await expect(words).toBeVisible({ timeout: 2_000 })
})

test('a screen whose file is gone: one reload with the same Telegram session, then a button; the tab bar stays', async ({ page }) => {
  const signIns = posts(page, '/api/auth/miniapp')
  const reports = posts(page, '/api/client-errors')
  await page.route('**/assets/HistoryScreen-*.js', (route) => route.fulfill({ status: 404, body: '' }))
  await openApp(page, 390, customer, { roles: [], query: '&m=5' })
  await expect(page.getByRole('heading', { name: 'Plov' })).toBeVisible()
  expect(signIns).toHaveLength(1)

  const reloaded = page.waitForRequest(isPost('/api/auth/miniapp'))
  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await reloaded
  await expect(page.getByRole('heading', { name: 'Plov' })).toBeVisible()
  expect(signIns).toHaveLength(2)
  expect(signIns[1]).toEqual(signIns[0])

  await page.getByRole('button', { name: 'Buyurtmalarim' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Xatolik yuz berdi' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Qayta yuklash' })).toBeVisible()
  await expect(page.getByRole('navigation')).toBeVisible()
  expect(signIns).toHaveLength(2)

  await page.getByRole('button', { name: 'Profil' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Profil' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Xatolik yuz berdi' })).toHaveCount(0)

  expect(reports.map(({ app, kind, route }) => ({ app, kind, route }))).toEqual([
    { app: 'miniapp', kind: 'chunk', route: '/customer/orders' },
    { app: 'miniapp', kind: 'chunk', route: '/customer/orders' },
  ])
  expect(JSON.stringify(reports)).not.toMatch(/https?:|tgWebApp|Malika|7000000001/)
})

test("the courier's page keeps its link over the reload, and no report names it", async ({ page }) => {
  const token = 'AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'
  const reports = posts(page, '/api/client-errors')
  let missing = true
  await page.route('**/assets/CourierApp-*.js', (route) => {
    if (!missing) return route.continue()
    missing = false
    return route.fulfill({ status: 404, body: '' })
  })
  const tokens: (string | undefined)[] = []
  await page.route('**/api/courier/page', (route) => {
    tokens.push(route.request().headers()['x-courier-token'])
    return route.fulfill({
      json: { language: 'uz', cookName: 'Malika opa', courierName: 'Jasur', menuDate: '2026-12-05', expiresAt: '2026-12-06T10:00:00Z', started: false, stops: [] },
    })
  })

  await page.goto(`/c/${token}`)

  await expect(page.getByRole('heading', { level: 1, name: 'Yetkazish' })).toBeVisible()
  expect(new URL(page.url()).pathname).toBe(`/c/${token}`)
  expect(tokens.every((sent) => sent === token)).toBe(true)
  expect(reports).toEqual([expect.objectContaining({ app: 'courier', kind: 'chunk', route: '/c/:token' })])
  expect(JSON.stringify(reports)).not.toContain(token)
})

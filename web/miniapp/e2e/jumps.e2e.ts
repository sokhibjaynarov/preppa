import { expect, test } from '@playwright/test'
import type { Locator, Page } from '@playwright/test'
import { openApp } from './kit.ts'
import { doneChecklist, menu, plov, today } from '../src/test/fixtures.ts'

// Nothing is inserted above a button that is already on the screen: a tap that starts while an answer is still on its
// way must land on what it was aimed at. One answer of each screen is held back and the button compared.

// "Bugun" with a later menu does not ask for the dishes: the other screens' questions stay unanswered until they open.
const later = { id: 4, date: '2026-12-08', deadlineAt: '2026-12-08T06:00:00Z', status: 'open', publishAt: null, orders: 2, total: 60000 }
const noMenu = today({ date: '2026-12-07' })

const responses: Record<string, unknown> = {
  '/api/cook/today': today({ date: '2026-12-07', next: later as never }),
  '/api/cook/start': doneChecklist,
  '/api/cook/dishes': [plov],
  '/api/cook/menus': [],
  '/api/cook/groups': [{ id: 1, chatId: -1001, title: 'IT Park', memberCount: 40, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] }],
  '/api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_x' },
}

/** Holds the answer of `path` until the returned function is called. */
async function hold(page: Page, path: string, json: unknown): Promise<() => void> {
  let release: () => void = () => {}
  const gate = new Promise<void>((resolve) => (release = resolve))
  await page.route(`**${path}`, async (route) => {
    await gate
    await route.fulfill({ json })
  })
  return release
}

/** The button (when it is already there) is where it was after the held answer has arrived. */
async function stays(page: Page, button: Locator, release: () => void, arrived: Locator) {
  await page.waitForTimeout(500) // the other answers are drawn
  const before = (await button.count()) > 0 ? await button.boundingBox() : null
  release()
  await expect(arrived).toBeVisible()
  await expect(button).toBeVisible()
  if (before) expect(await button.boundingBox()).toEqual(before)
  return before
}

async function open(page: Page, extra: Record<string, unknown> = {}) {
  await openApp(page, 390, { ...responses, ...extra })
  await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
}

const tab = (page: Page, name: string) => page.getByRole('navigation').getByRole('button', { name, exact: true }).click()

test('Menyu: the two buttons do not move when the menu list arrives', async ({ page }) => {
  await open(page)
  const release = await hold(page, '/api/cook/menus', [])
  await tab(page, 'Menyu')
  const before = await stays(page, page.getByRole('button', { name: 'Yangi menyu' }), release, page.getByText("Hali menyu yo'q"))
  expect(before, 'the button does not wait for the list').not.toBeNull()
})

test('Menyu: the rows of the list do not move when the dishes arrive', async ({ page }) => {
  const list = [{ id: 5, date: '2026-12-06', deadlineAt: '2026-12-06T06:00:00Z', status: 'closed' }]
  await open(page, { '/api/cook/menus': list })
  const release = await hold(page, '/api/cook/dishes', [plov])
  await tab(page, 'Menyu')
  await stays(page, page.getByRole('button', { name: /06\.12\.2026/ }), release, page.getByRole('button', { name: 'Yangi menyu' }))
})

test('Bugun: a button does not move when the start card arrives', async ({ page }) => {
  const unfinished = { ...doneChecklist, groups: 0 }
  await open(page)
  const release = await hold(page, '/api/cook/start', unfinished)
  await page.reload()
  await stays(page, page.getByRole('button', { name: 'Ochish' }), release, page.getByRole('region', { name: 'Boshlash' }))
})

test('Bugun: an open earlier menu does not move when the dishes arrive', async ({ page }) => {
  const earlier = { id: 4, date: '2026-12-06', deadlineAt: '2026-12-07T06:00:00Z', status: 'open', publishAt: null, orders: 2, total: 60000 }
  await open(page, { '/api/cook/today': { ...noMenu, stillOpen: [earlier] } })
  const release = await hold(page, '/api/cook/dishes', [plov])
  await page.reload()
  await stays(page, page.locator('main').getByRole('button', { name: 'Buyurtmalar' }), release, page.getByRole('button', { name: 'Yangi menyu' }))
})

test('Guruhlar: a group does not move when the link arrives', async ({ page }) => {
  await open(page)
  const release = await hold(page, '/api/cook/group-link', { link: 'https://t.me/malika_bot?startgroup=g_x' })
  await tab(page, "Ko'proq")
  await page.getByText('Guruhlar', { exact: true }).click()
  await stays(page, page.getByRole('button', { name: 'IT Park' }), release, page.getByRole('link', { name: /guruhga/ }))
})

test('Taomlar: the archive link does not move when the dishes arrive', async ({ page }) => {
  await open(page, { '/api/cook/menus/5': menu() })
  const release = await hold(page, '/api/cook/dishes', [plov, { ...plov, id: 2, name: 'Salat' }])
  await tab(page, 'Taomlar')
  await stays(page, page.getByRole('button', { name: "Arxivni ko'rsatish" }), release, page.getByRole('button', { name: /Salat/ }))
})

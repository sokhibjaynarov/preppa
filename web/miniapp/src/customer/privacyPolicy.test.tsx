import { fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, itPark, me, menuDays, newcomer } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const opened = vi.hoisted(() => ({ links: [] as string[] }))
vi.mock('../telegram/sdk.ts', async (original) => ({
  ...(await original<typeof import('../telegram/sdk.ts')>()),
  openExternalLink: (url: string) => {
    opened.links.push(url)
    return true
  },
}))

const routes = {
  'GET /api/customer/me': me(),
  'GET /api/customer/menus/available': menuDays(),
  'GET /api/customer/menus/5': customerMenu(),
  'GET /api/customer/addresses': [itPark],
}

/** A newcomer with a dish in the cart: the app is about to ask for the phone. */
async function openFirstEntry() {
  const user = userEvent.setup()
  renderCustomer(fakeApi({ ...routes, 'GET /api/customer/me': newcomer() }).api)
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('button', { name: 'Telefon raqamni yuborish' })
}

describe('the link to the privacy policy', () => {
  beforeEach(() => {
    opened.links = []
  })
  afterEach(() => {
    vi.unstubAllEnvs()
    setLanguage(null)
  })

  it('stands where the phone is asked for and opens outside the Mini App', async () => {
    vi.stubEnv('VITE_PRIVACY_URL', 'https://preppa.example/privacy/')
    await openFirstEntry()

    const link = screen.getByRole('link', { name: 'Maxfiylik siyosati' })
    expect(link).toHaveAttribute('href', 'https://preppa.example/privacy/')
    // False: the page is opened by Telegram alone, not by the browser once more.
    expect(fireEvent.click(link)).toBe(false)
    expect(opened.links).toEqual(['https://preppa.example/privacy/'])
  })

  // web/landing/tests/unit/legal.test.ts compares the names with the page's own title.
  it.each([
    ['uz', 'Profil', 'Maxfiylik siyosati', 'https://preppa.example/privacy/'],
    ['ru', 'Профиль', 'Политика конфиденциальности', 'https://preppa.example/ru/privacy/'],
    ['en', 'Profile', 'Privacy policy', 'https://preppa.example/en/privacy/'],
  ] as const)('stands in the profile and leads to the page in the language of the app (%s)', async (language, profile, name, url) => {
    vi.stubEnv('VITE_PRIVACY_URL', 'https://preppa.example/privacy/')
    renderCustomer(fakeApi({ ...routes, 'GET /api/customer/me': me({ user: { firstName: 'Aziz', phone: null, language } }) }).api)
    await userEvent.setup().click(await screen.findByRole('button', { name: profile }))

    expect(await screen.findByRole('link', { name })).toHaveAttribute('href', url)
  })

  it('is nowhere while the landing does not publish the page', async () => {
    vi.stubEnv('VITE_PRIVACY_URL', '')
    await openFirstEntry()
    expect(screen.queryByRole('link')).not.toBeInTheDocument()
  })

  it('is not in the profile either', async () => {
    vi.stubEnv('VITE_PRIVACY_URL', '')
    renderCustomer(fakeApi(routes).api)
    await userEvent.setup().click(await screen.findByRole('button', { name: 'Profil' }))
    await screen.findByRole('button', { name: "Ma'lumotlarimni o'chirish" })
    expect(screen.queryByRole('link')).not.toBeInTheDocument()
  })
})

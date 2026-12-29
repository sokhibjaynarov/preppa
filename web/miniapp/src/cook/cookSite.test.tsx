import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookSettings, CookSite } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// "Saytim" (docs/superpowers/specs/2026-12-29-cook-site.md, criteria 19, 20, 22, 23).

const none: CookSite = {
  hostSuffix: '.preppa.uz', slug: null, suggestion: 'aziza-oshxonasi', url: null, enabled: false, about: null, instagram: null, accent: 'berry', slugLockedUntil: null,
}
const open: CookSite = { ...none, slug: 'aziza', suggestion: null, url: 'https://aziza.preppa.uz', enabled: true, about: 'Uy taomlari', instagram: 'aziza.osh', accent: 'teal' }

const settings = {
  displayName: 'Aziza', photoUrl: null, district: null, workDays: [1], defaultDeadline: null, defaultDeliveryFrom: null, defaultDeliveryTo: null, cardNumber: null, cardHolder: null,
  language: 'uz', notifyEachOrder: false, subscription: { status: 'trial', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null }, bot: null,
} as CookSettings

const saved = (body: unknown): CookSite => {
  const input = body as { slug: string; enabled: boolean }
  return { ...none, ...input, suggestion: null, url: `https://${input.slug}.preppa.uz` } as CookSite
}
const nameField = () => screen.findByLabelText('Sayt nomi')
const save = (user: ReturnType<typeof userEvent.setup>) => user.click(screen.getByRole('button', { name: 'Saqlash' }))

describe('the row in the settings', () => {
  afterEach(() => setLanguage(null))

  it('says the address and whether it is open, and leads to the site', async () => {
    const user = userEvent.setup()
    renderCook(fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/site': open }).api, { name: 'settings' })

    const row = await screen.findByRole('button', { name: /Saytim/ })
    expect(within(row).getByText('aziza.preppa.uz · Ochiq')).toBeInTheDocument()
    await user.click(row)

    expect(await screen.findByRole('heading', { name: 'Saytim' })).toBeInTheDocument()
  })

  it('is not there on a server without sites, nor when the question fails', async () => {
    const off = renderCook(fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/site': { ...none, hostSuffix: null } }).api, { name: 'settings' })
    expect(await screen.findByRole('button', { name: /Yetkazish shartlari/ })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Saytim/ })).not.toBeInTheDocument()
    off.unmount()

    renderCook(fakeApi({ 'GET /api/cook/settings': settings }).api, { name: 'settings' })
    expect(await screen.findByRole('button', { name: /Yetkazish shartlari/ })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Saytim/ })).not.toBeInTheDocument()
  })
})

describe('the site', () => {
  afterEach(() => {
    setLanguage(null)
    vi.unstubAllGlobals()
  })

  it('says what everybody will see before it is opened, and opens with the suggested name', async () => {
    const user = userEvent.setup()
    let site = none
    const { api, calls } = fakeApi({
      'GET /api/cook/site': () => site,
      'GET /api/cook/site/slug?value=aziza-oshxonasi': { state: 'free', suggestion: null },
      'PUT /api/cook/site': (body: unknown) => (site = { ...saved(body), instagram: 'aziza.osh' }),
    })
    renderCook(api, { name: 'site' })

    expect(await nameField()).toHaveValue('aziza-oshxonasi')
    expect(screen.getByText(/^Hammaga ko'rinadi: .*narxlar/)).toBeInTheDocument()
    expect(screen.getByText(/^Ko'rinmaydi: telefon, karta/)).toBeInTheDocument()
    expect(await screen.findByText("aziza-oshxonasi.preppa.uz bo'sh")).toBeInTheDocument()
    expect(screen.getByRole('checkbox', { name: 'Saytni hammaga ochish' })).not.toBeChecked()
    expect(screen.queryByRole('button', { name: 'Havolani nusxalash' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('checkbox', { name: 'Saytni hammaga ochish' }))
    await user.type(screen.getByLabelText('Oshxona haqida qisqacha'), ' Uy taomlari ')
    await user.type(screen.getByLabelText('Instagram (ixtiyoriy)'), 'https://instagram.com/Aziza.osh/')
    await user.click(screen.getByRole('radio', { name: 'Yashil' }))
    await save(user)

    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      slug: 'aziza-oshxonasi', enabled: true, about: 'Uy taomlari', instagram: 'https://instagram.com/Aziza.osh/', accent: 'green',
    })
    // As the server keeps it, not as it was pasted.
    expect(screen.getByLabelText('Instagram (ixtiyoriy)')).toHaveValue('aziza.osh')
    expect(screen.getByText('aziza-oshxonasi.preppa.uz')).toBeInTheDocument()
  })

  it('gives the link of an open site to copy and to look at', async () => {
    const user = userEvent.setup()
    const opened = vi.fn(() => ({}))
    vi.stubGlobal('open', opened)
    renderCook(fakeApi({ 'GET /api/cook/site': open }).api, { name: 'site' })

    await user.click(await screen.findByRole('button', { name: 'Havolani nusxalash' }))
    expect(await screen.findByText('Havola nusxalandi')).toBeInTheDocument()
    expect(await navigator.clipboard.readText()).toBe('https://aziza.preppa.uz')
    await user.click(screen.getByRole('button', { name: "Saytni ko'rish" }))
    expect(opened).toHaveBeenCalledWith('https://aziza.preppa.uz', '_blank', 'noopener,noreferrer')
  })

  it("offers a free name in place of somebody else's, and sends no name that cannot be", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/site': open,
      'GET /api/cook/site/slug?value=malika': { state: 'taken', suggestion: 'malika-2' },
      'GET /api/cook/site/slug?value=malika-2': { state: 'free', suggestion: null },
      'GET /api/cook/site/slug?value=admin': { state: 'reserved', suggestion: 'oshxona-admin' },
      'PUT /api/cook/site': saved,
    })
    renderCook(api, { name: 'site' })
    const field = await nameField()

    // Half typed: nothing is asked and nothing is said until the save.
    await user.clear(field)
    await user.type(field, 'a-')
    expect(screen.queryByText(/^3–30 ta belgi/)).not.toBeInTheDocument()
    await save(user)
    expect(await screen.findByText(/^3–30 ta belgi/)).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'PUT' || call.path.endsWith('=a-'))).toEqual([])

    await user.clear(field)
    await user.type(field, 'Malika')
    expect(await screen.findByText('Bu nomni boshqa oshpaz olgan')).toBeInTheDocument()
    await save(user)
    expect(field).toHaveFocus()

    await user.clear(field)
    await user.type(field, 'admin')
    expect(await screen.findByText('Bu nom platformaga tegishli, boshqasini tanlang')).toBeInTheDocument()

    await user.clear(field)
    await user.type(field, 'malika')
    await user.click(await screen.findByRole('button', { name: 'malika-2 nomini olish' }))
    expect(await screen.findByText("malika-2.preppa.uz bo'sh")).toBeInTheDocument()
    expect(screen.getByText(/^Eski havola yangisiga olib boradi/)).toBeInTheDocument()
    await save(user)
    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ slug: 'malika-2', enabled: true, about: 'Uy taomlari', accent: 'teal' }))
  })

  it('a name changed a short time ago is locked until its day; the rest is saved', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/site': { ...open, slugLockedUntil: '2027-01-27T20:00:00Z' }, 'PUT /api/cook/site': saved })
    renderCook(api, { name: 'site' })

    expect(await nameField()).toBeDisabled()
    // Tashkent's day, not UTC's.
    expect(screen.getByText("Nomni 28.01.2027 dan boshlab o'zgartirish mumkin.")).toBeInTheDocument()
    await user.click(screen.getByRole('checkbox', { name: 'Saytni hammaga ochish' }))
    await save(user)
    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ slug: 'aziza', enabled: false }))
  })

  it('a name changed on another phone meanwhile: the refusal is said, and the next save passes', async () => {
    const user = userEvent.setup()
    let site = open
    const { api, calls } = fakeApi({
      'GET /api/cook/site': () => site,
      'GET /api/cook/site/slug?value=malika': { state: 'free', suggestion: null },
      'PUT /api/cook/site': (body: unknown) => {
        if ((body as { slug: string }).slug !== 'aziza-osh') {
          site = { ...open, slug: 'aziza-osh', url: 'https://aziza-osh.preppa.uz', slugLockedUntil: '2027-01-27T20:00:00Z' }
          throw new ApiError(409, { code: 'slug_locked' })
        }
        return site
      },
    })
    renderCook(api, { name: 'site' })
    const field = await nameField()
    await user.clear(field)
    await user.type(field, 'malika')
    await save(user)

    expect(await screen.findByText("Sayt nomini 30 kunda bir marta o'zgartirish mumkin")).toBeInTheDocument()
    expect(await nameField()).toHaveValue('aziza-osh')
    await save(user)
    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'PUT')).toHaveLength(2)
  })

  it('a field the server refuses is named', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/site': open,
      'PUT /api/cook/site': () => {
        throw new ApiError(400, { errors: { instagram: ['An Instagram username or a link to the profile.'] } })
      },
    })
    renderCook(api, { name: 'site' })
    await user.type(await screen.findByLabelText('Instagram (ixtiyoriy)'), ' va boshqa')
    await save(user)

    expect(await screen.findByText('Instagram nomini yoki profil havolasini yozing')).toBeInTheDocument()
    expect(screen.getByLabelText('Instagram (ixtiyoriy)')).toHaveFocus()
  })
})

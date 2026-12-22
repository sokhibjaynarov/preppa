import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import type { CustomerAddress, CustomerDeliveryTerms } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import type { Language } from '../i18n/index.ts'
import { customerMenu, customerOrder, deliveryTerms, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

// 19-qadam "Yetkazish shartlari": the customer's menu card and the cart (C1–C5 of the approved designs).

const pickup = { text: 'Amir Temur 12', landmark: 'Yashil darvoza', note: "Tayyor bo'lganda bot yozadi", point: { lat: 41.31, lng: 69.28 } }
const distance = deliveryTerms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, freeFromPortions: 5, pickup })
const near: CustomerAddress = { ...home, distanceKm: 3.2, isDefault: true }
const far: CustomerAddress = { ...home, distanceKm: 9, isDefault: true }

const plenty = customerMenu({ items: customerMenu().items.map((item) => ({ ...item, remaining: null })) })
const pickedUp = customerOrder({
  fulfillment: 'pickup',
  addressId: null,
  addressName: 'Amir Temur 12',
  address: { kind: 'shared', name: 'Amir Temur 12', lat: 41.31, lng: 69.28, addressText: null, entrance: null, floor: null, apartment: null, landmark: 'Yashil darvoza', note: null },
  items: [{ menuItemId: 11, dishId: 1, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 }],
  subtotal: 30000,
  deliveryFee: 0,
  total: 30000,
})

function world(terms: CustomerDeliveryTerms, address: CustomerAddress = near, language: Language = 'uz') {
  return fakeApi({
    'GET /api/customer/me': me({
      cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery: terms },
      user: { firstName: 'Aziz', phone: '+998901234567', language },
      profile: { id: 9, address, canMessage: true, remindersEnabled: false },
    }),
    'GET /api/customer/menus/5': plenty,
    'GET /api/customer/addresses': [address, itPark],
    'POST /api/customer/menus/5/orders': { order: pickedUp },
    'GET /api/customer/orders/40': pickedUp,
  })
}

async function toCart(user: ReturnType<typeof userEvent.setup>, qty = 1) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  for (let i = 1; i < qty; i++) await user.click(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

describe('menu: the delivery terms card (C1)', () => {
  it('shows the terms in plain sentences, one per line', async () => {
    const { api } = world(distance)
    renderCustomer(api)

    const card = await screen.findByRole('region', { name: 'Yetkazish shartlari' })
    expect(within(card).getByText("Yetkazish: 10 000 so'm + har km uchun 2 000 so'm.")).toBeInTheDocument()
    expect(within(card).getByText('7 km gacha yetkazamiz.')).toBeInTheDocument()
    expect(within(card).getByText('5 porsiyadan — yetkazish bepul.')).toBeInTheDocument()
    expect(within(card).getByText('Olib ketish mumkin — bepul.')).toBeInTheDocument()
  })
})

describe('cart (C2–C5)', () => {
  afterEach(() => setLanguage(null))

  it('distance: km and fee, what is left to free delivery; the choice sits above the comment', async () => {
    const user = userEvent.setup()
    const { api } = world(distance)
    renderCustomer(api)
    await toCart(user, 3)

    expect(screen.getByText("Yetkazish: 3,2 km · 16 400 so'm")).toBeInTheDocument()
    expect(screen.getByText('Yana 2 porsiya — yetkazish bepul')).toBeInTheDocument()
    expect(screen.getByRole('progressbar')).toBeInTheDocument()
    expect(screen.getByText("Jami: 106 400 so'm")).toBeInTheDocument()

    const choice = screen.getByRole('radiogroup', { name: 'Qanday olasiz?' })
    const comment = screen.getByLabelText(/^Izoh/)
    expect(choice.compareDocumentPosition(comment) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('in English every amount is in UZS, the delivery and what is left to a free one too', async () => {
    const user = userEvent.setup()
    const { api } = world(deliveryTerms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, freeFromSubtotal: 100000 }), near, 'en')
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Plov: add' }))
    await user.click(screen.getByRole('button', { name: /^Order —/ }))
    await screen.findByRole('heading', { name: 'Cart' })

    expect(screen.getByText('Delivery: 3.2 km · 16,400 UZS')).toBeInTheDocument()
    expect(screen.getByText('70,000 UZS more — free delivery')).toBeInTheDocument()
    expect(screen.getByText('Total: 46,400 UZS')).toBeInTheDocument()
    expect(document.body).not.toHaveTextContent("so'm")
  })

  it('a met condition makes it free', async () => {
    const user = userEvent.setup()
    const { api } = world(distance)
    renderCustomer(api)
    await toCart(user, 5)

    expect(screen.getByText('Yetkazish: bepul')).toBeInTheDocument()
    expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
    expect(screen.getByText("Jami: 150 000 so'm")).toBeInTheDocument()
  })

  it('taxi: the customer pays the driver, the total is the food only', async () => {
    const user = userEvent.setup()
    const { api } = world(deliveryTerms({ mode: 'taxi' }))
    renderCustomer(api)
    await toCart(user)

    expect(screen.getByText("Yetkazish taksi narxida — haydovchiga o'zingiz to'laysiz")).toBeInTheDocument()
    expect(screen.getByText('Taksi narxi jami summaga kirmaydi.')).toBeInTheDocument()
    expect(screen.getByText("Jami: 30 000 so'm")).toBeInTheDocument()
    expect(screen.queryByRole('radiogroup', { name: 'Qanday olasiz?' })).not.toBeInTheDocument() // no pickup offered
  })

  it('pickup: the place, no address, no fee; the order goes without an address', async () => {
    const user = userEvent.setup()
    const { api, calls } = world(distance)
    renderCustomer(api)
    await toCart(user)

    await user.click(screen.getByRole('radio', { name: 'Olib ketish' }))

    expect(screen.getByText('Amir Temur 12')).toBeInTheDocument()
    expect(screen.getByText('Yashil darvoza')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Xaritada ochish' })).toHaveAttribute('href', expect.stringContaining('41.31'))
    expect(screen.queryByRole('button', { name: 'Manzilni almashtirish' })).not.toBeInTheDocument()
    expect(screen.getByText('Olib ketish: bepul')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 30 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ fulfillment: 'pickup', addressId: null })
    // The order screen says where to pick it up.
    expect(screen.getByText('Olib ketish manzili')).toBeInTheDocument()
    expect(screen.getByText(/Amir Temur 12/)).toBeInTheDocument()
  })

  it('past the radius: no order button, pickup offered instead', async () => {
    const user = userEvent.setup()
    const { api } = world(distance, far)
    renderCustomer(api)
    await toCart(user)

    const alert = screen.getByRole('alert')
    expect(within(alert).getByText('Yetkazib bera olmaymiz')).toBeInTheDocument()
    expect(within(alert).getByText('Manzilingiz oshxonadan 9,0 km uzoqda, biz 7 km gacha yetkazamiz.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Yetkazish mumkin emas' })).toBeDisabled()

    await user.click(within(alert).getByRole('button', { name: 'Olib ketishni tanlash' }))
    expect(screen.getByRole('radio', { name: 'Olib ketish' })).toBeChecked()
    expect(screen.getByRole('button', { name: "Tasdiqlash — 30 000 so'm" })).toBeInTheDocument()
  })
})

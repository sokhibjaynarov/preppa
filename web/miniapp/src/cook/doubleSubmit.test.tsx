import { act, fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { menu, plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

/** Two taps in one event batch: the second lands before React re-renders the button as busy. */
function doubleTap(button: HTMLElement) {
  act(() => {
    fireEvent.click(button)
    fireEvent.click(button)
  })
}

/** A save that stays pending until the test releases it, like a slow network. */
function held<T>(value: T) {
  let release: () => void = () => {}
  const promise = new Promise<T>((resolve) => {
    release = () => resolve(value)
  })
  return { promise, release: () => act(async () => release()) }
}

const address = { id: 3, name: 'IT Park', address: null, lat: null, lng: null, floorNote: null, contactName: null, contactPhone: null, deliveryFee: 5000, active: true }

describe('A second tap while saving creates nothing twice', () => {
  it('dish', async () => {
    const user = userEvent.setup()
    const answer = held(plov)
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': () => answer.promise, 'GET /api/cook/dishes/1': plov })

    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '30000')
    doubleTap(screen.getByRole('button', { name: 'Saqlash' }))
    await answer.release()

    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
  })

  it('addressLabel', async () => {
    const user = userEvent.setup()
    const answer = held(address)
    const { api, calls } = fakeApi({ 'GET /api/cook/addresses': [], 'POST /api/cook/addresses': () => answer.promise })

    renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '5000')
    doubleTap(screen.getByRole('button', { name: 'Saqlash' }))
    await answer.release()

    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
  })

  it('bonus rule', async () => {
    const answer = held({ id: 1, addressId: null, type: 'free_delivery', threshold: 10, giftText: null, discountPercent: null, active: true })
    const { api, calls } = fakeApi({ 'GET /api/cook/bonus-rules': [], 'GET /api/cook/addresses': [], 'POST /api/cook/bonus-rules': () => answer.promise })

    renderCook(api, { name: 'bonus-rules' })
    doubleTap(await screen.findByRole('button', { name: "Qoida qo'shish" }))
    await answer.release()

    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
  })

  it('order', async () => {
    const user = userEvent.setup()
    const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const answer = held({ order: { id: 31 }, creditLimitExceeded: false })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: null, addressId: 3 }],
      'GET /api/cook/addresses': [address],
      'POST /api/cook/menus/5/orders': () => answer.promise,
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.clear(screen.getByLabelText('Plov soni'))
    await user.type(screen.getByLabelText('Plov soni'), '1')
    doubleTap(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))
    await answer.release()

    expect(calls.filter((call) => call.method === 'POST' && call.path.endsWith('/orders'))).toHaveLength(1)
  })
})

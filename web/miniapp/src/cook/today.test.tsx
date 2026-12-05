import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { doneChecklist, menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

describe('Today (Bugun)', () => {
  it('shows the start checklist while setup is unfinished', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': { ...doneChecklist, groups: 0, mainMiniApp: false, menuCreated: false },
    })

    renderCook(api)

    const checklist = await screen.findByRole('region', { name: 'Boshlash' })
    await userEvent.setup().click(within(checklist).getByRole('button', { name: /Sozlashni tugating/ }))
    expect(within(checklist).getByText('Bot tayyor').closest('li')).toHaveAttribute('data-done', 'true')
    expect(within(checklist).getByText('Guruh ulangan').closest('li')).toHaveAttribute('data-done', 'false')
    expect(within(checklist).getByText('Main Mini App yoqilgan').closest('li')).toHaveAttribute('data-done', 'false')
    expect(screen.getByText("Bugungi menyu yo'q")).toBeInTheDocument()
  })

  it('shows the menu, order totals and address bonus progress; hides a finished checklist', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today({
        menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }),
        orders: 3,
        total: 70000,
        personalOrders: 1,
        addresses: [
          {
            addressId: 3,
            name: 'IT Park',
            orders: 2,
            bonuses: [{ ruleId: 1, type: 'free_delivery', threshold: 3, reached: false, remaining: 1, giftText: null, discountPercent: null }],
          },
        ],
      }),
      'GET /api/cook/start': doneChecklist,
    })

    renderCook(api)

    expect((await screen.findByText('buyurtma')).closest('div')).toHaveTextContent('3')
    expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('70 000')
    // Personal addresses: only counted, no bonus (SPEC "Bonus faqat umumiy manzilda").
    expect(screen.getByText('Shaxsiy manzillarga: 1 ta')).toBeInTheDocument()
    const address = screen.getByText('IT Park').closest('li')!
    expect(within(address).getByText('2 ta')).toBeInTheDocument()
    const bar = within(address).getByRole('progressbar', { name: 'IT Park' })
    expect(bar).toHaveAttribute('aria-valuenow', '2')
    expect(bar).toHaveAttribute('aria-valuemax', '3')
    expect(within(address).getByText('Tekin yetkazishgacha yana 1 ta')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Boshlash' })).not.toBeInTheDocument()
  })

  it('closes orders now after a confirmation', async () => {
    const user = userEvent.setup()
    const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/start': doneChecklist,
      'POST /api/cook/menus/5/close-now': { ...open, deadlineAt: '2026-12-05T05:00:00Z' },
    })

    renderCook(api)
    await user.click(await screen.findByRole('button', { name: 'Qabulni hozir yopish' }))
    expect(calls.some((call) => call.path.endsWith('/close-now'))).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Ha, hozir yopish' }))

    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/5/close-now')).toBe(true)
  })

  it('moves between tabs', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/dishes': [],
    })

    renderCook(api)
    await user.click(screen.getByRole('button', { name: 'Taomlar' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Taomlar' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Taomlar' })).toHaveAttribute('aria-current', 'page')
  })
})

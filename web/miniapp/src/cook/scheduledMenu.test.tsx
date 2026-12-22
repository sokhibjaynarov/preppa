import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { menu, plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

/** 04.12.2026 18:00 in Tashkent. */
const scheduled = menu({ status: 'scheduled', publishAt: '2026-12-04T13:00:00Z' })
const responses = {
  'GET /api/cook/menus/5': scheduled,
  'GET /api/cook/groups': [],
  'GET /api/cook/dishes': [plov],
  'GET /api/cook/sets': [],
  'GET /api/cook/bonuses': [],
  'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:00:00' },
}

describe('a scheduled menu', () => {
  it('can be edited: the form says when it opens and the opening time is not sent', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ ...responses, 'PUT /api/cook/menus/5': scheduled })

    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: 'Tahrirlash' }))
    const save = await screen.findByRole('button', { name: 'Saqlash' })
    expect(screen.getByText("E'lon: 18:00")).toBeInTheDocument()
    await user.click(save)

    const body = calls.find((call) => call.method === 'PUT')?.body
    expect(body).toMatchObject({ date: '2026-12-05', deadline: '11:00' })
    expect(body).not.toHaveProperty('publishAt')
  })

  it('says why a deadline before the opening time is refused', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      ...responses,
      'PUT /api/cook/menus/5': () => {
        throw new ApiError(400, { code: 'publish_after_deadline' })
      },
    })

    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: 'Tahrirlash' }))
    await user.click(await screen.findByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("E'lon vaqti qabul tugashidan oldin bo'lishi kerak")
  })
})

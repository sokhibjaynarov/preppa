import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

describe('Dishes (Taomlar)', () => {
  it('lists active dishes with their prices', async () => {
    const { api } = fakeApi({ 'GET /api/cook/dishes': [plov] })

    renderCook(api, { name: 'dishes' })

    expect(await screen.findByText('Plov')).toBeInTheDocument()
    expect(screen.getByText("30 000 so'm")).toBeInTheDocument()
  })

  it('creates a dish from the form', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [],
      'POST /api/cook/dishes': { ...plov, id: 9, name: "To'y oshi" },
    })

    renderCook(api, { name: 'dishes' })
    await user.click(await screen.findByRole('button', { name: "Taom qo'shish" }))
    await user.type(await screen.findByLabelText('Nomi'), "To'y oshi")
    await user.selectOptions(screen.getByLabelText('Kategoriya'), 'second_course')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '35000')
    await user.type(screen.getByLabelText('Standart limit'), '20')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    const post = calls.find((call) => call.method === 'POST')
    expect(post?.body).toEqual({ name: "To'y oshi", description: null, category: 'second_course', price: 35000, defaultLimit: 20 })
  })

  it('shows the server\'s field errors', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/dishes': [],
      'POST /api/cook/dishes': () => {
        throw new ApiError(400, { errors: { name: ['1–100 characters.'] } })
      },
    })

    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'x')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '1')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Ma'lumotlarni tekshiring")
  })

  it('uploads a photo; the picker asks for JPEG, PNG or WebP (iPhone converts HEIC)', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/dishes/1': plov,
      'UPLOAD /api/cook/dishes/1/photo': { ...plov, photoUrl: 'https://img.test/cooks/1/dishes/a.webp' },
    })

    renderCook(api, { name: 'dish', id: 1 })
    const input = await screen.findByLabelText('Rasm')
    expect(input).toHaveAttribute('accept', 'image/jpeg,image/png,image/webp')
    await user.upload(input, new File([new Uint8Array([1])], 'plov.jpg', { type: 'image/jpeg' }))

    expect(calls.some((call) => call.method === 'UPLOAD' && call.path === '/api/cook/dishes/1/photo')).toBe(true)
    expect(await screen.findByRole('img', { name: 'Plov' })).toHaveAttribute('src', 'https://img.test/cooks/1/dishes/a.webp')
  })

  it('archives a dish', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/dishes/1': plov,
      'POST /api/cook/dishes/1/archive': { ...plov, archived: true },
    })

    renderCook(api, { name: 'dish', id: 1 })
    await user.click(await screen.findByRole('button', { name: 'Arxivga olish' }))

    expect(calls.some((call) => call.path === '/api/cook/dishes/1/archive')).toBe(true)
  })
})

import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { doneChecklist, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const opened = vi.hoisted(() => [] as string[])
vi.mock('../telegram/sdk.ts', async (original) => ({
  ...(await original<typeof import('../telegram/sdk.ts')>()),
  openBotChat: (username: string) => {
    opened.push(username)
    return true
  },
}))

const responses = (mainMiniApp: boolean) => ({
  'GET /api/cook/start': { ...doneChecklist, mainMiniApp },
  'GET /api/cook/today': today(),
  'GET /api/cook/dishes': [],
})

describe('the one-tap button step of the start card', () => {
  afterEach(() => window.history.replaceState(null, '', '/'))

  it('tells the cook how to enable it, with the link to send and the way to BotFather', async () => {
    const user = userEvent.setup()
    window.history.replaceState(null, '', '/?b=42')
    const { api } = fakeApi(responses(false))
    renderCook(api, { name: 'today' })
    await user.click(await screen.findByRole('button', { name: /Sozlashni tugating/ }))

    expect(screen.getByText(/\/mybots → @malika_bot → Bot Settings → Configure Mini App → Enable Mini App/)).toBeInTheDocument()
    const link = `${window.location.origin}/?b=42`
    expect(screen.getByText(link)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Havolani nusxalash' }))
    expect(await navigator.clipboard.readText()).toBe(link)
    expect(await screen.findByText('Havola nusxalandi')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "BotFather'ni ochish" }))
    expect(opened).toEqual(['BotFather'])
  })

  it('shows no instruction once it is enabled', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ ...responses(true), 'GET /api/cook/start': { ...doneChecklist, mainMiniApp: true, groups: 0 } })
    renderCook(api, { name: 'today' })
    await user.click(await screen.findByRole('button', { name: /Sozlashni tugating/ }))

    expect(screen.queryByText(/mybots/)).not.toBeInTheDocument()
  })
})

import { QueryClientProvider, useQuery } from '@tanstack/react-query'
import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { StaleNote } from '../ui/StaleNote.tsx'
import { ApiError, NetworkError } from './client.ts'
import { createQueryClient } from './queryClient.ts'
import { useSave } from './useSave.ts'

/** The phone's own word, as a lift, a basement or the flight mode gives it. */
const phoneSays = (event: 'offline' | 'online') => act(() => void window.dispatchEvent(new Event(event)))

describe('the query cache of the app', () => {
  afterEach(() => phoneSays('online'))

  it('without a connection a refresh fails, so the screen says it is old; back online it is read again by itself', async () => {
    let connected = true
    const read = () => (connected ? Promise.resolve('Plov') : Promise.reject(new NetworkError()))
    function Menu() {
      return <p>{useQuery({ queryKey: ['menu'], queryFn: read, retry: false, staleTime: 0 }).data}</p>
    }
    const client = createQueryClient()
    render(
      <QueryClientProvider client={client}>
        <Menu />
        <StaleNote />
      </QueryClientProvider>,
    )
    await screen.findByText('Plov')

    connected = false
    phoneSays('offline')
    await act(() => client.refetchQueries({ type: 'active' }))
    expect(await screen.findByText("Ma'lumot yangilanmadi")).toBeInTheDocument()
    expect(screen.getByText('Plov')).toBeInTheDocument()

    connected = true
    phoneSays('online')
    await waitFor(() => expect(screen.queryByText("Ma'lumot yangilanmadi")).not.toBeInTheDocument())
  })

  it('without a connection a tap fails at once, and is not sent by itself later', async () => {
    const send = vi.fn(() => Promise.reject(new NetworkError()))
    function Order() {
      const save = useSave(send, [])
      return (
        <>
          <button type="button" onClick={() => save.mutate(undefined)}>
            Tasdiqlash
          </button>
          {save.error && <p role="alert">{save.error.name}</p>}
        </>
      )
    }
    const view = render(
      <QueryClientProvider client={createQueryClient()}>
        <Order />
      </QueryClientProvider>,
    )

    phoneSays('offline')
    await userEvent.click(screen.getByRole('button', { name: 'Tasdiqlash' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('NetworkError')
    expect(send).toHaveBeenCalledTimes(1)

    view.unmount()
    phoneSays('online')
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)))
    expect(send).toHaveBeenCalledTimes(1)
  })

  it('asks again after a lost connection or a failing server, never after an answer that would stay the same', () => {
    const retry = createQueryClient().getDefaultOptions().queries?.retry as (count: number, error: Error) => boolean

    expect(retry(0, new NetworkError())).toBe(true)
    expect(retry(0, new ApiError(503, {}))).toBe(true)
    expect(retry(3, new NetworkError())).toBe(false)
    expect(retry(0, new ApiError(404, { code: 'no_menu_today' }))).toBe(false)
  })

  it('is made here only: a client of its own would hold requests back again', () => {
    const sources = import.meta.glob<string>(['/src/**/*.{ts,tsx}', '!/src/**/*.test.{ts,tsx}', '!/src/test/**'], { query: '?raw', import: 'default', eager: true })

    expect(Object.entries(sources).filter(([, source]) => /new QueryClient\(/.test(source)).map(([path]) => path)).toEqual(['/src/api/queryClient.ts'])
  })
})

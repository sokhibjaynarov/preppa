import { QueryClientProvider, useQuery } from '@tanstack/react-query'
import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from './client.ts'
import { createQueryClient } from './queryClient.ts'
import { lastError, useSave } from './useSave.ts'

/** A screen that shows a deadline and moves it. */
function Deadline({ read, send }: { read: () => Promise<string>; send: () => Promise<unknown> }) {
  const deadline = useQuery({ queryKey: ['menu'], queryFn: read })
  const save = useSave<string, unknown>(send, [['menu']], undefined, { staleOn: ['not_open'], isDone: (pressedAt) => deadline.data !== pressedAt })
  return (
    <>
      <p>{deadline.data}</p>
      <button type="button" disabled={save.isPending} onClick={() => save.mutate(deadline.data!)}>
        +15
      </button>
      {save.error && <p role="alert">{save.error.message}</p>}
    </>
  )
}

const show = async (read: () => Promise<string>, send: () => Promise<unknown>) => {
  const client = createQueryClient()
  render(
    <QueryClientProvider client={client}>
      <Deadline read={read} send={send} />
    </QueryClientProvider>,
  )
  await screen.findByText('11:00')
  await userEvent.click(screen.getByRole('button'))
  await screen.findByRole('alert')
  return client
}

describe('a save that failed', () => {
  it('without an answer: what it may have changed is read again, and the next try does not wait for that', async () => {
    let answer: (deadline: string) => void = () => {}
    const read = vi.fn<() => Promise<string>>().mockResolvedValueOnce('11:00').mockReturnValueOnce(new Promise((resolve) => { answer = resolve }))
    await show(read, () => Promise.reject(new NetworkError()))

    expect(read).toHaveBeenCalledTimes(2)
    expect(screen.getByRole('button')).toBeEnabled()

    await act(async () => answer('11:15'))
    expect(await screen.findByText('11:15')).toBeInTheDocument()
  })

  it('without an answer: its words go once the screen shows that it was done, and do not come back', async () => {
    let answer: (deadline: string) => void = () => {}
    const read = vi.fn<() => Promise<string>>().mockResolvedValueOnce('11:00').mockReturnValueOnce(new Promise((resolve) => { answer = resolve })).mockResolvedValue('11:00')
    const client = await show(read, () => Promise.reject(new NetworkError()))
    await act(async () => answer('11:15'))
    expect(await screen.findByText('11:15')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    await act(() => client.invalidateQueries())
    expect(await screen.findByText('11:00')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    // The next try has words of its own.
    await userEvent.click(screen.getByRole('button'))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
  })

  it('with a refusal: the words stay, whatever the screen shows by then', async () => {
    const read = vi.fn<() => Promise<string>>().mockResolvedValueOnce('11:00').mockResolvedValue('11:15')
    await show(read, () => Promise.reject(new ApiError(409, { code: 'not_open' })))

    expect(await screen.findByText('11:15')).toBeInTheDocument()
    expect(screen.getByRole('alert')).toBeInTheDocument()
  })

  it.each([
    ['of an old screen: read again', 'not_open', 2],
    ['that says nothing about the screen: not read again', 'cook_suspended', 1],
  ])('with a refusal %s', async (_, code, reads) => {
    const read = vi.fn<() => Promise<string>>().mockResolvedValue('11:00')
    await show(read, () => Promise.reject(new ApiError(409, { code })))

    expect(read).toHaveBeenCalledTimes(reads)
  })
})

describe('two actions with one place for the error', () => {
  const [older, newer] = [new Error('older'), new Error('newer')]

  it.each([
    ['none was pressed', [null, 0], [null, 0], null],
    ['both failed', [older, 1], [newer, 2], newer],
    ['both failed, the first one last', [newer, 2], [older, 1], newer],
    ['the last one is on its way, or worked', [older, 1], [null, 2], null],
    ['only one was pressed', [null, 0], [newer, 1], newer],
  ] as const)('%s', (_, first, second, shown) => {
    expect(lastError({ error: first[0], submittedAt: first[1] }, { error: second[0], submittedAt: second[1] })).toBe(shown)
  })
})

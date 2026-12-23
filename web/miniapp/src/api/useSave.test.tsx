import { QueryClientProvider, useQuery } from '@tanstack/react-query'
import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from './client.ts'
import { createQueryClient } from './queryClient.ts'
import { useSave } from './useSave.ts'

/** A screen that shows a deadline and moves it. */
function Deadline({ read, send }: { read: () => Promise<string>; send: () => Promise<unknown> }) {
  const deadline = useQuery({ queryKey: ['menu'], queryFn: read })
  const save = useSave(send, [['menu']], undefined, { staleOn: ['not_open'] })
  return (
    <>
      <p>{deadline.data}</p>
      <button type="button" disabled={save.isPending} onClick={() => save.mutate(undefined)}>
        +15
      </button>
      {save.error && <p role="alert">{save.error.message}</p>}
    </>
  )
}

const show = async (read: () => Promise<string>, send: () => Promise<unknown>) => {
  render(
    <QueryClientProvider client={createQueryClient()}>
      <Deadline read={read} send={send} />
    </QueryClientProvider>,
  )
  await screen.findByText('11:00')
  await userEvent.click(screen.getByRole('button'))
  await screen.findByRole('alert')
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

  it.each([
    ['of an old screen: read again', 'not_open', 2],
    ['that says nothing about the screen: not read again', 'cook_suspended', 1],
  ])('with a refusal %s', async (_, code, reads) => {
    const read = vi.fn<() => Promise<string>>().mockResolvedValue('11:00')
    await show(read, () => Promise.reject(new ApiError(409, { code })))

    expect(read).toHaveBeenCalledTimes(reads)
  })
})

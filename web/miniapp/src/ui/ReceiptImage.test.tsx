import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { ReceiptImage } from './ReceiptImage.tsx'

const path = '/api/customer/orders/7/receipts/3/image'

describe('ReceiptImage', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:receipt-3')
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => vi.restoreAllMocks())

  it('fetches the image with the session and drops the blob URL when it leaves', async () => {
    const { api } = fakeApi({ [`BLOB ${path}`]: new Blob(['x'], { type: 'image/webp' }) })
    const { unmount } = render(<ReceiptImage api={api} path={path} alt="Chek rasmi" />)
    expect(await screen.findByRole('img', { name: 'Chek rasmi' })).toHaveAttribute('src', 'blob:receipt-3')
    expect(api.blob).toHaveBeenCalledWith(path, expect.any(AbortSignal))
    unmount()
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:receipt-3')
  })

  it('says the image was deleted when the server no longer has it', async () => {
    const { api } = fakeApi({
      [`BLOB ${path}`]: () => {
        throw new ApiError(404, {})
      },
    })
    render(<ReceiptImage api={api} path={path} alt="Chek rasmi" />)
    expect(await screen.findByText("Rasm o'chirilgan")).toBeInTheDocument()
  })

  it('explains an outage of receipt storage and retries', async () => {
    let fail = true
    const { api } = fakeApi({
      [`BLOB ${path}`]: () => {
        if (fail) throw new ApiError(503, { code: 'receipts_unavailable' })
        return new Blob(['x'])
      },
    })
    render(<ReceiptImage api={api} path={path} alt="Chek rasmi" />)
    expect(await screen.findByRole('alert')).toHaveTextContent('Cheklar hozir ishlamayapti')
    fail = false
    await userEvent.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByRole('img', { name: 'Chek rasmi' })).toBeInTheDocument()
  })
})

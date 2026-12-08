import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { errorText } from '../ui/helpers.ts'
import { tabOf } from './routes.ts'

describe('step 10 routes and texts', () => {
  it("puts the customers list and card under Ko'proq", () => {
    expect(tabOf({ name: 'customers' })).toBe('more')
    expect(tabOf({ name: 'customer', id: 5 })).toBe('more')
  })

  it('has texts for the new error codes', () => {
    expect(errorText(new ApiError(409, { code: 'payment_exceeds_debt' }))).toBe("To'lov to'lanmagan summadan ko'p bo'lib qoldi")
    expect(errorText(new ApiError(409, { code: 'customer_cannot_be_messaged' }))).toBe("Bu mijozga bot orqali yozib bo'lmaydi")
  })
})

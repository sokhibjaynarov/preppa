import { describe, expect, it } from 'vitest'
import { invoiceListSearch } from './billing.ts'

describe('invoiceListSearch', () => {
  it('sends only the filters that are set, page from 2', () => {
    expect(invoiceListSearch({})).toBe('')
    expect(invoiceListSearch({ page: 1 })).toBe('')
    expect(invoiceListSearch({ status: 'overdue', period: '2026-11', cookId: 5, page: 2 })).toBe(
      'status=overdue&period=2026-11&cookId=5&page=2',
    )
  })
})

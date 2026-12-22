import { readdirSync } from 'node:fs'
import { describe, expect, it } from 'vitest'
import { bodiesWithoutRecord, generate, notCompared, readGenerated } from '../../scripts/contract.mjs'

/** Where the panel says what the API takes and answers. How the types are written is tested in web/miniapp. */
const files = [
  ...readdirSync('src/api')
    .filter((file) => !file.startsWith('contract.') && !file.includes('.test.'))
    .map((file) => `src/api/${file}`),
  'src/auth/session.ts',
]

/** Types of these files that the API has no counterpart for. */
const own = {
  'src/api/client.ts: FieldErrors': 'the errors of a refusal: the contract holds answers only',
  'src/api/client.ts: RequestOptions': 'the client',
  'src/api/client.ts: ApiClient': 'the client',
  'src/api/queryClient.ts: Options': 'the client',
  'src/api/types.ts: Activity': 'words of a query, which the API reads as text',
  'src/api/types.ts: CookSort': 'words of a query, which the API reads as text',
  'src/api/types.ts: SortDir': 'words of a query, which the API reads as text',
  'src/api/types.ts: CreateCookRequest': 'fields of a form with a photo, not JSON',
  'src/api/types.ts: InvoiceFilter': 'words of a query, which the API reads as text',
}

describe('the contract with the API', () => {
  it('is in contract.generated.ts as web/contract/openapi.json has it', () => {
    expect(readGenerated('admin'), 'contract.generated.ts is out of date: run npm run contract, then npm run build').toBe(generate('admin'))
  })

  it('is compared with every hand-written type of the API', () => {
    expect(notCompared('admin', files), 'compare the type in src/api/contract.ts, or say here why the API has no counterpart').toEqual(Object.keys(own))
  })

  it('is compared with every body written out at its request', () => {
    expect(bodiesWithoutRecord('admin'), 'say which record the body is: { … } satisfies Api.<Record>').toEqual([])
  })
})

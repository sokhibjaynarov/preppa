import { describe, expect, it } from 'vitest'
import { bodiesWithoutRecord, contractTypes, generate, linesWithoutRecord, notCompared, readGenerated } from '../../scripts/contract.mjs'

/** Where the Mini App says what the API takes and answers. */
const files = ['src/api/types.ts', 'src/api/customerTypes.ts', 'src/auth/authApi.ts', 'src/cook/courierTypes.ts', 'src/courier/types.ts']

/** Types of these files that the API has no counterpart for. */
const own = {
  'src/api/types.ts: Hideable': 'a part of address types that are compared whole',
  'src/auth/authApi.ts: Role': 'a text in the API; isMiniAppSession checks the words when the app signs in',
}

describe('the contract with the API', () => {
  it('is in contract.generated.ts as web/contract/openapi.json has it', () => {
    expect(readGenerated('miniapp'), 'contract.generated.ts is out of date: run npm run contract, then npm run build').toBe(generate('miniapp'))
  })

  it('is compared with every hand-written type of the API', () => {
    expect(notCompared('miniapp', files), 'compare the type in src/api/contract.ts, or say here why the API has no counterpart').toEqual(Object.keys(own))
  })

  it('is compared with every body written out at its request', () => {
    expect(bodiesWithoutRecord('miniapp'), 'say which record the body is: { … } satisfies Api.<Record>').toEqual([])
  })
})

describe('the types written from a contract', () => {
  const contract = {
    paths: {
      '/api/admin/cooks': { get: { responses: { 200: { content: { 'application/json': { schema: { $ref: '#/components/schemas/CookList' } } } } } } },
      '/api/client-errors': {
        post: {
          requestBody: { content: { 'application/json': { schema: { $ref: '#/components/schemas/ClientError' } } } },
          responses: { 204: {} },
        },
      },
      '/api/cook/menus/{id}': {
        get: {
          parameters: [
            { name: 'id', in: 'path', required: true, schema: { type: 'integer', format: 'int64' } },
            { name: 'from', in: 'query', required: true, schema: { type: 'string', format: 'date' } },
            { name: 'page', in: 'query', schema: { type: 'integer', format: 'int32' } },
          ],
          responses: { 200: { content: { 'application/json': { schema: { $ref: '#/components/schemas/Menu' } } } } },
        },
        put: {
          requestBody: { content: { 'application/json': { schema: { $ref: '#/components/schemas/MenuInput' } } } },
          responses: { 204: {} },
        },
      },
    },
    components: {
      schemas: {
        ClientError: { type: 'object', properties: { message: { type: 'string' } } },
        CookList: { type: 'object', required: ['total'], properties: { total: { type: 'integer', format: 'int32' } } },
        Dish: { type: 'object', required: ['name'], properties: { name: { type: 'string' } } },
        Menu: {
          type: 'object',
          required: ['before', 'closedAt', 'counts', 'days', 'dish', 'dishes', 'names', 'status'],
          properties: {
            before: {},
            closedAt: { type: ['null', 'string'], format: 'date-time' },
            counts: { type: 'object', additionalProperties: { type: 'integer', format: 'int64' } },
            days: { type: ['array', 'null'], items: { type: 'integer', format: 'int32' } },
            dish: { oneOf: [{ type: 'null' }, { $ref: '#/components/schemas/Dish' }] },
            dishes: { type: 'array', items: { $ref: '#/components/schemas/Dish' } },
            names: { type: 'array', items: { type: ['null', 'string'] } },
            status: { $ref: '#/components/schemas/MenuStatus' },
          },
        },
        MenuInput: { type: 'object', properties: { note: { type: ['null', 'string'] } } },
        MenuStatus: { type: 'string', enum: ['closed', 'open'] },
      },
    },
  }

  it('say what comes, what may be null or left out, and what a query takes', () => {
    expect(contractTypes(contract, 'miniapp')).toBe(`// Written by \`npm run contract\` from web/contract/openapi.json: do not edit. If a type is wrong here, its C# record is.

export type ClientError = {
  message?: string
}

export type Dish = {
  name: string
}

export type Menu = {
  before: unknown
  closedAt: string | null // date-time
  counts: Record<string, number>
  days: number[] | null
  dish: Dish | null
  dishes: Dish[]
  names: (string | null)[]
  status: MenuStatus
}

export type MenuInput = {
  note?: string | null
}

export type MenuStatus = 'closed' | 'open'

/** The query of GET /api/cook/menus/{id}. */
export type GetCookMenusIdQuery = {
  from: string // date
  page?: number
}
`)
  })

  it('hold only what the app itself calls', () => {
    const panel = contractTypes(contract, 'admin')
    expect(panel).toContain('export type CookList = {\n  total: number\n}')
    expect(panel).toContain('export type ClientError =') // both apps report their errors
    expect(panel).not.toContain('Menu')
  })

  it('stop at a keyword or a type nobody taught them', () => {
    const answering = (schema: object) => ({
      paths: { '/api/cook/menus': { get: { responses: { 200: { content: { 'application/json': { schema: { $ref: '#/components/schemas/Menu' } } } } } } } },
      components: { schemas: { Menu: schema } },
    })
    expect(() => contractTypes(answering({ type: 'string', pattern: '^a' }), 'miniapp')).toThrow('does not know pattern')
    expect(() => contractTypes(answering({ type: 'text' }), 'miniapp')).toThrow('does not know the type "text"')
  })
})

describe('a body written out at its request', () => {
  it('is found when it does not say which record it is', () => {
    expect(
      linesWithoutRecord(`
        api.post<Menu>(\`/api/cook/menus/\${menu.id}/publish\`, { groupIds })
        api.put(
          '/api/cook/settings',
          { days: [1, 2], pickup: { enabled: true } },
        )
        api.request('/api/admin/plans', { method: 'POST', body: { name } })
        run({ path: '/api/courier/deliver', body: { orderIds: [order.id] }, addressId })
        fetch('/api/client-errors', { body: JSON.stringify({ message }) })
      `),
    ).toEqual([2, 5, 7, 8, 9])
  })

  it('is let be when it does, and so is what is no body', () => {
    expect(
      linesWithoutRecord(`
        api.post<Menu>(\`/api/cook/menus/\${menu.id}/publish\`, { groupIds: [...ids], note: { text } } satisfies Api.PublishMenuRequest)
        api.request('/api/admin/plans', { method: 'POST', body: { name } satisfies Api.CreatePlanRequest })
        api.put('/api/cook/settings', input())
        api.post('/api/cook/orders/1/ready')
        run({ path: '/api/courier/depart', body: {} })
        save.mutate({ id: plan.id, body: { ...body, active } })
        showToast({ body: t('saved'), uniqueID: 'saved' })
      `),
    ).toEqual([])
  })
})

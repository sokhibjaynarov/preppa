import { describe, expect, it } from 'vitest'
import { limits, scrub } from './scrub.ts'

const courierToken = 'AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'
const jwt = 'eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiI3MDAwMDAwMDAxIiwicm9sZSI6ImN1c3RvbWVyIn0.dGhpcyBpcyBhIHNpZ25hdHVyZQ'
const initData = `query_id=AAF&user=${encodeURIComponent('{"id":7000000001,"first_name":"Malika"}')}&auth_date=1766400000&hash=${'a'.repeat(64)}`

// Contract of `POST /api/client-errors`: no initData, token, name, phone, address, query, hash or link token leaves the
// phone in an error report.
describe('scrub', () => {
  it('cuts page URLs to the asset file name, with the position kept', () => {
    expect(scrub('Failed to fetch dynamically imported module: https://app.preppa.uz/assets/CartScreen-mHptW1nG.js')).toBe(
      'Failed to fetch dynamically imported module: CartScreen-mHptW1nG.js',
    )
    // Chrome, then Safari.
    expect(scrub('TypeError: x\n    at Qn (https://app.preppa.uz/assets/CustomerDebtScreen-DerxCWCX.js:12:3456)')).toBe(
      'TypeError: x\n    at Qn (CustomerDebtScreen-DerxCWCX.js:12:3456)',
    )
    expect(scrub('Qn@https://app.preppa.uz/assets/index-DvtukE44.js:12:3456\nglobal code@https://app.preppa.uz/assets/index-DvtukE44.js:1:9')).toBe(
      'Qn@index-DvtukE44.js:12:3456\nglobal code@index-DvtukE44.js:1:9',
    )
  })

  it("never keeps the courier link's token", () => {
    for (const text of [
      `at https://app.preppa.uz/c/${courierToken}:1:22`,
      `at https://app.preppa.uz/c/${courierToken}/?x=1#y`,
      `at https://app.preppa.uz/?c=${courierToken}`,
      `Cannot open /c/${courierToken}`,
      `Cannot open /app/c/${courierToken}?a=b`,
      `token ${courierToken}`,
    ]) {
      expect(scrub(text), text).not.toContain(courierToken)
    }
    expect(scrub(`Cannot open /c/${courierToken}`)).toBe('Cannot open /c/:token')
    expect(scrub(`at https://app.preppa.uz/c/${courierToken}:1:22`)).toBe('at /c/:token:1:22')
  })

  it('drops queries, hashes, initData and bearer tokens', () => {
    expect(scrub('GET /api/customer/addresses?group=12_0123456789abcdef failed')).toBe('GET /api/customer/addresses failed')
    expect(scrub('at https://app.preppa.uz/?b=8100000001&m=5#tgWebAppData=query_id%3DAAF&tgWebAppVersion=8.0')).toBe('at page')
    for (const text of [`Invalid value for launch params: tgWebAppData=${encodeURIComponent(initData)}&tgWebAppVersion=8.0`, `bad ${initData}`]) {
      const clean = scrub(text)
      expect(clean).not.toMatch(/Malika|7000000001|aaaa|query_id|AAF/)
      expect(clean).toMatch(/^(Invalid value for launch params:|bad) \S+$/)
    }
    expect(scrub(`Authorization: Bearer ${jwt} refused`)).toBe('Authorization: Bearer :token refused')
  })

  it('turns phones, card numbers and ids into #', () => {
    expect(scrub('phone +998901234567 is taken')).toBe('phone # is taken')
    expect(scrub('phone +998 90 123-45-67 is taken')).toBe('phone # is taken')
    expect(scrub('card 8600 1234 5678 9012')).toBe('card #')
    expect(scrub('user 7000000001')).toBe('user #')
    // Short numbers say something about the bug and nothing about a person.
    expect(scrub('index 12 of 345678')).toBe('index 12 of 345678')
  })

  it('keeps nothing of the data a JSON parser quotes', () => {
    for (const text of [
      `Unexpected token 'A', "Aziz Karimov" is not valid JSON`,
      `Unexpected token 'x', ...""Aziz","addressText":"Amir Temur 12",x"... is not valid JSON`,
      'JSON Parse error: Unexpected identifier "Aziz"',
    ]) {
      expect(scrub(text), text).not.toMatch(/Aziz|Karimov|Temur|address/)
      expect(scrub(text), text).toContain('JSON')
    }
  })

  it('keeps what a developer needs', () => {
    for (const text of ["TypeError: Cannot read properties of undefined (reading 'name')", 'Minified React error #418', 'API 500 images_unavailable', "undefined is not an object (evaluating 'e.data.cook')"]) {
      expect(scrub(text)).toBe(text)
    }
  })

  it('knows the limits of the contract', () => {
    expect(limits).toEqual({ message: 300, stack: 4000, route: 100 })
    expect(scrub('ab '.repeat(5_000))).toHaveLength(limits.stack)
    expect(scrub('ab '.repeat(5_000), limits.message)).toHaveLength(limits.message)
  })

  it('leaves no piece of a token at the place where a long text is cut, and is quick with one endless word', () => {
    expect(scrub(`${'ab '.repeat(193)}xx ${courierToken} end`, limits.message)).not.toContain('AbCdEf')
    expect(scrub(`${'"x" '.repeat(148)}${courierToken}`, limits.message)).not.toContain('AbCdEf')
    const started = performance.now()
    expect(scrub(`data ${'x='.repeat(500_000)}`)).toBe('data ')
    expect(performance.now() - started).toBeLessThan(1_000)
  })
})

import { readFileSync, readdirSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { fieldRefusal, fieldTexts } from './fieldRefusal.ts'

const root = join(import.meta.dirname, '../../../..')
const read = (path: string) => readFileSync(join(root, path), 'utf8')

/** Every field name a `ValidationProblem` of the cook's and the customer's endpoints can carry, read from the server's code. */
function serverFields(): string[] {
  const files = ['src/Api/Cooks', 'src/Api/Customers', 'src/Api/Addresses'].flatMap((folder) =>
    readdirSync(join(root, folder)).filter((name) => name.endsWith('.cs')).map((name) => `${folder}/${name}`),
  )
  const found = new Set<string>()
  for (const file of files) {
    const code = read(file)
    for (const match of code.matchAll(/errors\["([\w.]+)"\]|\["([\w.]+)"\] = \[/g)) found.add((match[1] ?? match[2])!)
    for (const match of code.matchAll(/\("(\w+)", fields\.\w+\)/g)) found.add(match[1]!)
  }
  for (const match of read('src/Domain/Delivery/DeliveryRules.cs').matchAll(/(?:errors\[|Fee\(|Km\()"(\w+)"/g)) found.add(match[1]!)
  return [...found].sort()
}

describe('a refused field, in words', () => {
  it('knows every field the endpoints can name', () => {
    // The app makes the request id itself: nothing a person could correct.
    const fields = serverFields().filter((field) => field !== 'clientRequestId')
    expect(fields).toEqual(expect.arrayContaining(['name', 'firstName', 'price', 'items.qty', 'contactPhone', 'maxRadiusKm', 'landmark']))
    expect(fields.filter((field) => !(field in fieldTexts))).toEqual([])
  })

  it("never shows the server's own words", () => {
    const refused = fieldRefusal(new ApiError(400, { errors: { price: ['0–10000000 so\'m.'], brandNew: ['Something in English.'] } }))
    expect(refused('price')).toBe("0 dan 10 000 000 gacha bo'lsin")
    expect(refused('brandNew')).toBe('Bu maydonni tekshiring')
    expect(refused('name')).toBeUndefined()
  })

  it("takes the form's own words where it knows the limit", () => {
    const refused = fieldRefusal(new ApiError(400, { errors: { name: ['1–80 characters.'] } }), { name: 'matn' })
    expect(refused('name')).toBe('matn')
  })

  it('is read only here: no component renders the server\'s field errors', () => {
    const src = join(import.meta.dirname, '..')
    const offenders = (readdirSync(src, { recursive: true }) as string[])
      .filter((name) => /\.tsx?$/.test(name) && !/\.test\./.test(name))
      .filter((name) => !/(api[\\/]client\.ts|ui[\\/]fieldRefusal\.ts|ui[\\/]formCheck\.ts)$/.test(name))
      .filter((name) => readFileSync(join(src, name), 'utf8').includes('fieldErrors'))
    expect(offenders).toEqual([])
  })
})

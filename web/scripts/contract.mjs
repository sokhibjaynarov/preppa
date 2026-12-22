// The TypeScript types of the API for one app, from web/contract/openapi.json: what the API says about itself, kept true by
// the test ApiContractTests (tests/Api.Tests). `npm run contract` in web/miniapp or web/admin writes the app's
// src/api/contract.generated.ts, and src/api/contract.ts there compares the hand-written types with it.
//
// Not openapi-typescript: it needs the compiler API of TypeScript 5, which TypeScript 7 does not have, and it is no longer
// maintained. The contract uses few keywords (ApiContract.cs copies only those); one that is new here is an error.
import { readdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join, posix } from 'node:path'
import { fileURLToPath } from 'node:url'

/** @typedef {'miniapp' | 'admin'} App */

const web = join(import.meta.dirname, '..')

const generatedFile = 'src/api/contract.generated.ts'

/** The panel calls its own part of the API and its own sign-in, the Mini App all the rest. Both report their errors. */
const isAdminPath = (/** @type {string} */ path) => path.startsWith('/api/admin/') || path === '/api/auth/admin'

/** @type {Record<App, (path: string) => boolean>} */
const calls = {
  admin: (path) => isAdminPath(path) || path === '/api/client-errors',
  miniapp: (path) => !isAdminPath(path),
}

/** @param {App} app */
export const readGenerated = (app) => readFileSync(join(web, app, generatedFile), 'utf8')

/** @param {App} app */
export const generate = (app) => contractTypes(JSON.parse(readFileSync(join(web, 'contract/openapi.json'), 'utf8')), app)

/**
 * @param {any} contract
 * @param {App} app
 */
export function contractTypes(contract, app) {
  const schemas = contract.components.schemas
  const operations = Object.entries(contract.paths)
    .filter(([path]) => calls[app](path))
    .flatMap(([path, methods]) => Object.entries(methods).map(([method, operation]) => ({ path, method, operation })))

  // The records these operations take and answer, and those inside them.
  const used = new Set()
  const collect = (node) => {
    if (typeof node !== 'object' || node === null) return
    if (typeof node.$ref === 'string') {
      const name = nameOf(node.$ref)
      if (used.has(name)) return
      used.add(name)
      collect(schemas[name])
    } else Object.values(node).forEach(collect)
  }
  operations.forEach(({ operation }) => collect([operation.requestBody, operation.responses]))

  const queries = operations.flatMap(({ path, method, operation }) => {
    const query = (operation.parameters ?? []).filter((parameter) => parameter.in === 'query')
    if (query.length === 0) return []
    const schema = {
      type: 'object',
      properties: Object.fromEntries(query.map((parameter) => [parameter.name, parameter.schema])),
      required: query.filter((parameter) => parameter.required).map((parameter) => parameter.name),
    }
    return [`/** The query of ${method.toUpperCase()} ${path}. */\nexport type ${queryName(method, path)} = ${typeText(schema)}`]
  })

  return [
    '// Written by `npm run contract` from web/contract/openapi.json: do not edit. If a type is wrong here, its C# record is.',
    ...[...used].sort().map((name) => `export type ${name} = ${typeText(schemas[name])}`),
    ...queries,
  ].join('\n\n') + '\n'
}

/** `#/components/schemas/DishResponse` → `DishResponse` */
const nameOf = (/** @type {string} */ reference) => reference.slice(reference.lastIndexOf('/') + 1)

/** `GET /api/cook/menus/{id}/order-lines` → `GetCookMenusIdOrderLinesQuery` */
const queryName = (/** @type {string} */ method, /** @type {string} */ path) =>
  [method, ...path.replace(/^\/api/, '').split(/\W+/), 'query'].map((word) => word.charAt(0).toUpperCase() + word.slice(1)).join('')

const knownKeywords = ['$ref', 'oneOf', 'enum', 'type', 'format', 'items', 'additionalProperties', 'properties', 'required']

/** @param {any} schema */
function typeText(schema) {
  const unknown = Object.keys(schema).filter((keyword) => !knownKeywords.includes(keyword))
  if (unknown.length > 0) throw new Error(`web/scripts/contract.mjs does not know ${unknown.join(', ')} in ${JSON.stringify(schema)}`)

  if (schema.$ref) return nameOf(schema.$ref)
  if (schema.enum) return schema.enum.map((word) => `'${word}'`).join(' | ')
  if (schema.oneOf) return union(schema.oneOf.map(typeText))
  if (!schema.type) return 'unknown'
  return union([schema.type].flat().map((type) => {
    switch (type) {
      case 'array': {
        const item = typeText(schema.items)
        return item.includes('|') ? `(${item})[]` : `${item}[]`
      }
      case 'object':
        return schema.additionalProperties ? `Record<string, ${typeText(schema.additionalProperties)}>` : objectText(schema.properties, schema.required ?? [])
      case 'integer':
        return 'number'
      case 'string': case 'number': case 'boolean': case 'null':
        return type
      default:
        throw new Error(`web/scripts/contract.mjs does not know the type "${type}"`)
    }
  }))
}

/**
 * One line per property, so a change in a record is one line of the diff; a text says which kind it is (`date-time`).
 * @param {Record<string, any>} properties
 * @param {string[]} required
 */
function objectText(properties, required) {
  const lines = Object.entries(properties).map(
    ([name, schema]) => `  ${name}${required.includes(name) ? '' : '?'}: ${typeText(schema)}${schema.format && [schema.type].flat().includes('string') ? ` // ${schema.format}` : ''}`,
  )
  return `{\n${lines.join('\n')}\n}`
}

/** null comes last, as in the types written by hand; `unknown` takes the rest in. */
const union = (/** @type {string[]} */ types) =>
  types.includes('unknown') ? 'unknown' : [...types.filter((type) => type !== 'null'), ...types.filter((type) => type === 'null')].join(' | ')

/**
 * The types these files of an app declare and its src/api/contract.ts does not compare: `src/api/types.ts: Activity`. The
 * app's tests know which ones have no counterpart in the API, and fail for any other.
 * @param {App} app
 * @param {string[]} files
 */
export function notCompared(app, files) {
  const read = (/** @type {string} */ file) => readFileSync(join(web, app, file), 'utf8')
  const contract = read('src/api/contract.ts')
  // import type * as T from './types.ts' … Answer<'Dish', T.Dish, Api.DishResponse> … Answer<'Session', Omit<Auth.Session, 'roles'>, …>
  const imported = new Map([...contract.matchAll(/^import type \* as (\w+) from '(.+)'$/gm)].map(([, name, path]) => [name, posix.join('src/api', path)]))
  const compared = new Set(
    [...contract.matchAll(/\b(?:Answer|Body)<'(\w+)', (?:Omit<)?(\w+)\.(\w+)/g)].map(([check, name, from, type]) => {
      if (name !== type) throw new Error(`src/api/contract.ts reports ${type} as ${name}: ${check}`)
      return `${imported.get(from)}: ${type}`
    }),
  )
  return files
    .flatMap((file) => [...read(file).matchAll(/^(?:export )?(?:type|interface) (\w+)/gm)].map(([, type]) => `${file}: ${type}`))
    .filter((type) => !compared.has(type))
}

/**
 * The places where an app writes a body out at the request and does not say which record it is: `src/api/cooks.ts:41`. With
 * `{ … } satisfies Api.<Record>` the compiler compares it like the named types; without it nobody notices that the API reads
 * another field now.
 * @param {App} app
 */
export function bodiesWithoutRecord(app) {
  const source = join(web, app, 'src')
  return readdirSync(source, { encoding: 'utf8', recursive: true })
    .map((file) => file.replaceAll('\\', '/'))
    .filter((file) => /\.tsx?$/.test(file) && !file.includes('.test.') && !file.startsWith('test/'))
    .sort()
    .flatMap((file) => linesWithoutRecord(readFileSync(join(source, file), 'utf8')).map((line) => `src/${file}:${line}`))
}

/** What stands before a body: `api.post<Menu>(path, `, `method: 'POST', body: `, `path: '/api/…', body: ` or `JSON.stringify(`. */
const beforeBody = /(?:\.(?:post|put|patch)(?:<[^()]*>)?\([^(){}]*,|\b(?:method|path): [^{},]+,\s*body:|\bJSON\.stringify\()\s*(?=\{)/g

/** @param {string} source */
export function linesWithoutRecord(source) {
  // The braces of a path, `/api/cook/menus/${menu.id}`, are not those of the body.
  const code = source.replace(/`[^`]*`/g, (text) => text.replace(/[^\n]/g, '_'))
  return [...code.matchAll(beforeBody)].flatMap((match) => {
    const start = match.index + match[0].length
    let end = start + 1
    for (let open = 1; open > 0 && end < code.length; end++) open += code[end] === '{' ? 1 : code[end] === '}' ? -1 : 0
    const isEmpty = code.slice(start + 1, end - 1).trim() === ''
    return isEmpty || /^\s*satisfies\s/.test(code.slice(end)) ? [] : [code.slice(0, start).split('\n').length]
  })
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const app = process.argv[2]
  if (app !== 'miniapp' && app !== 'admin') throw new Error('Usage: node contract.mjs miniapp|admin')
  writeFileSync(join(web, app, generatedFile), generate(app))
  console.log(`Written: web/${app}/${generatedFile}. Next: npm run build, which compares the hand-written types with it.`)
}

// How the hand-written types of an app are compared with the ones generated from the API's contract (scripts/contract.mjs).
// Types only, for both apps' src/api/contract.ts: nothing here reaches a bundle.

/**
 * Compiles only when there is no problem; else tsc prints the problems themselves, with the type and the field:
 * `Type '"Dish.photoUrl: the API may send null"' does not satisfy the constraint 'never'.`
 */
export type Check<Problem extends never> = Problem

/**
 * What is wrong with `App` as the type of something the API sends as `Api`: a field that is not sent (renamed, removed), a
 * null or a word the app does not expect, a word that never comes. The app may leave a field out, and may expect less than
 * it could (`string` for a choice, null where none comes).
 */
export type Answer<Name extends string, App, Api> = unknown extends Api | App
  ? never
  : (null extends Api ? (null extends App ? never : `${Name}: the API may send null`) : never) | AnswerValue<Name, NonNullable<App>, NonNullable<Api>>

type AnswerValue<Name extends string, App, Api> = [Api] extends [never]
  ? never
  : [Api] extends [string]
    ? string extends App
      ? never
      : string extends Api
        ? `${Name}: the API sends any text here`
        : `${Name}: the API may send '${Exclude<Api, App> & string}'` | `${Name}: the API never sends '${Exclude<App, Api> & string}'`
    : [Api] extends [number]
      ? number extends App ? never : `${Name}: the API sends a number`
      : [Api] extends [boolean]
        ? boolean extends App ? never : `${Name}: the API sends true or false`
        : [Api] extends [readonly (infer ApiItem)[]]
          ? [App] extends [readonly (infer AppItem)[]] ? Answer<`${Name}[]`, AppItem, ApiItem> : `${Name}: the API sends a list`
          : string extends keyof Api
            ? string extends keyof App ? Answer<`${Name}[key]`, App[string], Api[string]> : `${Name}: the API sends values by key`
            : [App] extends [object]
              ? { [Field in keyof App & string]-?: Field extends keyof Api
                  ? Answer<`${Name}.${Field}`, App[Field], Api[Field]> | (Optional<Api, Field> extends true ? (Optional<App, Field> extends true ? never : `${Name}.${Field}: the API may leave it out`) : never)
                  : `${Name}.${Field}: the API does not send it` }[keyof App & string]
              : `${Name}: the API sends an object`

/**
 * What is wrong with `App` as the type of something the app sends and the API reads as `Api`: a field the API does not read
 * (renamed, removed), one it needs and may not get, a null or a word it does not take.
 */
export type Body<Name extends string, App, Api> = unknown extends Api
  ? never
  : (null extends App ? (null extends Api ? never : `${Name}: the API does not take null`) : never) | BodyValue<Name, NonNullable<App>, NonNullable<Api>>

type BodyValue<Name extends string, App, Api> = [App] extends [never]
  ? never
  : [Api] extends [string]
    ? [App] extends [Api]
      ? never
      : string extends App
        ? `${Name}: the API takes only certain words here`
        : `${Name}: the API does not take '${Exclude<App, Api> & string}'`
    : [Api] extends [number]
      ? [App] extends [number] ? never : `${Name}: the API takes a number`
      : [Api] extends [boolean]
        ? [App] extends [boolean] ? never : `${Name}: the API takes true or false`
        : [Api] extends [readonly (infer ApiItem)[]]
          ? [App] extends [readonly (infer AppItem)[]] ? Body<`${Name}[]`, AppItem, ApiItem> : `${Name}: the API takes a list`
          : [App] extends [object]
            ? | { [Field in keyof App & string]-?: Field extends keyof Api
                  ? Body<`${Name}.${Field}`, App[Field], Api[Field]>
                  : `${Name}.${Field}: the API does not read it` }[keyof App & string]
              | { [Field in keyof Api & string]-?: Optional<Api, Field> extends true
                  ? never
                  : Field extends keyof App
                    ? (Optional<App, Field> extends true ? `${Name}.${Field}: the API needs it` : never)
                    : `${Name}.${Field}: the API needs it` }[keyof Api & string]
            : `${Name}: the API takes an object`

/** Whether a `Field?:` may be missing. */
type Optional<Type, Field extends keyof Type> = {} extends Pick<Type, Field> ? true : false

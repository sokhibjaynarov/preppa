import { expectTypeOf, it } from 'vitest'
import type { Answer, Body } from '../../../scripts/contract-check.ts'

// What contract.ts would say. `tsc -b` checks these (npm run build); when the tests run they do nothing.

type Status = 'closed' | 'open'
type Menu = { id: number; date: string; status: Status; note: string | null; items: { name: string; limit: number | null }[] }
type Dish = { name: string; price: number; photo?: string | null; category?: Status | null }

it('an answer fits when the app expects what comes, or less of it', () => {
  expectTypeOf<Answer<'Menu', Menu, Menu>>().toEqualTypeOf<never>()
  expectTypeOf<Answer<'Menu', { id: number; status?: Status | null; items?: { name: string }[] }, Menu>>().toEqualTypeOf<never>()
  expectTypeOf<Answer<'Menu', { status: string }, Menu>>().toEqualTypeOf<never>()
  expectTypeOf<Answer<'Menu', { note: unknown }, { note: unknown }>>().toEqualTypeOf<never>()
})

it('an answer that changed is named with its field', () => {
  expectTypeOf<Answer<'Menu', Menu & { photoUrl: string | null }, Menu>>().toEqualTypeOf<'Menu.photoUrl: the API does not send it'>()
  expectTypeOf<Answer<'Menu', { note: string }, Menu>>().toEqualTypeOf<'Menu.note: the API may send null'>()
  expectTypeOf<Answer<'Dish', { photo: string | null }, Dish>>().toEqualTypeOf<'Dish.photo: the API may leave it out'>()
  expectTypeOf<Answer<'Menu', { items: { limit: number }[] }, Menu>>().toEqualTypeOf<'Menu.items[].limit: the API may send null'>()
  expectTypeOf<Answer<'Menu', { items: { name: string } }, Menu>>().toEqualTypeOf<'Menu.items: the API sends a list'>()
  expectTypeOf<Answer<'Menu', { date: number }, Menu>>().toEqualTypeOf<'Menu.date: the API sends any text here'>()
  expectTypeOf<Answer<'Menu', { id: string }, Menu>>().toEqualTypeOf<'Menu.id: the API sends a number'>()
})

it('the words of an answer are the same on both sides', () => {
  expectTypeOf<Answer<'Status', 'open', Status>>().toEqualTypeOf<"Status: the API may send 'closed'">()
  expectTypeOf<Answer<'Status', Status | 'draft', Status>>().toEqualTypeOf<"Status: the API never sends 'draft'">()
})

it('a request fits when the API gets what it needs, in words it knows', () => {
  expectTypeOf<Body<'Dish', { name: string; price: number }, Dish>>().toEqualTypeOf<never>()
  expectTypeOf<Body<'Dish', { name: string; price: number; category: 'open' }, Dish>>().toEqualTypeOf<never>()
})

it('a request that does not fit is named with its field', () => {
  expectTypeOf<Body<'Dish', { name: string }, Dish>>().toEqualTypeOf<'Dish.price: the API needs it'>()
  expectTypeOf<Body<'Dish', { name: string; price?: number }, Dish>>().toEqualTypeOf<'Dish.price: the API needs it'>()
  expectTypeOf<Body<'Dish', { name: string; price: number | null }, Dish>>().toEqualTypeOf<'Dish.price: the API does not take null'>()
  expectTypeOf<Body<'Dish', { name: string; price: number; limit: number }, Dish>>().toEqualTypeOf<'Dish.limit: the API does not read it'>()
  expectTypeOf<Body<'Dish', { name: string; price: number; category: 'draft' }, Dish>>().toEqualTypeOf<"Dish.category: the API does not take 'draft'">()
  expectTypeOf<Body<'Dish', { name: string; price: number; category: string }, Dish>>().toEqualTypeOf<'Dish.category: the API takes only certain words here'>()
})

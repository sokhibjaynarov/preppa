// "Proof" section: what the first cooks say. It is off in production until there is real data:
// the section renders only for stories in src/data/stories.ts that are marked `approved`
// (the cook agreed to be quoted). No stories, no section: no placeholder is ever shown.
// No import.meta here, so `node --test` can import this file (tests/unit/proof.test.ts).
import type { Lang } from '../i18n/index.ts'

export interface CookStory {
  /** The cook's name as they want it shown. */
  readonly name: string
  /** Kitchen or district, e.g. "Chilonzor". */
  readonly place: string
  /** What they said, per page language; a page without its language's quote leaves the story out. */
  readonly quote: Readonly<Partial<Record<Lang, string>>>
  /** Optional photo under public/, e.g. "/cooks/malika.webp". Square, 2x of the 96 px it is shown at. */
  readonly photo?: string
  /** True only with the cook's own OK to publish their name, photo and words. */
  readonly approved: boolean
}

/** The stories that may be published on `lang`'s page: approved, with a name and a quote in that language. */
export function visibleStories(stories: readonly CookStory[], lang: Lang): CookStory[] {
  return stories.filter(
    (story) => story.approved === true && story.name.trim() !== '' && (story.quote[lang] ?? '').trim() !== '',
  )
}

// The shape of the privacy policy and the terms for cooks (uz.ts is the binding text, ru.ts and en.ts translate it).
// Every sentence in them states what the platform does (SPEC and the code): change the text when that changes.

export interface Section {
  readonly heading: string
  readonly paragraphs?: readonly string[]
  readonly items?: readonly string[]
}

export interface LegalDocument {
  /** The page's h1, <title> and footer link. */
  readonly title: string
  /** <meta name="description">. */
  readonly description: string
  readonly sections: readonly Section[]
}

export interface LegalTexts {
  /** The line under the title, with the date of the text. */
  readonly updated: string
  readonly operatorHeading: string
  readonly operator: string
  readonly stir: string
  readonly pinfl: string
  readonly address: string
  /** `analytics`: the landing page was built with Cloudflare Web Analytics. */
  readonly privacy: (options: { analytics: boolean }) => LegalDocument
  readonly terms: LegalDocument
}

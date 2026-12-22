import { render, screen } from '@testing-library/react'
import { fireEvent } from '@testing-library/react'
import { InternationalizationProvider } from '@astryxdesign/core/i18n'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { uzbekAstryxMessages } from '../i18n/astryxMessages.ts'
import { withUzbekNames } from '../format/uzIntl.ts'
import { DateField } from './DateField.tsx'

/** An `Intl` with no Uzbek data at all, as Chrome's: whatever is Uzbek in the result is ours. */
const withoutUzbek = new Proxy(Intl.DateTimeFormat, {
  construct(target, [locales, options]: [string, Intl.DateTimeFormatOptions?]) {
    if (String(locales).startsWith('uz')) throw new Error('no Uzbek data')
    return new target(locales, options)
  },
})

describe('Uzbek names over an Intl without them', () => {
  const Format = withUzbekNames(withoutUzbek)
  const friday = new Date('2026-12-04T12:00:00Z')

  it.each([
    [{ month: 'long', year: 'numeric' }, 'dekabr 2026'],
    [{ weekday: 'short' }, 'Ju'],
    [{ weekday: 'long', year: 'numeric', month: 'long', day: 'numeric' }, 'juma 4 dekabr 2026'],
    [{ year: 'numeric', month: 'short', day: 'numeric' }, '4 dek 2026'],
  ] as const)('formats %j', (options, expected) => {
    const text = new Format('uz-Latn-UZ', { ...options, timeZone: 'UTC' }).format(friday)

    expect(text.replace(',', '')).toBe(expected)
  })

  it('leaves other languages alone', () => {
    expect(new Format('en-US', { month: 'long', timeZone: 'UTC' }).format(friday)).toBe('December')
  })
})

describe('DateField', () => {
  afterEach(() => vi.restoreAllMocks())

  it('shows an Uzbek calendar that starts on Monday', async () => {
    render(
      <InternationalizationProvider locale="uz-Latn-UZ" messages={uzbekAstryxMessages}>
        <DateField label="Sana" value="2026-12-16" onChange={() => undefined} />
      </InternationalizationProvider>,
    )
    expect(screen.getByRole('combobox', { name: 'Sana' })).toHaveValue('16-dekabr, 2026')

    fireEvent.click(screen.getAllByRole('button', { name: /taqvim/i })[0]!)

    expect(await screen.findByText('dekabr 2026')).toBeInTheDocument()
    const headers = screen.getAllByRole('columnheader').map((cell) => cell.textContent)
    expect(headers).toEqual(['Du', 'Se', 'Ch', 'Pa', 'Ju', 'Sh', 'Ya'])
  })

  // Both locales start their week on Sunday or Monday by their own rules: the panel always starts on Monday.
  it.each([
    ['ru-RU', /^пн/i],
    ['en-US', /^mo/i],
  ])('starts the week on Monday in the %s panel too', async (locale, monday) => {
    render(
      <InternationalizationProvider locale={locale}>
        <DateField label="Date" value="2026-12-16" onChange={() => undefined} />
      </InternationalizationProvider>,
    )

    fireEvent.click(screen.getAllByRole('button', { name: /calendar|календар/i })[0]!)

    const headers = await screen.findAllByRole('columnheader')
    expect(headers).toHaveLength(7)
    expect(headers[0]!.textContent).toMatch(monday)
  })
})

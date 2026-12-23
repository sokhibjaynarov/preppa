/**
 * The app's colors from Telegram's theme. Telegram made them for its own screens: in most of its default themes its gray on
 * a card, its blue on a pale blue button or its white on the button are too weak to read. A color that reads well (WCAG AA)
 * stays exactly as Telegram gives it; a weak one goes towards black or white, only as far as it has to.
 */

/** What this app takes of Telegram's theme parameters; an older Telegram sends fewer of them. */
export type TelegramTheme = Readonly<
  Partial<
    Record<
      'bg_color' | 'secondary_bg_color' | 'text_color' | 'hint_color' | 'link_color' | 'button_color' | 'button_text_color' | 'destructive_text_color',
      string
    >
  >
>

/**
 * The color tokens of index.css (`--color-<name>`) that follow the theme. An `-ink` is the same color as text on a tint: on
 * a tinted button, a badge, a note.
 */
export type ThemeColor =
  | 'tg-bg'
  | 'tg-section'
  | 'tg-text'
  | 'tg-hint'
  | 'tg-link'
  | 'tg-link-ink'
  | 'tg-button'
  | 'tg-button-text'
  | 'tg-danger'
  | 'tg-danger-ink'
  | 'tg-control'
  | 'tg-hero-from'
  | 'tg-hero-to'
  | 'tg-hero-tint'
  | 'success'
  | 'warning'

export type ThemeColors = Record<ThemeColor, string>

type Rgb = readonly [red: number, green: number, blue: number]

const white: Rgb = [255, 255, 255]
const black: Rgb = [0, 0, 0]

/** The least contrast of a text, and of an icon or the border of a control. */
const TEXT = 4.5
const MARK = 3
/** A corrected color gets a hair more: the browser paints a tint in whole numbers, which costs it a little contrast. */
const HAIR = 0.05

/**
 * Our own green and amber (Telegram has none), and what stands in for a parameter that did not come. The plain colors of
 * index.css, for a page without Telegram, are what comes out of these (`theme.test.ts` compares them).
 */
const plain = {
  light: { hint: '#707579', link: '#2481cc', button: '#2481cc', danger: '#d93025', success: '#1e7e3e', warning: '#946500' },
  dark: { hint: '#98989e', link: '#6ab3f3', button: '#2481cc', danger: '#ff6767', success: '#4cd27a', warning: '#f5b400' },
}

function parse(color: string | undefined): Rgb | null {
  if (color === undefined || !/^#[\da-f]{6}$/i.test(color)) return null
  const value = Number.parseInt(color.slice(1), 16)
  return [value >> 16, (value >> 8) & 255, value & 255]
}

function format(color: Rgb): string {
  return `#${color.map((channel) => channel.toString(16).padStart(2, '0')).join('')}`
}

/** `share` of one color over another, as the browser paints `bg-tg-button/15`. */
function blend(over: Rgb, under: Rgb, share: number): Rgb {
  const channel = (index: 0 | 1 | 2) => over[index] * share + under[index] * (1 - share)
  return [channel(0), channel(1), channel(2)]
}

function luminance(color: Rgb): number {
  const linear = (index: 0 | 1 | 2) => {
    const value = color[index] / 255
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4
  }
  return 0.2126 * linear(0) + 0.7152 * linear(1) + 0.0722 * linear(2)
}

/** The contrast of a color on the ground where it is weakest. */
function weakest(color: Rgb, grounds: Rgb[]): number {
  const own = luminance(color) + 0.05
  return Math.min(
    ...grounds.map((ground) => {
      const other = luminance(ground) + 0.05
      return Math.max(own, other) / Math.min(own, other)
    }),
  )
}

/** As the browser gets it: whole numbers. */
function solid(color: Rgb): Rgb {
  return [Math.round(color[0]), Math.round(color[1]), Math.round(color[2])]
}

/**
 * The color itself when it has `least` contrast on every ground, else the nearest one towards black or white that has.
 * `grounds` gets the color too: a badge is a tint of the very color its text has.
 */
function readable(color: Rgb, least: number, grounds: (color: Rgb) => Rgb[]): Rgb {
  if (weakest(color, grounds(color)) >= least) return color
  const end = weakest(black, grounds(black)) >= weakest(white, grounds(white)) ? black : white
  for (let step = 1; step < 100; step++) {
    const next = solid(blend(end, color, step / 100))
    if (weakest(next, grounds(next)) >= least + HAIR) return next
  }
  return end
}

/** The shares of the tints here are the ones in the class names (`bg-tg-danger/12`): `theme.test.ts` knows every one in use. */
export function themeColors(theme: TelegramTheme): ThemeColors {
  const bg = parse(theme.bg_color) ?? white
  const dark = weakest(white, [bg]) > weakest(black, [bg])
  const own = dark ? plain.dark : plain.light
  const given = (color: string | undefined, instead: string) => parse(color) ?? parse(instead)!

  const givenText = parse(theme.text_color) ?? (dark ? white : black)
  const card = parse(theme.secondary_bg_color) ?? solid(blend(givenText, bg, 0.06))
  const page = [bg, card]
  const tint = (color: Rgb, share: number, under = page) => under.map((ground) => blend(color, ground, share))

  const buttonText = parse(theme.button_text_color) ?? white
  const onButton = () => [buttonText]
  const givenButton = given(theme.button_color, own.button)
  const button = readable(givenButton, TEXT, onButton)
  /** The banner is the button's color, darker. */
  const hero = (share: number) => readable(solid(blend(givenButton, black, share)), TEXT, onButton)

  /** A row the user picked is tinted, with every kind of text and field on it. */
  const rows = [...page, ...tint(button, 0.1)]
  const givenDanger = given(theme.destructive_text_color, own.danger)
  const danger = readable(givenDanger, TEXT, () => rows)
  const success = readable(given(undefined, own.success), TEXT, (color) => [...page, ...tint(color, 0.15)])
  const warning = readable(given(undefined, own.warning), TEXT, (color) => [...page, ...tint(color, 0.15)])

  // A question or an alert is a tinted box with tinted buttons in it.
  const alerts = tint(danger, 0.1)
  const boxes = [...rows, ...alerts]
  const notes = [...boxes, ...tint(warning, 0.2), ...tint(success, 0.1)]
  const givenHint = given(theme.hint_color, own.hint)
  const hint = readable(givenHint, TEXT, () => rows)
  const givenLink = given(theme.link_color, own.link)
  const link = readable(readable(givenLink, TEXT, () => page), MARK, () => tint(button, 0.15))

  return {
    'tg-bg': format(bg),
    'tg-section': format(card),
    'tg-text': format(readable(givenText, TEXT, () => [...notes, ...tint(button, 0.15), ...tint(hint, 0.2)])),
    'tg-hint': format(hint),
    'tg-link': format(link),
    'tg-link-ink': format(readable(givenLink, TEXT, () => [...notes, ...tint(button, 0.15, [...page, ...boxes])])),
    'tg-button': format(button),
    'tg-button-text': format(buttonText),
    'tg-danger': format(danger),
    'tg-danger-ink': format(readable(givenDanger, TEXT, () => [...tint(danger, 0.15), ...tint(danger, 0.12, alerts)])),
    'tg-control': format(readable(solid(blend(givenHint, bg, 0.25)), MARK, () => rows)),
    'tg-hero-from': format(hero(0.85)),
    'tg-hero-to': format(hero(0.7)),
    'tg-hero-tint': format(hero(0.55)),
    success: format(success),
    warning: format(warning),
  }
}

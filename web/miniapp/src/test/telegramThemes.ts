import type { TelegramTheme } from '../telegram/theme.ts'

/**
 * Telegram's own themes as its apps pass them to a Mini App. Read on 2026-12-22 from the public sources of Telegram for
 * iOS, Android and Desktop, Web A and Web K; the older iOS blue is still on many phones.
 */
const themes = {
  'iOS light': '#ffffff #efeff4 #000000 #8e8e93 #0088ff #0088ff #ffffff #ff3b30',
  'iOS light, older': '#ffffff #efeff4 #000000 #8e8e93 #007aff #007aff #ffffff #ff3b30',
  'iOS dark': '#000000 #1c1c1d #ffffff #98989e #3e88f7 #3e88f7 #ffffff #eb5545',
  'iOS dark, in a sheet': '#1c1c1d #1c1c1d #ffffff #98989e #3e88f7 #3e88f7 #ffffff #eb5545',
  'iOS dark tinted': '#18232e #18232e #ffffff #dbf5ff #2ea6ff #2ea6ff #ffffff #ff6767',
  'Android light': '#ffffff #f1f1f3 #1a1d21 #a8a8a8 #298acf #229af0 #ffffff #cc2929',
  'Android day': '#ffffff #f1f1f3 #333333 #a8a8a8 #298acf #4da0eb #ffffff #cc2929',
  'Android dark blue': '#212d3b #151e27 #ffffff #7d8b99 #5eabe1 #229af0 #ffffff #ee686f',
  'Android night': '#1e1e1e #000000 #ffffff #7d7d7d #57a7e0 #229af0 #ffffff #ee686f',
  'Desktop day': '#ffffff #f1f1f1 #000000 #999999 #168acd #40a7e3 #ffffff #d14e4e',
  'Desktop night': '#17212b #232e3c #f5f5f5 #708499 #6ab3f3 #5288c1 #ffffff #ec3942',
  'Desktop night, green': '#282e33 #313b43 #f5f5f5 #82868a #4be1c3 #3fc1b0 #ffffff #f57474',
  'Web A light': '#ffffff #f4f4f5 #000000 #707579 #3390ec #3390ec #ffffff #e53935',
  'Web A dark': '#212121 #0f0f0f #ffffff #aaaaaa #8774e1 #8774e1 #ffffff #e53935',
  'Web K day': '#ffffff #f4f4f5 #000000 #707579 #3390ec #3390ec #ffffff #df3f40',
  'Web K light': '#ffffff #f4f4f5 #333333 #8c8e91 #2d7ed5 #2d7ed5 #ffffff #df3f40',
  'Web K night': '#212121 #181818 #ffffff #aaaaaa #8774e1 #8774e1 #ffffff #ff595a',
  'Web K tinted': '#1d2733 #151e27 #ffffff #7d8b99 #3685fa #3685fa #ffffff #ff595a',
}

const keys = ['bg_color', 'secondary_bg_color', 'text_color', 'hint_color', 'link_color', 'button_color', 'button_text_color', 'destructive_text_color'] as const

/** "background, card, text, gray, link, button, its text, red" as theme parameters. */
export function telegramTheme(colors: string): TelegramTheme {
  const values = colors.split(' ')
  return Object.fromEntries(keys.map((key, index) => [key, values[index]]))
}

export const telegramThemes: [name: string, theme: TelegramTheme][] = Object.entries(themes).map(([name, colors]) => [name, telegramTheme(colors)])

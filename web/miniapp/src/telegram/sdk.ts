import {
  backButton,
  hapticFeedback,
  init,
  locationManager,
  mainButton,
  miniApp,
  openLink,
  openTelegramLink,
  requestPhoneAccess,
  requestWriteAccess,
  themeParams,
  viewport,
} from '@tma.js/sdk-react'
import { useEffect, useRef } from 'react'
import { themeColors } from './theme.ts'

/**
 * Thin wrapper over the Telegram Mini Apps SDK. Every call is guarded: outside Telegram (dev in a browser, tests) the
 * SDK throws, and the app then simply has no native buttons.
 */
function attempt(action: () => void): boolean {
  try {
    action()
    return true
  } catch {
    return false
  }
}

let started = false

/** A short tap on the phone when a save went through (or failed); nothing outside Telegram or on a client without haptics. */
export function haptic(kind: 'success' | 'error'): void {
  attempt(() => hapticFeedback.notificationOccurred(kind))
}

/** Telegram's light or dark theme on <html>: `data-scheme` picks the plain colors of index.css, `color-scheme` the form controls. */
export function applyColorScheme(isDark: boolean): void {
  const scheme = isDark ? 'dark' : 'light'
  document.documentElement.dataset.scheme = scheme
  document.documentElement.style.colorScheme = scheme
}

/** The color tokens of index.css from Telegram's theme, with the ones too weak to read corrected (theme.ts). */
function applyThemeColors(): void {
  for (const [name, color] of Object.entries(themeColors(themeParams.state()))) {
    document.documentElement.style.setProperty(`--color-${name}`, color)
  }
}

/** Initializes the SDK once: the theme's colors as CSS variables, back and main buttons mounted. */
export function startTelegram(): void {
  if (started) return
  started = true
  if (!attempt(() => init())) return
  attempt(() => themeParams.mount())
  attempt(() => themeParams.bindCssVars())
  attempt(() => {
    applyColorScheme(themeParams.isDark())
    themeParams.isDark.sub(applyColorScheme)
  })
  attempt(() => {
    applyThemeColors()
    themeParams.state.sub(applyThemeColors)
  })
  attempt(() => backButton.mount())
  attempt(() => mainButton.mount())
  // `--tg-viewport-safe-area-inset-*` and `--tg-viewport-content-safe-area-inset-*`: the notch and Telegram's own header in
  // fullscreen; index.css pads the page top by them (--app-top), so a title is never under the header.
  attempt(() => {
    void viewport
      .mount()
      .then(() => viewport.bindCssVars())
      .catch(() => {})
  })
  attempt(() => miniApp.mount())
  attempt(() => miniApp.ready())
}

/**
 * Shows Telegram's back button while `onBack` is set. Returns whether the native button is available, so a screen can
 * render its own back control instead (outside Telegram: a browser, "Oshpaz nomidan kirish").
 */
export function useBackButton(onBack: (() => void) | null): boolean {
  const handler = useRef(onBack)
  useEffect(() => {
    handler.current = onBack
  })
  const visible = onBack !== null
  const available = isBackButtonAvailable()

  useEffect(() => {
    if (!visible) {
      attempt(() => backButton.hide())
      return
    }

    attempt(() => backButton.show())
    let off: (() => void) | undefined
    attempt(() => {
      off = backButton.onClick(() => handler.current?.())
    })
    return () => {
      off?.()
      attempt(() => backButton.hide())
    }
  }, [visible])

  return available
}

function isBackButtonAvailable(): boolean {
  try {
    return backButton.isMounted()
  } catch {
    return false
  }
}

export type MainButtonProps = { text: string; onClick: () => void; enabled?: boolean; loading?: boolean }

/**
 * Telegram's MainButton for the screen's primary action; null hides it. Returns whether the native button is
 * available, so a screen can render its own button instead (outside Telegram).
 */
export function useMainButton(props: MainButtonProps | null): boolean {
  const handler = useRef(props?.onClick)
  useEffect(() => {
    handler.current = props?.onClick
  })
  const available = isMainButtonAvailable()
  const shown = props !== null
  const text = props?.text ?? ''
  const enabled = props?.enabled ?? true
  const loading = props?.loading ?? false

  useEffect(() => {
    if (!shown || !available) {
      attempt(() => mainButton.setParams({ isVisible: false }))
      return
    }

    // Disabled while saving: a second tap must not send the form again.
    attempt(() => mainButton.setParams({ text, isVisible: true, isEnabled: enabled && !loading, isLoaderVisible: loading }))
    let off: (() => void) | undefined
    attempt(() => {
      off = mainButton.onClick(() => handler.current?.())
    })
    return () => {
      off?.()
      attempt(() => mainButton.setParams({ isVisible: false }))
    }
  }, [shown, text, enabled, loading, available])

  return available
}

function isMainButtonAvailable(): boolean {
  try {
    return mainButton.isMounted()
  } catch {
    return false
  }
}

/** A broken screen can leave Telegram's buttons on the phone with nobody listening: `main` only, or `all` with the back one. */
export function hideNativeButtons(which: 'main' | 'all'): void {
  attempt(() => mainButton.setParams({ isVisible: false }))
  if (which === 'all') attempt(() => backButton.hide())
}

/**
 * Asks Telegram to share the user's phone with the bot (`requestPhoneAccess`): Telegram then sends the user's own
 * contact to the bot's chat, and the bot webhook verifies it. The result here proves nothing; 'unavailable' outside
 * Telegram or on clients older than Mini Apps 6.9.
 */
export async function askPhoneAccess(): Promise<'sent' | 'cancelled' | 'unavailable'> {
  try {
    const status = await requestPhoneAccess()
    return status === 'sent' ? 'sent' : 'cancelled'
  } catch {
    return 'unavailable'
  }
}

/** Asks Telegram to let the bot message the user (`requestWriteAccess`). */
export async function askWriteAccess(): Promise<'allowed' | 'denied' | 'unavailable'> {
  try {
    const status = await requestWriteAccess()
    return status === 'allowed' ? 'allowed' : 'denied'
  } catch {
    return 'unavailable'
  }
}

export type CurrentLocation = { kind: 'unsupported' } | { kind: 'denied' } | { kind: 'point'; lat: number; lng: number }

/**
 * "Hozirgi joylashuvim": the device's point through Telegram's LocationManager (Mini Apps 8.0+). 'unsupported' outside
 * Telegram or on older clients, 'denied' when the user refuses; either way the user puts the pin on the map by hand.
 * The point is never logged.
 */
export async function getCurrentLocation(): Promise<CurrentLocation> {
  try {
    if (!locationManager.isSupported()) return { kind: 'unsupported' }
    if (!locationManager.isMounted()) await locationManager.mount()
    const point = await locationManager.requestLocation()
    return point ? { kind: 'point', lat: point.latitude, lng: point.longitude } : { kind: 'denied' }
  } catch {
    return { kind: 'unsupported' }
  }
}

/** Opens a chat with the bot (the map fallback: the user sends the location there). False outside Telegram. */
export function openBotChat(username: string): boolean {
  return attempt(() => openTelegramLink(`https://t.me/${username}`))
}

/**
 * Telegram's share sheet for a link (the cook sends the courier link to anyone). False outside Telegram: the caller copies
 * the link instead.
 */
export function shareTelegramLink(url: string): boolean {
  return attempt(() => openTelegramLink(`https://t.me/share/url?url=${encodeURIComponent(url)}`))
}

/** Closes the Mini App; outside Telegram nothing happens. */
export function closeMiniApp(): void {
  attempt(() => miniApp.close())
}

/** Opens a web page outside the Mini App (Telegram's in-app browser); a new tab outside Telegram. */
export function openExternalLink(url: string): boolean {
  if (attempt(() => openLink(url))) return true
  return window.open(url, '_blank', 'noopener,noreferrer') !== null
}

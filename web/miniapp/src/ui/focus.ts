import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { RefObject } from 'react'

/*
 * Where the focus goes when what had it leaves the screen. The browser drops it to the page start: a keyboard then has to
 * walk through the whole page again, and a screen reader says nothing about what is new. A heading that takes it has
 * `tabindex="-1"`: focusable from here only, no stop for Tab, no ring (index.css), and a phone opens no keyboard for it.
 */

/** Also a `ref` for a heading that opens together with its block, in place of what the user has just pressed. */
export function focusHeading(heading: HTMLElement | null | undefined): void {
  if (!heading) return
  heading.tabIndex = -1
  heading.focus({ preventScroll: true })
}

/** The page has shown a screen. Its first one leaves the focus alone: reading starts at the top of the page by itself. */
let opened = false

/** The heading of a screen: a screen that takes another one's place takes the focus there. */
export function useScreenHeading(): RefObject<HTMLHeadingElement | null> {
  const heading = useRef<HTMLHeadingElement>(null)
  const [replaces] = useState(() => opened)
  useEffect(() => {
    opened = true
    if (replaces) focusHeading(heading.current)
  }, [replaces])
  return heading
}

/**
 * A button that opens something in its own place: the focus goes inside with it, and comes back to the button when that
 * closes. `open` must become true only by the user's own action; it may close by itself under a user who is somewhere else
 * (an edit that settles the question), and the focus then stays where they are.
 */
export function useSwapFocus<T extends HTMLElement>(open: boolean): { opener: RefObject<HTMLButtonElement | null>; inside: RefObject<T | null> } {
  const opener = useRef<HTMLButtonElement>(null)
  const inside = useRef<T>(null)
  const shown = useRef(open)
  useLayoutEffect(() => {
    if (shown.current === open) return
    shown.current = open
    if (open) inside.current?.focus()
    // What closed with the focus in it has dropped it to the page.
    else if (document.activeElement === document.body) opener.current?.focus()
  }, [open])
  return { opener, inside }
}

/**
 * For a block that may leave with the focus in it (an answered question, the "not updated" bar): the nearest heading above
 * it takes the focus, else the screen's own.
 */
export function useHeadingFallback<T extends HTMLElement>(): RefObject<T | null> {
  const block = useRef<T>(null)
  useLayoutEffect(
    () => () => {
      const element = block.current
      if (!element?.contains(document.activeElement)) return
      const headings: HTMLElement[] = []
      for (let section = element.closest('section'); section; section = section.parentElement?.closest('section') ?? null) {
        const heading = section.querySelector<HTMLElement>('h1, h2, h3')
        if (heading) headings.push(heading)
      }
      // After React has finished: a heading may leave together with the block, and a new screen takes the focus itself.
      queueMicrotask(() => {
        if (document.activeElement !== document.body) return
        focusHeading(headings.find((heading) => heading.isConnected) ?? document.querySelector<HTMLElement>('main h1'))
      })
    },
    [],
  )
  return block
}

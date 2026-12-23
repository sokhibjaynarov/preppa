import { useState } from 'react'

export type Chip = { target: string; label: string }

function reducedMotion(): boolean {
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

/** Sticky category shortcuts: a tap scrolls to the section with that id (every section stays on the page). */
export function Chips({ label, items }: { label: string; items: Chip[] }) {
  const [current, setCurrent] = useState<string | null>(null)
  return (
    <nav aria-label={label} className="sticky top-(--app-top) z-10 -mx-4 mb-3 bg-tg-bg px-4 py-2">
      <ul className="flex gap-2 overflow-x-auto">
        {items.map((item) => (
          <li key={item.target} className="shrink-0">
            <button
              type="button"
              aria-current={current === item.target ? 'true' : undefined}
              onClick={() => {
                setCurrent(item.target)
                document.getElementById(item.target)?.scrollIntoView({ behavior: reducedMotion() ? 'auto' : 'smooth', block: 'start' })
              }}
              className="min-h-11 rounded-full bg-tg-section px-4 text-sm font-semibold whitespace-nowrap aria-[current=true]:bg-tg-text aria-[current=true]:text-tg-bg"
            >
              {item.label}
            </button>
          </li>
        ))}
      </ul>
    </nav>
  )
}

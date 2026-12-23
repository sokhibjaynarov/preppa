import { Icon } from './Icon.tsx'
import type { IconName } from './Icon.tsx'

type Tab<T extends string> = { id: T; label: string; icon: IconName }

/** The bottom navigation: icon and label per section, the current one marked. Equally wide, unless a label needs more room. */
export function TabBar<T extends string>({ label, tabs, current, onSelect }: { label: string; tabs: Tab<T>[]; current: T; onSelect: (id: T) => void }) {
  return (
    <nav aria-label={label} className="fixed inset-x-0 bottom-0 z-20 border-t border-tg-line bg-tg-bg pb-[env(safe-area-inset-bottom)]">
      <ul className="mx-auto flex max-w-160">
        {tabs.map((tab) => (
          <li key={tab.id} className="min-w-min flex-1">
            <button
              type="button"
              aria-current={tab.id === current ? 'page' : undefined}
              onClick={() => onSelect(tab.id)}
              className="grid min-h-14 w-full justify-items-center content-center gap-0.5 text-[11px] text-tg-hint aria-[current=page]:font-semibold aria-[current=page]:text-tg-link"
            >
              <Icon name={tab.icon} size={22} />
              <span className="whitespace-nowrap">{tab.label}</span>
            </button>
          </li>
        ))}
      </ul>
    </nav>
  )
}

import { Icon } from './Icon.tsx'

const sizes = { md: 'size-12', lg: 'size-14' } as const

/**
 * A dish's picture: its photo, or (no photo yet) a tile with the dish's first letter, so a list of dishes without
 * photos still reads as a list of dishes. Decorative: the name always stands next to it.
 */
export function DishThumb({ name, url, size = 'lg' }: { name: string; url: string | null; size?: keyof typeof sizes }) {
  const box = `${sizes[size]} shrink-0 rounded-control`
  if (url) return <img src={url} alt="" width={size === 'lg' ? 56 : 48} height={size === 'lg' ? 56 : 48} loading="lazy" decoding="async" className={`${box} object-cover`} />
  const initial = Array.from(name.trim())[0]?.toUpperCase()
  return (
    <span aria-hidden="true" className={`${box} grid place-items-center bg-tg-button/15 text-xl font-bold text-tg-link-ink`}>
      {initial ?? <Icon name="dish" />}
    </span>
  )
}

import type { ComponentProps } from 'react'
import { Link } from 'react-router'

/**
 * The link component behind every Astryx link (LinkProvider): app paths go through the router,
 * anything else (external, new tab, download) stays a plain anchor.
 */
export function RouterLink({ href, ref, ...props }: ComponentProps<'a'>) {
  const isAppPath =
    href !== undefined &&
    href.startsWith('/') &&
    !href.startsWith('//') &&
    !href.startsWith('/api/') &&
    props.target === undefined &&
    props.download === undefined
  if (!isAppPath) return <a ref={ref} href={href} {...props} />
  return <Link ref={ref} to={href} {...props} />
}

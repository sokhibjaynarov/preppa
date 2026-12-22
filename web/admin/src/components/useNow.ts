import { useEffect, useState } from 'react'

const TICK_MS = 30_000

/** The current time, refreshed while the component is on screen: for "N minutes ago". */
export function useNow(): number {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(timer)
  }, [])
  return now
}

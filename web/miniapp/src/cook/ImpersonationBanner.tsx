import { useState } from 'react'
import { t } from '../i18n/index.ts'
import { useNow } from '../ui/useNow.ts'
import { Alert, Button } from '../ui/ui.tsx'
import type { Impersonation } from './impersonation.ts'

/**
 * The yellow bar of "Oshpaz nomidan kirish" (SPEC "Rollar, kirish va xavfsizlik"): whose panel this is, the mode, the
 * minutes left and "Chiqish". It stays on top while the screen scrolls (opaque underlay, so nothing shows through).
 */
export function ImpersonationBanner({ impersonation }: { impersonation: Impersonation }) {
  const now = useNow()
  const minutes = Math.max(0, Math.ceil((Date.parse(impersonation.expiresAt) - now) / 60_000))
  const [ending, setEnding] = useState(false)
  const [failed, setFailed] = useState(false)

  const exit = async () => {
    setEnding(true)
    setFailed(false)
    try {
      await impersonation.end()
    } catch {
      setFailed(true)
      setEnding(false)
    }
  }

  return (
    <div className="sticky top-0 z-10 bg-tg-bg">
      <div role="note" className="bg-warning/20 text-sm">
        <div className="mx-auto flex max-w-160 items-center gap-3 px-4 py-2">
          <span className="min-w-0 flex-1 break-words">
            <b className="block">{t('impersonationAs', { name: impersonation.cookName })}</b>
            <span className="block">
              {t(impersonation.canWrite ? 'impersonationWrite' : 'impersonationReadOnly')}
              {' · '}
              <span className="tabular-nums">{t('impersonationMinutesLeft', { minutes: String(minutes) })}</span>
            </span>
          </span>
          <span className="shrink-0">
            <Button variant="link" onClick={() => void exit()} busy={ending}>
              {t('impersonationExit')}
            </Button>
          </span>
        </div>
      </div>
      {failed && (
        <div className="mx-auto max-w-160 px-4">
          <Alert text={t('network')} />
        </div>
      )}
    </div>
  )
}

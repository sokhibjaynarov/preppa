import { useEffect, useRef, useState } from 'react'
import type { ApiClient } from '../api/client.ts'
import type { LocationRequestState } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import { askWriteAccess, openBotChat } from '../telegram/sdk.ts'
import { Button, ErrorText } from '../ui/ui.tsx'
import { locationTiming } from './loadMap.ts'
import type { MapPoint } from './MapPicker.tsx'

type Props = {
  api: ApiClient
  /** `/api/customer/location-request` or `/api/cook/location-request`. */
  path: string
  /** The bot whose chat gets the "Joylashuvni yuborish" button. */
  botUsername: string | null
  /** The bot may message the user already; else `requestWriteAccess` first. */
  canMessage: boolean
  /** Tells the server the user allowed it (`POST .../write-access`). */
  onWriteAccess?: () => Promise<unknown>
  onPoint: (point: MapPoint) => void
  /** Called right before the bot's chat opens (Telegram may close the Mini App): the form saves its typing. */
  beforeOpen?: () => void
}

type Phase = 'idle' | 'starting' | 'waiting' | 'received' | 'expired' | 'denied'

/**
 * The map fallback (SPEC "Manzillar va xarita" → "Zaxira yo'l"): without WebGL or a working map the location goes
 * through the bot. A 10-minute request opens, the bot sends a `request_location` button, the user taps it in the chat,
 * and this screen polls the request until the point arrives. A location that arrived while the Mini App was closed
 * (the user came back through the bot's web_app button) is taken at once.
 */
export function LocationFallback({ api, path, botUsername, canMessage, onWriteAccess, onPoint, beforeOpen }: Props) {
  const [phase, setPhase] = useState<Phase>('idle')
  const [error, setError] = useState<unknown>(null)
  const onPointRef = useRef(onPoint)
  useEffect(() => {
    onPointRef.current = onPoint
  })

  const take = (state: LocationRequestState): boolean => {
    if (state.status === 'received' && state.lat !== null && state.lng !== null) {
      onPointRef.current({ lat: state.lat, lng: state.lng })
      setPhase('received')
      return true
    }
    return false
  }

  // Once on open: a point may be waiting already (sent while the Mini App was closed). Only from a request still open:
  // a received point lives on in location_requests, and yesterday's must not land in today's new address.
  const checked = useRef(false)
  useEffect(() => {
    if (checked.current) return
    checked.current = true
    api.get<LocationRequestState>(path).then(
      (state) => {
        if (state.expiresAt !== null && Date.parse(state.expiresAt) > Date.now()) take(state)
      },
      () => {},
    )
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [api, path])

  useEffect(() => {
    if (phase !== 'waiting') return
    let stopped = false
    const timer = window.setInterval(() => {
      api.get<LocationRequestState>(path).then(
        (state) => {
          if (stopped) return
          if (take(state)) stopped = true
          else if (state.status === 'expired' || state.status === 'none') {
            stopped = true
            setPhase('expired')
          }
        },
        () => {},
      )
    }, locationTiming.pollMs)
    return () => {
      stopped = true
      window.clearInterval(timer)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [phase, api, path])

  const start = async () => {
    setError(null)
    setPhase('starting')
    try {
      if (!canMessage) {
        if ((await askWriteAccess()) !== 'allowed') {
          setPhase('denied')
          return
        }
        await onWriteAccess?.()
      }
      await api.post<LocationRequestState>(path)
      if (botUsername) {
        beforeOpen?.()
        openBotChat(botUsername)
      }
      setPhase('waiting')
    } catch (failure) {
      setError(failure)
      setPhase('idle')
    }
  }

  if (phase === 'received') return <p role="status" className="font-semibold text-success">{t('locReceived')}</p>
  return (
    <div className="grid gap-2">
      {phase === 'waiting' ? (
        <>
          <p role="status" className="text-sm">{t('locWaiting')}</p>
          {botUsername && (
            <Button
              onClick={() => {
                beforeOpen?.()
                openBotChat(botUsername)
              }}
            >
              {t('locOpenChat')}
            </Button>
          )}
        </>
      ) : (
        <>
          {phase === 'expired' && <p role="status" className="text-sm">{t('locExpired')}</p>}
          {phase === 'denied' && <p role="status" className="text-sm">{t('locNeedWrite')}</p>}
          <Button variant="primary" onClick={() => void start()} busy={phase === 'starting'}>
            {t('locSendViaBot')}
          </Button>
        </>
      )}
      <ErrorText error={error} />
    </div>
  )
}

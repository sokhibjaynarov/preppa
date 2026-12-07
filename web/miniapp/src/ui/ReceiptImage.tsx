import { useEffect, useState } from 'react'
import { ApiError } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import { ErrorText, Loading } from './ui.tsx'

type State = { key: string } & ({ url: string } | { gone: true } | { failed: unknown })

/**
 * A receipt image: it is never a public URL, so it is fetched with the session's token and shown from a blob URL that
 * is dropped as soon as the image leaves the screen (nothing kept on disk or in the browser cache: `no-store`).
 */
export function ReceiptImage({ api, path, alt, dimmed }: { api: ApiClient; path: string; alt: string; dimmed?: boolean }) {
  const [loaded, setLoaded] = useState<State | null>(null)
  const [attempt, setAttempt] = useState(0)
  const key = `${path}#${attempt}`
  // An answer for an earlier path or try is not shown: until this one's arrives, "loading".
  const state = loaded?.key === key ? loaded : null

  useEffect(() => {
    const controller = new AbortController()
    let url: string | null = null
    api.blob(path, controller.signal).then(
      (blob) => {
        if (controller.signal.aborted) return
        url = URL.createObjectURL(blob)
        setLoaded({ key, url })
      },
      (error: unknown) => {
        if (controller.signal.aborted) return
        setLoaded(error instanceof ApiError && error.status === 404 ? { key, gone: true } : { key, failed: error })
      },
    )
    return () => {
      controller.abort()
      if (url) URL.revokeObjectURL(url)
    }
  }, [api, path, key])

  if (state === null) return <Loading />
  if ('gone' in state) return <p className="rounded-card bg-tg-bg px-4 py-6 text-center text-sm text-tg-hint">{t('receiptImageGone')}</p>
  if ('failed' in state) return <ErrorText error={state.failed} onRetry={() => setAttempt((value) => value + 1)} />
  return <img src={state.url} alt={alt} className={`w-full rounded-card object-contain ${dimmed ? 'opacity-60' : ''}`} />
}

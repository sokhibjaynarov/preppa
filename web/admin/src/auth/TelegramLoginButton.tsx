import { Center } from '@astryxdesign/core/Center'
import { VStack } from '@astryxdesign/core/Layout'
import { useEffect, useRef, useState } from 'react'
import { QueryError } from '../components/QueryError.tsx'
import { t } from '../i18n/index.ts'

export type TelegramAuthPayload = Record<string, string | number>

type Props = {
  botUsername: string
  onAuth: (payload: TelegramAuthPayload) => void
}

const WIDGET_SRC = 'https://telegram.org/js/telegram-widget.js?22'
const CALLBACK_NAME = 'preppaTelegramAuth'

/** Telegram's own button, drawn by its script; a script that does not load is said, with a retry. */
export function TelegramLoginButton({ botUsername, onAuth }: Props) {
  const containerRef = useRef<HTMLDivElement | null>(null)
  const onAuthRef = useRef(onAuth)
  const [attempt, setAttempt] = useState(1)
  const [failedAttempt, setFailedAttempt] = useState(0)

  useEffect(() => {
    onAuthRef.current = onAuth
  }, [onAuth])

  useEffect(() => {
    const container = containerRef.current
    if (!container) return
    const host = window as unknown as Record<string, unknown>

    // Defer the injection one tick: StrictMode's synchronous mount, unmount, mount
    // then never appends (and detaches) a script that would still execute.
    const timer = window.setTimeout(() => {
      // The callback must exist before the widget script runs.
      host[CALLBACK_NAME] = (user: TelegramAuthPayload) => onAuthRef.current(user)

      const script = document.createElement('script')
      script.async = true
      script.src = WIDGET_SRC
      script.dataset.telegramLogin = botUsername
      script.dataset.size = 'large'
      script.dataset.onauth = `${CALLBACK_NAME}(user)`
      script.onerror = () => setFailedAttempt(attempt)
      container.appendChild(script)
    }, 0)

    return () => {
      window.clearTimeout(timer)
      delete host[CALLBACK_NAME]
      container.replaceChildren()
    }
  }, [botUsername, attempt])

  return (
    <VStack>
      {failedAttempt === attempt && (
        <QueryError title={t('login.error.generic')} onRetry={() => setAttempt((current) => current + 1)} />
      )}
      <Center ref={containerRef} axis="both">
        {null}
      </Center>
    </VStack>
  )
}

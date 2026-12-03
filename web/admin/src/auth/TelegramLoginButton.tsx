import { Center } from '@astryxdesign/core/Center'
import { useEffect, useRef } from 'react'

export type TelegramAuthPayload = Record<string, string | number>

type Props = {
  botUsername: string
  onAuth: (payload: TelegramAuthPayload) => void
}

const WIDGET_SRC = 'https://telegram.org/js/telegram-widget.js?22'
const CALLBACK_NAME = 'oshpazimTelegramAuth'

export function TelegramLoginButton({ botUsername, onAuth }: Props) {
  const containerRef = useRef<HTMLDivElement | null>(null)
  const onAuthRef = useRef(onAuth)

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
      container.appendChild(script)
    }, 0)

    return () => {
      window.clearTimeout(timer)
      delete host[CALLBACK_NAME]
      container.replaceChildren()
    }
  }, [botUsername])

  return (
    <Center ref={containerRef} axis="both">
      {null}
    </Center>
  )
}

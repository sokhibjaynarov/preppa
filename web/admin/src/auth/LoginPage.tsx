import { Banner } from '@astryxdesign/core/Banner'
import { Card } from '@astryxdesign/core/Card'
import { Center } from '@astryxdesign/core/Center'
import { VStack } from '@astryxdesign/core/Layout'
import { Spinner } from '@astryxdesign/core/Spinner'
import { Heading, Text } from '@astryxdesign/core/Text'
import { useState } from 'react'
import { t, type MessageKey } from '../i18n/index.ts'
import { LanguageSwitcher } from '../shell/LanguageSwitcher.tsx'
import { AuthRejectedError, NotAdminError, signInAdmin } from './authApi.ts'
import type { AdminSession } from './session.ts'
import { TelegramLoginButton, type TelegramAuthPayload } from './TelegramLoginButton.tsx'

type Props = {
  onSignedIn: (session: AdminSession) => void
  /** The previous session ended with a 401: say so above the widget. */
  isSessionExpired?: boolean
}

type ErrorStatus = 'rejected' | 'notAdmin' | 'error'
type Status = 'idle' | 'loading' | ErrorStatus

const ERROR_KEYS: Record<ErrorStatus, MessageKey> = {
  rejected: 'login.error.rejected',
  notAdmin: 'login.error.notAdmin',
  error: 'login.error.generic',
}

export function LoginPage({ onSignedIn, isSessionExpired = false }: Props) {
  const [status, setStatus] = useState<Status>('idle')
  const botUsername = (import.meta.env.VITE_PLATFORM_BOT_USERNAME ?? '').trim()

  async function handleAuth(payload: TelegramAuthPayload) {
    setStatus('loading')
    try {
      onSignedIn(await signInAdmin(payload))
    } catch (error) {
      if (error instanceof AuthRejectedError) setStatus('rejected')
      else if (error instanceof NotAdminError) setStatus('notAdmin')
      else setStatus('error')
    }
  }

  return (
    <Center role="main" aria-label={t('login.title')} axis="both" padding={6} minHeight="100%">
      <Card padding={8} width="100%" maxWidth="28rem">
        <VStack gap={4} hAlign="stretch">
          <VStack gap={1} hAlign="center">
            <Heading level={2} accessibilityLevel={1}>
              {t('login.title')}
            </Heading>
            <Text type="body" color="secondary" size="sm">
              {t('login.subtitle')}
            </Text>
          </VStack>

          {isSessionExpired && status === 'idle' && (
            <Banner status="warning" title={t('login.error.expired')} container="card" />
          )}

          {status !== 'idle' && status !== 'loading' && (
            <Banner status="error" title={t(ERROR_KEYS[status])} container="card" />
          )}

          {botUsername === '' ? (
            <Banner status="warning" title={t('login.error.config')} container="card" />
          ) : status === 'loading' ? (
            <Center axis="both">
              <Spinner label={t('login.loading')} aria-label={t('login.loading')} />
            </Center>
          ) : (
            <TelegramLoginButton botUsername={botUsername} onAuth={handleAuth} />
          )}

          <LanguageSwitcher />
        </VStack>
      </Card>
    </Center>
  )
}

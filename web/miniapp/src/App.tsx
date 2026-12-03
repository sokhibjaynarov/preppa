import { useAuth } from './auth/useAuth.ts'
import type { AuthErrorReason } from './auth/useAuth.ts'
import { t } from './i18n/index.ts'
import type { MessageKey } from './i18n/index.ts'

const errorKeys: Record<AuthErrorReason, MessageKey> = {
  'no-bot': 'noBot',
  'outside-telegram': 'outsideTelegram',
  rejected: 'rejected',
  network: 'network',
}

export function App() {
  const auth = useAuth()

  return (
    <main className="app">
      <h1>Oshpazim</h1>
      {auth.status === 'loading' && <p role="status">{t('loading')}</p>}
      {auth.status === 'error' && <p role="alert">{t(errorKeys[auth.reason])}</p>}
      {auth.status === 'ready' && (
        <p>
          {t('ready', {
            roles: auth.session.roles
              .map((role) => t(role === 'cook' ? 'roleCook' : 'roleCustomer'))
              .join(', '),
          })}
        </p>
      )}
    </main>
  )
}

import { currentLanguage, t } from '../i18n/index.ts'
import { openExternalLink } from '../telegram/sdk.ts'
import { buttonClass } from '../ui/helpers.ts'
import { Alert } from '../ui/ui.tsx'
import { customerErrorText } from './text.ts'

/** A failed call in the customer's words, with an optional retry. */
export function CustomerError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  if (!error) return null
  return <Alert text={customerErrorText(error)} onRetry={onRetry} />
}

/** A read that failed with nothing on the screen yet. With data the screen stays, and `StaleNote` says it is not fresh. */
export function LoadError({ query }: { query: { data: unknown; error: unknown; refetch: () => unknown } }) {
  if (query.data !== undefined) return null
  return <CustomerError error={query.error} onRetry={() => void query.refetch()} />
}

/**
 * "Maxfiylik siyosati": the landing's page in the language of the app, opened outside the Mini App. Its address is built in
 * only where the landing publishes the page (deploy/caddy/Dockerfile); without it there is no link.
 */
export function PrivacyPolicy() {
  const page = import.meta.env.VITE_PRIVACY_URL
  if (!page) return null
  const language = currentLanguage()
  const url = language === 'uz' ? page : new URL(`/${language}/privacy/`, page).href
  return (
    <p>
      <a
        className={buttonClass('link')}
        href={url}
        target="_blank"
        rel="noreferrer"
        onClick={(event) => {
          event.preventDefault()
          openExternalLink(url)
        }}
      >
        {t('privacyPolicy')}
      </a>
    </p>
  )
}

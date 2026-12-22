import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { courierToken } from './courier/route.ts'
import { ErrorBoundary } from './errors/ErrorBoundary.tsx'
import { watchChunks } from './errors/chunks.ts'
import { reportError, setErrorRoute, watchErrors } from './errors/report.ts'
import { syncDocumentLanguage } from './i18n/index.ts'
import { Root } from './Root.tsx'
import { watchAppFocus } from './telegram/focus.ts'
import { startTelegram } from './telegram/sdk.ts'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Root element #root is missing from index.html')
}

const courier = courierToken(window.location) !== null
watchErrors(courier ? 'courier' : 'miniapp')
if (courier) setErrorRoute('/c/:token')
watchChunks()

// The app works without any of these (in a browser there is no Telegram at all): a failing one never leaves a blank page.
for (const start of [startTelegram, syncDocumentLanguage, watchAppFocus]) {
  try {
    start()
  } catch (error) {
    reportError('error', error)
  }
}

createRoot(root).render(
  <StrictMode>
    <ErrorBoundary level="app">
      <Root location={window.location} />
    </ErrorBoundary>
  </StrictMode>,
)

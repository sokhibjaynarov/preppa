import '@astryxdesign/core/reset.css'
import '@astryxdesign/core/astryx.css'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App.tsx'
import { ErrorBoundary } from './errors/ErrorBoundary.tsx'
import { installGlobalHandlers } from './errors/globalHandlers.ts'
import { RootFallback } from './errors/RootFallback.tsx'
import { loadAstryxMessages, uzbekAstryxMessages } from './i18n/astryxMessages.ts'
import './index.css'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Root element #root is missing from index.html')
}

installGlobalHandlers()

// A catalog that does not load must not leave a blank page: the panel starts with the Uzbek one.
void loadAstryxMessages()
  .catch(() => uzbekAstryxMessages)
  .then((astryxMessages) => {
    createRoot(root).render(
      <StrictMode>
        <ErrorBoundary fallback={<RootFallback />}>
          <App astryxMessages={astryxMessages} />
        </ErrorBoundary>
      </StrictMode>,
    )
  })

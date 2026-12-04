import '@astryxdesign/core/reset.css'
import '@astryxdesign/core/astryx.css'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App.tsx'
import { loadAstryxMessages } from './i18n/astryxMessages.ts'
import './index.css'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Root element #root is missing from index.html')
}

void loadAstryxMessages().then((astryxMessages) => {
  createRoot(root).render(
    <StrictMode>
      <App astryxMessages={astryxMessages} />
    </StrictMode>,
  )
})

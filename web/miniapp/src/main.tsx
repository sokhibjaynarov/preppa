import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import { Root } from './Root.tsx'
import { watchAppFocus } from './telegram/focus.ts'
import { startTelegram } from './telegram/sdk.ts'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Root element #root is missing from index.html')
}

startTelegram()
watchAppFocus()

createRoot(root).render(
  <StrictMode>
    <Root location={window.location} />
  </StrictMode>,
)

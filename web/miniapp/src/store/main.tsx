import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createQueryClient } from '../api/queryClient.ts'
import './store.css'
import { startLanguage } from './language.ts'
import { StoreApp } from './StoreApp.tsx'

const root = document.getElementById('root')!
const first = { name: root.querySelector('h1')?.textContent ?? '', about: root.querySelector('p')?.textContent ?? '' }

startLanguage()
createRoot(root).render(
  <StrictMode>
    <StoreApp client={createQueryClient()} first={first} />
  </StrictMode>,
)

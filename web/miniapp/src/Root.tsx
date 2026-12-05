import { Suspense, lazy } from 'react'
import { App } from './App.tsx'
import { AuthProvider } from './auth/AuthProvider.tsx'
import { courierToken } from './courier/route.ts'
import { Loading } from './ui/ui.tsx'

// Step 13: the courier's page is its own chunk; the Telegram app never downloads it, and it never signs in.
const CourierApp = lazy(() => import('./courier/CourierApp.tsx').then((module) => ({ default: module.CourierApp })))

export function Root({ location }: { location: { pathname: string; search: string } }) {
  const token = courierToken(location)
  if (token) {
    return (
      <Suspense fallback={<Loading />}>
        <CourierApp token={token} />
      </Suspense>
    )
  }

  return (
    <AuthProvider>
      <App />
    </AuthProvider>
  )
}

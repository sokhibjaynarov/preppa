import { QueryClientProvider } from '@tanstack/react-query'
import type { QueryClient } from '@tanstack/react-query'
import { Component, useEffect, useLayoutEffect, useState } from 'react'
import type { ReactNode } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { ApiError } from '../api/client.ts'
import type { Language } from '../i18n/index.ts'
import { forgetOtherDays } from './cart.ts'
import { CartPage } from './CartPage.tsx'
import { DishPage, MissingPage } from './DishPage.tsx'
import { countVisit } from './events.ts'
import { HomePage } from './HomePage.tsx'
import { chooseLanguage } from './language.ts'
import { LoadFailed } from './parts.tsx'
import { useDishes, useStore } from './queries.ts'
import { keptScroll, readRoute, usePath } from './routes.ts'
import { s } from './texts.ts'

/** What the server wrote into the page: it stays on the screen until the answers come. */
export type FirstPaint = { name: string; about: string }

function Page({ store, path, onLanguage }: { store: Api.StoreResponse; path: string; onLanguage: (language: Language) => void }) {
  const route = readRoute(path)
  const dishes = useDishes()
  const dish = route.name === 'dish' ? dishes.data?.find((candidate) => candidate.id === route.id) : undefined
  const title = dish ? `${dish.name} | ${store.name}` : s('pageTitle', { name: store.name })
  useEffect(() => {
    document.title = title
  }, [title])
  useEffect(() => countVisit(store.today), [store.today])
  useEffect(() => forgetOtherDays(store.days), [store.days])
  useLayoutEffect(() => {
    // In braces: new browsers answer scrollTo with a promise, and React would take it for this effect's clean-up.
    window.scrollTo(0, keptScroll())
  }, [path])

  if (route.name === 'dish') return <DishPage key={route.id} store={store} id={route.id} />
  if (route.name === 'cart') return <CartPage store={store} />
  return route.name === 'home' ? <HomePage store={store} onLanguage={onLanguage} /> : <MissingPage store={store} />
}

function Site({ first }: { first: FirstPaint }) {
  const path = usePath()
  const store = useStore()
  // The texts are read while rendering: a new language renders everything again.
  const [, setLanguage] = useState<Language | null>(null)

  // Turned off or paused while the page was open: what is on the screen is no longer the cook's word.
  const closed = store.error instanceof ApiError && (store.error.status === 404 || store.error.status === 503)
  if (store.data && !closed) {
    return (
      <Page
        store={store.data}
        path={path}
        onLanguage={(language) => {
          chooseLanguage(language)
          setLanguage(language)
        }}
      />
    )
  }
  return (
    <>
      <header className="store-head">
        <h1 className="store-name">{first.name}</h1>
        <p>{first.about}</p>
      </header>
      {store.error && (
        <main className="mx-auto max-w-250 px-5">
          <LoadFailed error={store.error} onRetry={() => void store.refetch()} />
        </main>
      )}
    </>
  )
}

/** A mistake in the page's own code never leaves a blank page. */
class Boundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <main className="px-5">
        <LoadFailed error={null} onRetry={() => window.location.reload()} />
      </main>
    )
  }
}

export function StoreApp({ client, first }: { client: QueryClient; first: FirstPaint }) {
  return (
    <Boundary>
      <QueryClientProvider client={client}>
        <Site first={first} />
      </QueryClientProvider>
    </Boundary>
  )
}

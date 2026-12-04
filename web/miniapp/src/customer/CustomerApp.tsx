import { Suspense, lazy, useEffect, useMemo, useState } from 'react'
import type { ApiClient } from '../api/client.ts'
import { currentLanguage, setLanguage, t } from '../i18n/index.ts'
import type { Language, MessageKey } from '../i18n/index.ts'
import { useBackButton } from '../telegram/sdk.ts'
import { Button, Loading } from '../ui/ui.tsx'
import { useCartStore } from './cart.ts'
import type { CustomerLaunch } from './launch.ts'
import { useMe } from './queries.ts'
import { CustomerNavigationContext, CustomerSessionContext, customerTabOf, customerTabs, useCustomerSession } from './routes.ts'
import type { CustomerNavigation, CustomerRoute, CustomerSession, CustomerTab } from './routes.ts'
import { MenuScreen } from './screens/MenuScreen.tsx'

// The menu is the first paint; the rest loads when opened.
const CartScreen = lazy(() => import('./screens/CartScreen.tsx').then((module) => ({ default: module.CartScreen })))
const OnboardingScreen = lazy(() => import('./screens/OnboardingScreen.tsx').then((module) => ({ default: module.OnboardingScreen })))
const OrderScreen = lazy(() => import('./screens/OrderScreen.tsx').then((module) => ({ default: module.OrderScreen })))
const HistoryScreen = lazy(() => import('./screens/HistoryScreen.tsx').then((module) => ({ default: module.HistoryScreen })))
const ProfileScreen = lazy(() => import('./screens/ProfileScreen.tsx').then((module) => ({ default: module.ProfileScreen })))

const tabLabels: Record<CustomerTab, MessageKey> = { menu: 'custTabMenu', orders: 'custTabOrders', profile: 'custTabProfile' }

function screenFor(route: CustomerRoute) {
  switch (route.name) {
    case 'menu':
      return <MenuScreen key={`${route.menuId ?? 'today'}-${route.editOrderId ?? ''}`} menuId={route.menuId ?? null} editOrderId={route.editOrderId} notice={route.notice} />
    case 'onboarding':
      return <OnboardingScreen menuId={route.menuId} />
    case 'cart':
      return <CartScreen menuId={route.menuId} />
    case 'order':
      return <OrderScreen key={route.id} id={route.id} notice={route.notice} />
    case 'orders':
      return <HistoryScreen />
    case 'profile':
      return <ProfileScreen />
  }
}

/** "Sarlavhada oshpazning rasmi va nomi turadi" (SPEC "Mini App"). */
function CookHeader() {
  const me = useMe()
  const { preview } = useCustomerSession()
  if (!me.data) return null
  const { cook } = me.data
  return (
    <header className="cook-header">
      {cook.photoUrl ? (
        <img src={cook.photoUrl} alt="" width={40} height={40} decoding="async" />
      ) : (
        <span className="cook-avatar" aria-hidden="true">{cook.name.slice(0, 1)}</span>
      )}
      <strong>{cook.name}</strong>
      {preview && <span className="badge">{t('custPreviewBadge')}</span>}
    </header>
  )
}

/** Picks the display language from the server profile once it loads. */
function LanguageFromProfile({ onLanguage }: { onLanguage: (language: Language) => void }) {
  const me = useMe()
  const language = me.data?.user.language
  useEffect(() => {
    if (language) onLanguage(language)
  }, [language, onLanguage])
  return null
}

type Props = {
  api: ApiClient
  launch: CustomerLaunch
  botId: number | null
  /** The cook's read-only view of their own Mini App. */
  preview?: boolean
  onExitPreview?: () => void
}

/** The customer's Mini App (SPEC "Mijoz Mini App'i"): today's menu, cart and order, my orders and balance, profile. */
export function CustomerApp({ api, launch, botId, preview = false, onExitPreview }: Props) {
  const [stack, setStack] = useState<CustomerRoute[]>(() => [launch.page === 'orders' ? { name: 'orders' } : { name: 'menu', menuId: launch.menuId }])
  const [language, setLanguageState] = useState<Language>(() => currentLanguage())
  const carts = useCartStore(botId)
  const route = stack[stack.length - 1]!

  const navigation = useMemo<CustomerNavigation>(
    () => ({
      route,
      push: (next) => setStack((current) => [...current, next]),
      replace: (next) => setStack((current) => [...current.slice(0, -1), next]),
      back: () => setStack((current) => (current.length > 1 ? current.slice(0, -1) : current)),
      tab: (tab) => setStack([tab === 'menu' ? { name: 'menu', menuId: launch.menuId } : { name: tab }]),
    }),
    [route, launch.menuId],
  )

  const session = useMemo<CustomerSession>(
    () => ({
      api,
      launch,
      preview,
      carts,
      changeLanguage: (next) => {
        setLanguage(next)
        setLanguageState(next)
      },
    }),
    [api, launch, preview, carts],
  )

  useBackButton(stack.length > 1 ? navigation.back : null)
  const current = customerTabOf(route)

  return (
    <CustomerSessionContext value={session}>
      <CustomerNavigationContext value={navigation}>
        <LanguageFromProfile onLanguage={session.changeLanguage} />
        {/* `lang` re-renders the tree when the language changes: t() reads it at render time. */}
        <div className="customer" lang={language} key={language}>
          {preview && (
            <div className="preview-banner" role="note">
              <span>{t('custPreviewNote')}</span>
              {onExitPreview && <Button variant="link" onClick={onExitPreview}>{t('custPreviewExit')}</Button>}
            </div>
          )}
          <CookHeader />
          <main className="cook">
            <Suspense fallback={<Loading />}>{screenFor(route)}</Suspense>
          </main>
          <nav className="tabbar tabbar-3" aria-label={t('custNavLabel')}>
            {customerTabs.map((tab) => (
              <button key={tab} type="button" aria-current={tab === current ? 'page' : undefined} onClick={() => navigation.tab(tab)}>
                {t(tabLabels[tab])}
              </button>
            ))}
          </nav>
        </div>
      </CustomerNavigationContext>
    </CustomerSessionContext>
  )
}

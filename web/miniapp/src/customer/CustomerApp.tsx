import { Suspense, lazy, useEffect, useMemo, useState } from 'react'
import type { ApiClient } from '../api/client.ts'
import { ErrorBoundary } from '../errors/ErrorBoundary.tsx'
import { currentLanguage, setLanguage, t } from '../i18n/index.ts'
import type { Language, MessageKey } from '../i18n/index.ts'
import { useBackButton } from '../telegram/sdk.ts'
import { StatusPill } from '../ui/display.tsx'
import type { IconName } from '../ui/Icon.tsx'
import { Photo } from '../ui/Photo.tsx'
import { StaleNote } from '../ui/StaleNote.tsx'
import { TabBar } from '../ui/TabBar.tsx'
import { ToastProvider } from '../ui/toast.tsx'
import { Button, Loading } from '../ui/ui.tsx'
import { useCartStore } from './cart.ts'
import type { CustomerLaunch } from './launch.ts'
import { peekDraft } from '../ui/formDraft.ts'
import { useMe } from './queries.ts'
import { CustomerNavigationContext, CustomerSessionContext, customerTabOf, customerTabs, useCustomerSession } from './routes.ts'
import type { CustomerNavigation, CustomerRoute, CustomerSession, CustomerTab } from './routes.ts'
import { MenuScreen } from './screens/MenuScreen.tsx'
import { WebCartScreen } from './screens/WebCartScreen.tsx'

// The menu is the first paint; the rest loads when opened.
const AllDishesScreen = lazy(() => import('./screens/AllDishesScreen.tsx').then((module) => ({ default: module.AllDishesScreen })))
const CartScreen = lazy(() => import('./screens/CartScreen.tsx').then((module) => ({ default: module.CartScreen })))
const OnboardingScreen = lazy(() => import('./screens/OnboardingScreen.tsx').then((module) => ({ default: module.OnboardingScreen })))
const OrderScreen = lazy(() => import('./screens/OrderScreen.tsx').then((module) => ({ default: module.OrderScreen })))
const HistoryScreen = lazy(() => import('./screens/HistoryScreen.tsx').then((module) => ({ default: module.HistoryScreen })))
const SetDetailScreen = lazy(() => import('./screens/SetDetailScreen.tsx').then((module) => ({ default: module.SetDetailScreen })))
const AddressFormScreen = lazy(() => import('./screens/AddressFormScreen.tsx').then((module) => ({ default: module.AddressFormScreen })))
const ProfileScreen = lazy(() => import('./screens/ProfileScreen.tsx').then((module) => ({ default: module.ProfileScreen })))

const tabLabels: Record<CustomerTab, MessageKey> = { menu: 'custTabMenu', orders: 'custTabOrders', profile: 'custTabProfile' }
const tabIcons: Record<CustomerTab, IconName> = { menu: 'dish', orders: 'receipt', profile: 'user' }

function screenFor(route: CustomerRoute) {
  switch (route.name) {
    case 'menu':
      return <MenuScreen menuId={route.menuId ?? null} editOrderId={route.editOrderId} notice={route.notice} notRepeated={route.notRepeated} webCart={route.webCart} />
    case 'web-cart':
      return <WebCartScreen token={route.token} />
    case 'onboarding':
      return <OnboardingScreen menuId={route.menuId} />
    case 'dishes':
      return <AllDishesScreen />
    case 'cart':
      return <CartScreen menuId={route.menuId} />
    case 'set':
      return <SetDetailScreen key={route.id} menuId={route.menuId} id={route.id} />
    case 'order':
      return <OrderScreen key={route.id} id={route.id} notice={route.notice} />
    case 'orders':
      return <HistoryScreen />
    case 'profile':
      return <ProfileScreen typed={route.typed} />
    case 'address-form':
      return <AddressFormScreen key={route.id ?? 'new'} id={route.id} menuId={route.menuId} />
  }
}

/** "Sarlavhada oshpazning rasmi va nomi turadi" (SPEC "Mini App"). */
function CookHeader() {
  const me = useMe()
  const { preview } = useCustomerSession()
  if (!me.data) return null
  const { cook } = me.data
  return (
    <header className="mx-auto flex max-w-160 items-center gap-3 px-4 pt-4">
      <Photo name={cook.name} url={cook.photoUrl} width={48} height={48} className="size-12 shrink-0 rounded-full text-xl" tile="bg-tg-button text-tg-button-text" lazy={false} />
      <strong className="min-w-0 flex-1 text-lg leading-tight font-bold">{cook.name}</strong>
      {preview && <StatusPill tone="warning">{t('custPreviewBadge')}</StatusPill>}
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
  onForgotten?: () => void
}

/** The customer's Mini App (SPEC "Mijoz Mini App'i"): today's menu, cart and order, my orders and balance, profile. */
export function CustomerApp({ api, launch, botId, preview = false, onExitPreview, onForgotten }: Props) {
  const [stack, setStack] = useState<CustomerRoute[]>(() =>
    launch.page === 'orders'
      ? [{ name: 'orders' }]
      : launch.page === 'location'
        ? [{ name: 'profile' }, { name: 'address-form', id: peekDraft('customer')?.addressId ?? undefined }]
        : launch.webCart && !preview
          ? [{ name: 'web-cart', token: launch.webCart }]
          : [{ name: 'menu', menuId: launch.menuId }],
  )
  const [language, setLanguageState] = useState<Language>(() => currentLanguage())
  const carts = useCartStore(botId)
  const route = stack[stack.length - 1]!

  const navigation = useMemo<CustomerNavigation>(
    () => ({
      route,
      push: (next) => setStack((current) => [...current, next]),
      replace: (next) => setStack((current) => [...current.slice(0, -1), next]),
      // Only while this screen is still on top: a save that ends after its form was left must not close another one.
      back: () => setStack((current) => (current.length > 1 && current[current.length - 1] === route ? current.slice(0, -1) : current)),
      // "Menyu" without a menu id: the current menus, never back to a closed one an old button opened.
      tab: (tab) => setStack([{ name: tab }]),
    }),
    [route],
  )

  const session = useMemo<CustomerSession>(
    () => ({
      api,
      launch,
      botId,
      preview,
      carts,
      changeLanguage: (next) => {
        setLanguage(next)
        setLanguageState(next)
      },
      onForgotten,
    }),
    [api, launch, botId, preview, carts, onForgotten],
  )

  useEffect(() => {
    window.scrollTo?.(0, 0)
  }, [stack.length, route.name])

  useBackButton(stack.length > 1 ? navigation.back : null)
  const current = customerTabOf(route)

  return (
    <CustomerSessionContext value={session}>
      <CustomerNavigationContext value={navigation}>
        <LanguageFromProfile onLanguage={session.changeLanguage} />
        {/* `lang` re-renders the tree when the language changes: t() reads it at render time. */}
        <ToastProvider>
        <div lang={language} key={language}>
          {preview && (
            <div className="flex flex-wrap items-center justify-between gap-x-2 gap-y-1 bg-warning/20 px-4 py-2 text-sm" role="note">
              <span>{t('custPreviewNote')}</span>
              {onExitPreview && <Button variant="link" onClick={onExitPreview}>{t('custPreviewExit')}</Button>}
            </div>
          )}
          <CookHeader />
          <main className="mx-auto max-w-160 px-4 pt-[calc(1rem+var(--app-top))] pb-[calc(88px+env(safe-area-inset-bottom))]">
            <ErrorBoundary level="screen" resetKey={route} route={`/customer/${route.name}`}>
              <Suspense fallback={<Loading />}>{screenFor(route)}</Suspense>
            </ErrorBoundary>
          </main>
          {route.name !== 'address-form' && (
            <TabBar
              label={t('custNavLabel')}
              tabs={customerTabs.map((tab) => ({ id: tab, label: t(tabLabels[tab]), icon: tabIcons[tab] }))}
              current={current}
              onSelect={navigation.tab}
            />
          )}
          <StaleNote overTabBar />
        </div>
        </ToastProvider>
      </CustomerNavigationContext>
    </CustomerSessionContext>
  )
}

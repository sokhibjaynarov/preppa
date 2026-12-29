import { Suspense, lazy, useCallback, useEffect, useMemo, useState } from 'react'
import type { ApiClient } from '../api/client.ts'
import { ErrorBoundary } from '../errors/ErrorBoundary.tsx'
import { currentLanguage, setLanguage, t } from '../i18n/index.ts'
import type { Language, MessageKey } from '../i18n/index.ts'
import { useBackButton } from '../telegram/sdk.ts'
import { Icon } from '../ui/Icon.tsx'
import type { IconName } from '../ui/Icon.tsx'
import { StaleNote } from '../ui/StaleNote.tsx'
import { TabBar } from '../ui/TabBar.tsx'
import { ToastProvider } from '../ui/toast.tsx'
import { Button, Loading } from '../ui/ui.tsx'
import { ImpersonationBanner } from './ImpersonationBanner.tsx'
import { useImpersonation } from './impersonation.ts'
import { useSettings } from './queries.ts'
import { ApiContext, CustomerPreviewContext, NavigationContext, isFormRoute, tabOf, tabs } from './routes.ts'
import type { CookRoute, Navigation, Tab } from './routes.ts'

// Screens load on demand: the first paint needs only the shell and the Today screen.
const TodayScreen = lazy(() => import('./screens/TodayScreen.tsx').then((module) => ({ default: module.TodayScreen })))
const MenusScreen = lazy(() => import('./screens/MenusScreen.tsx').then((module) => ({ default: module.MenusScreen })))
const MenuScreen = lazy(() => import('./screens/MenuScreen.tsx').then((module) => ({ default: module.MenuScreen })))
const MenuFormScreen = lazy(() => import('./screens/MenuFormScreen.tsx').then((module) => ({ default: module.MenuFormScreen })))
const OrdersScreen = lazy(() => import('./screens/OrdersScreen.tsx').then((module) => ({ default: module.OrdersScreen })))
const SummaryScreen = lazy(() => import('./screens/SummaryScreen.tsx').then((module) => ({ default: module.SummaryScreen })))
const CourierScreen = lazy(() => import('./screens/CourierScreen.tsx').then((module) => ({ default: module.CourierScreen })))
const OrderFormScreen = lazy(() => import('./screens/OrderFormScreen.tsx').then((module) => ({ default: module.OrderFormScreen })))
const ReceiptScreen = lazy(() => import('./screens/ReceiptScreen.tsx').then((module) => ({ default: module.ReceiptScreen })))
const DishesScreen = lazy(() => import('./screens/DishesScreen.tsx').then((module) => ({ default: module.DishesScreen })))
const DishScreen = lazy(() => import('./screens/DishScreen.tsx').then((module) => ({ default: module.DishScreen })))
const SetScreen = lazy(() => import('./screens/SetScreen.tsx').then((module) => ({ default: module.SetScreen })))
const BonusScreen = lazy(() => import('./screens/BonusScreen.tsx').then((module) => ({ default: module.BonusScreen })))
const MoreScreen = lazy(() => import('./screens/MoreScreen.tsx').then((module) => ({ default: module.MoreScreen })))
const AddressesScreen = lazy(() => import('./screens/AddressesScreen.tsx').then((module) => ({ default: module.AddressesScreen })))
const AddressScreen = lazy(() => import('./screens/AddressScreen.tsx').then((module) => ({ default: module.AddressScreen })))
const GroupsScreen = lazy(() => import('./screens/GroupsScreen.tsx').then((module) => ({ default: module.GroupsScreen })))
const GroupScreen = lazy(() => import('./screens/GroupScreen.tsx').then((module) => ({ default: module.GroupScreen })))
const CustomersScreen = lazy(() => import('./screens/CustomersScreen.tsx').then((module) => ({ default: module.CustomersScreen })))
const CustomerDebtScreen = lazy(() => import('./screens/CustomerDebtScreen.tsx').then((module) => ({ default: module.CustomerDebtScreen })))
const ReportsScreen = lazy(() => import('./screens/ReportsScreen.tsx').then((module) => ({ default: module.ReportsScreen })))
const DeliveryScreen = lazy(() => import('./screens/DeliveryScreen.tsx').then((module) => ({ default: module.DeliveryScreen })))
const SiteScreen = lazy(() => import('./screens/SiteScreen.tsx').then((module) => ({ default: module.SiteScreen })))
const SettingsScreen = lazy(() => import('./screens/SettingsScreen.tsx').then((module) => ({ default: module.SettingsScreen })))

const tabLabels: Record<Tab, MessageKey> = {
  today: 'tabToday',
  menus: 'tabMenus',
  orders: 'tabOrders',
  dishes: 'tabDishes',
  more: 'tabMore',
}

const tabIcons: Record<Tab, IconName> = { today: 'home', menus: 'calendar', orders: 'receipt', dishes: 'dish', more: 'more' }

function screenFor(route: CookRoute) {
  switch (route.name) {
    case 'today':
      return <TodayScreen />
    case 'menus':
      return <MenusScreen />
    case 'menu':
      return <MenuScreen id={route.id} groupIds={route.groupIds} />
    case 'menu-new':
      return <MenuFormScreen />
    case 'menu-edit':
      return <MenuFormScreen id={route.id} />
    case 'orders':
      return <OrdersScreen menuId={route.menuId} />
    case 'summary':
      return <SummaryScreen menuId={route.menuId} />
    case 'courier':
      return <CourierScreen menuId={route.menuId} />
    case 'order-new':
      return <OrderFormScreen menuId={route.menuId} />
    case 'order-edit':
      return <OrderFormScreen menuId={route.menuId} orderId={route.orderId} notice={route.notice} />
    case 'order-receipt':
      return <ReceiptScreen menuId={route.menuId} orderId={route.orderId} />
    case 'dishes':
      return <DishesScreen />
    case 'dish':
      return <DishScreen id={route.id} />
    case 'set':
      return <SetScreen id={route.id} />
    case 'bonus':
      return <BonusScreen id={route.id} />
    case 'more':
      return <MoreScreen />
    case 'addresses':
      return <AddressesScreen />
    case 'address':
      return <AddressScreen id={route.id} />
    case 'groups':
      return <GroupsScreen />
    case 'group':
      return <GroupScreen id={route.id} />
    case 'settings':
      return <SettingsScreen />
    case 'delivery':
      return <DeliveryScreen />
    case 'site':
      return <SiteScreen />
    case 'customers':
      return <CustomersScreen />
    case 'customer':
      return <CustomerDebtScreen id={route.id} />
    case 'reports':
      return <ReportsScreen />
  }
}

/**
 * The panel speaks the cook's saved language (settings), which wins over Telegram's `language_code`: English is only
 * ever a choice there (step 18). An admin acting as the cook reads it in the cook's language too, not in their own
 * Telegram's. Until the settings arrive, the default one.
 */
function CookLanguage({ onLanguage }: { onLanguage: (language: Language) => void }) {
  const language = useSettings().data?.language
  useEffect(() => {
    if (language) onLanguage(language)
  }, [language, onLanguage])
  return null
}

/**
 * The cook's panel (SPEC "Oshpaz paneli"): a tab bar and a stack of screens per tab. An admin acting as the cook
 * ("Oshpaz nomidan kirish") sees the same panel under a yellow banner, in a browser: an in-page back button stands in
 * for Telegram's.
 */
export function CookApp({
  api,
  initialRoute = { name: 'today' },
  onCustomerPreview,
}: {
  api: ApiClient
  /** One screen, or a stack (the last is shown; back goes down it). */
  initialRoute?: CookRoute | CookRoute[]
  onCustomerPreview?: () => void
}) {
  const [stack, setStack] = useState<CookRoute[]>(() => (Array.isArray(initialRoute) ? initialRoute : [initialRoute]))
  const route = stack[stack.length - 1]!

  const navigation = useMemo<Navigation>(() => {
    // `push`, `replace` and `back` work only while the screen they were taken from is still on top: a save that ends
    // after the cook has left its form says so (the toast) and moves no screen.
    const fromHere = (change: (current: CookRoute[]) => CookRoute[]) => setStack((current) => (current[current.length - 1] === route ? change(current) : current))
    return {
      route,
      push: (next) => fromHere((current) => [...current, next]),
      replace: (next) => fromHere((current) => [...current.slice(0, -1), next]),
      back: () => fromHere((current) => (current.length > 1 ? current.slice(0, -1) : current)),
      tab: (tab) => setStack([{ name: tab }]),
    }
  }, [route])

  // A new screen opens at its top: carrying over the scroll of the screen below put the title under Telegram's header.
  useEffect(() => {
    window.scrollTo?.(0, 0)
  }, [stack.length, route.name])

  const nativeBack = useBackButton(stack.length > 1 ? navigation.back : null)
  const current = tabOf(route)
  const impersonation = useImpersonation()
  const [language, setLanguageState] = useState<Language>(() => currentLanguage())
  const changeLanguage = useCallback((next: Language) => {
    setLanguage(next)
    setLanguageState(next)
  }, [])

  return (
    <ApiContext value={api}>
      <CustomerPreviewContext value={onCustomerPreview ?? null}>
      <NavigationContext value={navigation}>
        <CookLanguage onLanguage={changeLanguage} />
        {/* `key` re-renders the tree when the language changes: t() reads it at render time. */}
        <ToastProvider>
        <div lang={language} key={language}>
          {impersonation && <ImpersonationBanner impersonation={impersonation} />}
          <main className="mx-auto max-w-160 px-4 pt-[calc(1rem+var(--app-top))] pb-[calc(88px+env(safe-area-inset-bottom))]">
            {!nativeBack && stack.length > 1 && (
              <div className="mb-2">
                <Button variant="link" onClick={navigation.back}>
                  <Icon name="chevron" size={20} className="rotate-180" />
                  {t('back')}
                </Button>
              </div>
            )}
            <ErrorBoundary level="screen" resetKey={route} route={`/cook/${route.name}`}>
              <Suspense fallback={<Loading />}>{screenFor(route)}</Suspense>
            </ErrorBoundary>
          </main>
          {/* A failed background refresh: the screen keeps what it has, and this says so. */}
          <StaleNote overTabBar={!isFormRoute(route)} />
          {!isFormRoute(route) && (
            <TabBar
              label={t('navLabel')}
              tabs={tabs.map((tab) => ({ id: tab, label: t(tabLabels[tab]), icon: tabIcons[tab] }))}
              current={current}
              onSelect={navigation.tab}
            />
          )}
        </div>
        </ToastProvider>
      </NavigationContext>
      </CustomerPreviewContext>
    </ApiContext>
  )
}

import { lazy, Suspense } from 'react'
import { Outlet, Route, Routes } from 'react-router'
import { PageLoading } from './components/PageLoading.tsx'
import { AdminShell } from './shell/AdminShell.tsx'

const DashboardPage = lazy(() =>
  import('./pages/dashboard/DashboardPage.tsx').then((m) => ({ default: m.DashboardPage })),
)
const CooksPage = lazy(() => import('./pages/cooks/CooksPage.tsx').then((m) => ({ default: m.CooksPage })))
const CookPage = lazy(() => import('./pages/cook/CookPage.tsx').then((m) => ({ default: m.CookPage })))
const BillingPage = lazy(() => import('./pages/billing/BillingPage.tsx').then((m) => ({ default: m.BillingPage })))
const BroadcastsPage = lazy(() =>
  import('./pages/broadcasts/BroadcastsPage.tsx').then((m) => ({ default: m.BroadcastsPage })),
)
const SettingsPage = lazy(() => import('./pages/settings/SettingsPage.tsx').then((m) => ({ default: m.SettingsPage })))
const MonitoringPage = lazy(() =>
  import('./pages/monitoring/MonitoringPage.tsx').then((m) => ({ default: m.MonitoringPage })),
)
const AuditPage = lazy(() => import('./pages/audit/AuditPage.tsx').then((m) => ({ default: m.AuditPage })))
const OrdersPage = lazy(() => import('./pages/orders/OrdersPage.tsx').then((m) => ({ default: m.OrdersPage })))
const NotFoundPage = lazy(() =>
  import('./pages/NotFoundPage.tsx').then((m) => ({ default: m.NotFoundPage })),
)

export function AppRoutes() {
  return (
    <Routes>
      <Route
        element={
          <AdminShell>
            <Suspense fallback={<PageLoading />}>
              <Outlet />
            </Suspense>
          </AdminShell>
        }
      >
        <Route index element={<DashboardPage />} />
        <Route path="cooks" element={<CooksPage />} />
        <Route path="cooks/:id" element={<CookPage />} />
        <Route path="billing" element={<BillingPage />} />
        <Route path="broadcasts" element={<BroadcastsPage />} />
        <Route path="monitoring" element={<MonitoringPage />} />
        <Route path="orders" element={<OrdersPage />} />
        <Route path="audit" element={<AuditPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="*"element={<NotFoundPage />} />
      </Route>
    </Routes>
  )
}

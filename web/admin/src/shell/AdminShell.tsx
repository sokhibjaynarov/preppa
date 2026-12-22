import { AppShell } from '@astryxdesign/core/AppShell'
import { SideNav, SideNavHeading, SideNavItem, SideNavSection } from '@astryxdesign/core/SideNav'
import type { ReactNode } from 'react'
import { useLocation } from 'react-router'
import { useAdminSession, useSignOut } from '../auth/adminSessionContext.ts'
import { ErrorBoundary } from '../errors/ErrorBoundary.tsx'
import { PageFallback } from '../errors/PageFallback.tsx'
import { t } from '../i18n/index.ts'
import { HangfireNavItem } from './HangfireNavItem.tsx'
import { LanguageSwitcher } from './LanguageSwitcher.tsx'

export function AdminShell({ children }: { children: ReactNode }) {
  const { pathname } = useLocation()
  const session = useAdminSession()
  const signOut = useSignOut()
  const isOwner = session.role === 'owner'

  return (
    <AppShell
      contentPadding={0}
      sideNav={
        <SideNav
          header={
            <SideNavHeading
              heading={t('app.title')}
              headingHref="/"
              subheading={t(isOwner ? 'role.owner' : 'role.support')}
            />
          }
          topContent={<LanguageSwitcher />}
          footer={
            <SideNavSection title={t('nav.signOut')} isHeaderHidden>
              <SideNavItem label={t('nav.signOut')} onClick={() => signOut()} />
            </SideNavSection>
          }
        >
          <SideNavSection title={t('nav.label')} isHeaderHidden>
            <SideNavItem label={t('nav.dashboard')} href="/" isSelected={pathname === '/'} />
            <SideNavItem
              label={t('nav.cooks')}
              href="/cooks"
              isSelected={pathname === '/cooks' || pathname.startsWith('/cooks/')}
            />
            <SideNavItem label={t('nav.orders')} href="/orders" isSelected={pathname === '/orders'} />
            {isOwner && (
              <SideNavItem label={t('nav.billing')} href="/billing" isSelected={pathname === '/billing'} />
            )}
            {isOwner && (
              <SideNavItem label={t('nav.broadcasts')} href="/broadcasts" isSelected={pathname === '/broadcasts'} />
            )}
            <SideNavItem label={t('nav.monitoring')} href="/monitoring" isSelected={pathname === '/monitoring'} />
            <SideNavItem label={t('nav.audit')} href="/audit" isSelected={pathname === '/audit'} />
            {isOwner && (
              <SideNavItem label={t('nav.settings')} href="/settings" isSelected={pathname === '/settings'} />
            )}
            {isOwner && <HangfireNavItem />}
          </SideNavSection>
        </SideNav>
      }
    >
      {/* Keyed by path: moving to another page clears a page's error. */}
      <ErrorBoundary key={pathname} fallback={<PageFallback />}>
        {children}
      </ErrorBoundary>
    </AppShell>
  )
}

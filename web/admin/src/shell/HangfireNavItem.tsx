import { SideNavItem } from '@astryxdesign/core/SideNav'
import { useToast } from '@astryxdesign/core/Toast'
import { useState } from 'react'
import { useOpenHangfire } from '../api/hangfire.ts'
import { t } from '../i18n/index.ts'

/** Owner only: opens the Hangfire dashboard in a new tab. */
export function HangfireNavItem() {
  const openHangfire = useOpenHangfire()
  const showToast = useToast()
  const [isOpening, setIsOpening] = useState(false)

  async function handleClick() {
    if (isOpening) return
    setIsOpening(true)
    try {
      await openHangfire()
    } catch {
      showToast({ body: t('nav.hangfireError'), type: 'error', uniqueID: 'hangfire-error' })
    } finally {
      setIsOpening(false)
    }
  }

  return <SideNavItem label={t('nav.hangfire')} icon="externalLink" onClick={() => void handleClick()} />
}

import type { Activity, CookStatus, MenuStatus } from '../api/types.ts'
import { t } from './index.ts'

export type StatusBadgeVariant = 'success' | 'info' | 'warning' | 'error' | 'neutral'

export function cookStatusLabel(status: CookStatus): string {
  return t(`status.${status}`)
}

export function cookStatusVariant(status: CookStatus): StatusBadgeVariant {
  switch (status) {
    case 'active':
      return 'success'
    case 'trial':
      return 'info'
    case 'past_due':
      return 'warning'
    case 'suspended':
      return 'error'
    case 'churned':
      return 'neutral'
  }
}

export function menuStatusLabel(status: MenuStatus): string {
  return t(`menuStatus.${status}`)
}

export function activityLabel(activity: Activity): string {
  return t(`activity.${activity}`)
}

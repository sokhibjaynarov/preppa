import { List, RowButton } from '../../ui/list.tsx'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { Screen } from '../../ui/ui.tsx'
import { useContext } from 'react'
import { useImpersonation } from '../impersonation.ts'
import type { CookRoute } from '../routes.ts'
import { CustomerPreviewContext, useNavigation } from '../routes.ts'

const links: { label: MessageKey; route: CookRoute }[] = [
  { label: 'customersTitle', route: { name: 'customers' } },
  { label: 'reportsTitle', route: { name: 'reports' } },
  { label: 'addressesTitle', route: { name: 'addresses' } },
  { label: 'bonusRulesTitle', route: { name: 'bonus-rules' } },
  { label: 'groupsNav', route: { name: 'groups' } },
  { label: 'settingsTitle', route: { name: 'settings' } },
]

export function MoreScreen() {
  const navigation = useNavigation()
  // An admin acting as the cook gets no "Mijoz ko'rinishi" (the server refuses its session, 403 impersonation_not_allowed).
  const impersonating = useImpersonation() !== null
  const preview = useContext(CustomerPreviewContext)
  const openCustomerView = impersonating ? null : preview
  return (
    <Screen title={t('moreTitle')}>
      <List>
        {links.map((link) => (
          <RowButton key={link.label} title={t(link.label)} onClick={() => navigation.push(link.route)} />
        ))}
        {openCustomerView && <RowButton title={t('customerView')} onClick={openCustomerView} />}
      </List>
      {openCustomerView && <p className="mb-2 text-sm text-tg-hint">{t('customerViewHint')}</p>}
    </Screen>
  )
}

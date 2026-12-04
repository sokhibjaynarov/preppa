import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { Screen } from '../../ui/ui.tsx'
import type { CookRoute } from '../routes.ts'
import { useNavigation } from '../routes.ts'

const links: { label: MessageKey; route: CookRoute }[] = [
  { label: 'officesTitle', route: { name: 'offices' } },
  { label: 'bonusRulesTitle', route: { name: 'bonus-rules' } },
  { label: 'groupsNav', route: { name: 'groups' } },
  { label: 'settingsTitle', route: { name: 'settings' } },
]

export function MoreScreen() {
  const navigation = useNavigation()
  return (
    <Screen title={t('moreTitle')}>
      <ul className="list">
        {links.map((link) => (
          <li key={link.label}>
            <button type="button" className="row-button" onClick={() => navigation.push(link.route)}>
              <span>{t(link.label)}</span>
              <span aria-hidden="true">›</span>
            </button>
          </li>
        ))}
      </ul>
    </Screen>
  )
}

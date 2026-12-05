import { buttonClass, listClass, rowButtonClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useGroupLink, useGroups } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/**
 * Guruhlar: the "add the bot to a group" link (startgroup=g_<token>) and the linked groups. A group appears here
 * within a minute of the bot being added (SPEC acceptance, step 4).
 */
export function GroupsScreen() {
  const navigation = useNavigation()
  const groups = useGroups()
  const link = useGroupLink()

  return (
    <Screen title={t('groupsNav')}>
      <Section>
        {link.data && (
          <a className={buttonClass('primary', true)} href={link.data.link} target="_blank" rel="noreferrer">
            {t('groupLink')}
          </a>
        )}
        <ErrorText error={link.error} />
      </Section>
      {groups.isPending && <Loading />}
      <ErrorText error={groups.error} onRetry={() => void groups.refetch()} />
      {groups.data && groups.data.length === 0 && <Empty text={t('noGroups')} />}
      <ul className={listClass}>
        {groups.data?.map((group) => (
          <li key={group.id}>
            <button type="button" className={rowButtonClass} onClick={() => navigation.push({ name: 'group', id: group.id })}>
              {group.title}
            </button>
            <small className="text-[13px] text-tg-hint">{group.linked ? t(`lang_${group.language}`) : t('botRemoved')}</small>
          </li>
        ))}
      </ul>
    </Screen>
  )
}

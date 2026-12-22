import { buttonClass, listClass, rowButtonClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useImpersonation } from '../impersonation.ts'
import { useGroupLink, useGroups } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/**
 * Guruhlar: the "add the bot to a group" link (startgroup=g_<token>) and the linked groups. A group appears here
 * within a minute of the bot being added (SPEC acceptance, step 4). An admin acting as the cook gets no link (it would
 * link any group to the cook; 403 impersonation_not_allowed), so it is not even asked for.
 */
export function GroupsScreen() {
  const navigation = useNavigation()
  const groups = useGroups()
  const impersonating = useImpersonation() !== null
  const link = useGroupLink(!impersonating)

  return (
    <Screen title={t('groupsNav')}>
      {!impersonating && (
        <Section>
          {/* The button's place is kept until the link arrives, or the groups below would move. */}
          {link.isPending && (
            <Button variant="primary" block disabled>
              {t('groupLink')}
            </Button>
          )}
          {link.data && (
            <a className={buttonClass('primary', true)} href={link.data.link} target="_blank" rel="noreferrer">
              {t('groupLink')}
            </a>
          )}
          <ErrorText error={link.error} />
        </Section>
      )}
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

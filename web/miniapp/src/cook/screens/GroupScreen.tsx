import { useState } from 'react'
import type { Group, Language } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Check, ErrorText, Loading, Screen, Section, Select } from '../../ui/ui.tsx'
import { keys, useGroups, useOffices, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

function GroupForm({ group }: { group: Group }) {
  const api = useApi()
  const navigation = useNavigation()
  const offices = useOffices()
  const [language, setLanguage] = useState<Language>(group.language)
  const [officeIds, setOfficeIds] = useState<number[]>(group.officeIds)
  const save = useSave(
    () => api.put<Group>(`/api/cook/groups/${group.id}`, { language, officeIds }),
    [keys.groups],
    () => navigation.back(),
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })

  return (
    <>
      <Section>
        <Select
          label={t('groupLanguage')}
          value={language}
          onChange={(event) => setLanguage(event.target.value as Language)}
          options={[
            { value: 'uz', label: t('lang_uz') },
            { value: 'ru', label: t('lang_ru') },
          ]}
        />
      </Section>
      <Section title={t('groupOffices')}>
        <p className="mb-2 text-sm text-tg-hint">{t('groupOfficesHint')}</p>
        {offices.isPending && <Loading />}
        {offices.data?.map((office) => (
          <Check
            key={office.id}
            label={office.name}
            checked={officeIds.includes(office.id)}
            onChange={(checked) => setOfficeIds(checked ? [...officeIds, office.id] : officeIds.filter((id) => id !== office.id))}
          />
        ))}
      </Section>
      <ErrorText error={save.error} />
      {!native && (
        <Button variant="primary" onClick={() => save.mutate(undefined)} busy={save.isPending}>
          {t('save')}
        </Button>
      )}
    </>
  )
}

/** One group: the language of its menu posts and the offices whose bonus progress it shows (only theirs). */
export function GroupScreen({ id }: { id: number }) {
  const groups = useGroups()
  const group = groups.data?.find((candidate) => candidate.id === id)
  return (
    <Screen title={group?.title ?? t('groupsNav')}>
      {groups.isPending && <Loading />}
      <ErrorText error={groups.error} />
      {group && <GroupForm group={group} />}
    </Screen>
  )
}

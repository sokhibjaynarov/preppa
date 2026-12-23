import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { Address, Group, Language } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { readFailed } from '../../ui/helpers.ts'
import { SaveBar, Check, ErrorText, FieldProblem, LoadError, Loading, Screen, Section, Select } from '../../ui/ui.tsx'
import { keys, useGroups, useAddresses, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

function GroupForm({ group, addresses }: { group: Group; addresses: Address[] }) {
  const api = useApi()
  const client = useQueryClient()
  const navigation = useNavigation()
  const [language, setLanguage] = useState<Language>(group.language)
  const [addressIds, setAddressIds] = useState<number[]>(group.addressIds)
  // The answer goes into the cache at once, not after the reload: a form opened again meanwhile must not show (and
  // then save back) the old values.
  const put = async () => {
    const saved = await api.put<Group>(`/api/cook/groups/${group.id}`, { language, addressIds } satisfies Api.GroupSettingsRequest)
    client.setQueryData<Group[]>(keys.groups, (groups) => groups?.map((other) => (other.id === saved.id ? saved : other)))
    return saved
  }
  const save = useSave(
    put,
    [keys.groups],
    () => navigation.back(),
    { done: 'saved' },
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })

  const refused = fieldRefusal(save.error)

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
            { value: 'en', label: t('lang_en') },
          ]}
        />
      </Section>
      <Section title={t('groupAddresses')}>
        <p className="mb-2 text-sm text-tg-hint">{t('groupAddressesHint')}</p>
        {addresses.map((address) => (
          <Check
            key={address.id}
            label={address.name}
            checked={addressIds.includes(address.id)}
            onChange={(checked) => setAddressIds(checked ? [...addressIds, address.id] : addressIds.filter((id) => id !== address.id))}
          />
        ))}
      </Section>
      <FieldProblem text={refused('addressIds') ?? refused('language')} />
      <ErrorText error={save.error} />
      {!native && (
        <SaveBar onClick={() => save.mutate(undefined)} busy={save.isPending}>
          {t('save')}
        </SaveBar>
      )}
    </>
  )
}

/** One group: the language of its menu posts and the addresses its customers pick from (only theirs). */
export function GroupScreen({ id }: { id: number }) {
  const groups = useGroups()
  const addresses = useAddresses()
  const group = groups.data?.find((candidate) => candidate.id === id)
  return (
    <Screen title={group?.title ?? t('groupsNav')}>
      {!(groups.data && addresses.data) && ![groups, addresses].some(readFailed) && <Loading />}
      <LoadError query={[groups, addresses]} />
      {group && addresses.data && <GroupForm group={group} addresses={addresses.data} />}
    </Screen>
  )
}

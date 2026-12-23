import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import { ApiError } from '../../api/client.ts'
import type { Bonus } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { SaveBar, Button, ErrorText, Field, LoadError, Loading, PhotoPicker, Screen, Section } from '../../ui/ui.tsx'
import { keys, useBonus, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const nameCodes = ['bonus_exists', 'bonus_archived_exists', 'bonus_limit'] as const

/** The message under the name for a refused save (a taken name, the 30 limit); null for anything else. */
function nameError(error: unknown): string | null {
  if (!(error instanceof ApiError)) return null
  if (error.code && (nameCodes as readonly string[]).includes(error.code)) return t(`code_${error.code}` as MessageKey)
  return fieldRefusal(error, { name: t('fieldLength', { max: '30' }) })('name') ?? null
}

function BonusForm({ bonus }: { bonus?: Bonus }) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
  const [name, setName] = useState(bonus?.name ?? '')

  // A new bonus has no id yet: the picked photo (optional) waits and goes up right after the save, like a dish's.
  const [pending, setPending] = useState<File | null>(null)
  const preview = useMemo(() => (pending && typeof URL.createObjectURL === 'function' ? URL.createObjectURL(pending) : null), [pending])
  useEffect(() => () => {
    if (preview) URL.revokeObjectURL(preview)
  }, [preview])

  const save = useSave(
    async () => {
      const input = { name: name.trim() } satisfies Api.BonusRequest
      const saved = bonus ? await api.put<Bonus>(`/api/cook/bonuses/${bonus.id}`, input) : await api.post<Bonus>('/api/cook/bonuses', input)
      if (bonus || !pending) return { saved, photoFailed: false }
      try {
        return { saved: await api.upload<Bonus>(`/api/cook/bonuses/${saved.id}/photo`, pending), photoFailed: false }
      } catch {
        return { saved, photoFailed: true }
      }
    },
    [['bonuses']],
    ({ saved }) => {
      client.setQueryData(keys.bonus(saved.id), saved)
      navigation.back()
    },
    { done: (result) => (result.photoFailed ? 'bonusSavedNoPhoto' : 'bonusSaved') },
  )
  const archive = useSave(
    (archived: boolean) => api.post<Bonus>(`/api/cook/bonuses/${bonus!.id}/${archived ? 'archive' : 'restore'}`),
    [['bonuses']],
    (saved) => client.setQueryData(keys.bonus(saved.id), saved),
    { isDone: (archived) => bonus?.archived === archived },
  )
  const photo = useSave(
    (file: File) => api.upload<Bonus>(`/api/cook/bonuses/${bonus!.id}/photo`, file),
    [['bonuses']],
    (saved) => client.setQueryData(keys.bonus(saved.id), saved),
  )
  const check = useFormCheck({ name: textProblem(name) }, save.error)
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const taken = nameError(save.error)

  return (
    <form
      ref={check.form}
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        submit()
      }}
    >
      <Section>
        <Field
          label={t('name')}
          value={name}
          placeholder={t('bonusNamePlaceholder')}
          onChange={(event) => setName(event.target.value)}
          required
          maxLength={30}
          error={check.problem('name') ?? taken ?? undefined}
        />
        <p className="-mt-1 text-[13px] text-tg-hint">{t('bonusHint')}</p>
      </Section>
      <Section>
        {bonus ? (
          <>
            <PhotoPicker label={t('bonusPhoto')} url={bonus.photoUrl} alt={bonus.name} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
            <ErrorText error={photo.error} />
          </>
        ) : (
          <>
            <PhotoPicker label={t('bonusPhoto')} url={preview} alt={t('bonusPhoto')} onFile={setPending} />
            {pending && <p className="-mt-1 mb-1 text-sm text-tg-hint">{t('bonusPhotoPending')}</p>}
          </>
        )}
      </Section>
      {!taken && <ErrorText error={save.error} />}
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      {bonus && (
        <Section>
          <Button variant={bonus.archived ? 'secondary' : 'danger'} onClick={() => archive.mutate(!bonus.archived)} busy={archive.isPending}>
            {bonus.archived ? t('restore') : t('bonusArchive')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One bonus of the catalog (SPEC "Har bir taomga bonus"): new, or edit with its optional photo and the archive. */
export function BonusScreen({ id }: { id?: number }) {
  const bonus = useBonus(id)
  return (
    <Screen title={id === undefined ? t('newBonus') : (bonus.data?.name ?? t('sectionBonuses'))}>
      {id !== undefined && bonus.isPending && <Loading />}
      <LoadError query={bonus} />
      {(id === undefined || bonus.data) && <BonusForm key={bonus.data?.id ?? 'new'} bonus={bonus.data} />}
    </Screen>
  )
}

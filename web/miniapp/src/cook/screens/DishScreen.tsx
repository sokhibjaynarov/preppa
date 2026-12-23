import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import { dishCategories } from '../../api/types.ts'
import type { Dish, DishCategory, DishInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { SaveBar, Button, ErrorText, Field, LoadError, Loading, PhotoPicker, Screen, Section, Select, TextArea } from '../../ui/ui.tsx'
import { numberProblem, textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { toNumber } from '../../ui/helpers.ts'
import { limits } from '../limits.ts'
import { keys, useDish, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

function DishForm({ dish }: { dish?: Dish }) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
  // Made once per form: "Saqlash" pressed again after a lost answer changes the dish it made, not a second one.
  const [requestId] = useState(() => globalThis.crypto.randomUUID())
  const [name, setName] = useState(dish?.name ?? '')
  const [description, setDescription] = useState(dish?.description ?? '')
  const [category, setCategory] = useState<DishCategory>(dish?.category ?? 'first_course')
  const [price, setPrice] = useState(dish ? String(dish.price) : '')
  const [limit, setLimit] = useState(dish?.defaultLimit?.toString() ?? '')

  const input = (): DishInput => ({
    name: name.trim(),
    description: description.trim() || null,
    category,
    price: toNumber(price) ?? 0,
    defaultLimit: toNumber(limit),
  })

  // A new dish has no id to attach a photo to yet: the picked photo waits here and goes up right after the dish is saved.
  const [pending, setPending] = useState<File | null>(null)
  const preview = useMemo(() => (pending && typeof URL.createObjectURL === 'function' ? URL.createObjectURL(pending) : null), [pending])
  useEffect(() => () => {
    if (preview) URL.revokeObjectURL(preview)
  }, [preview])

  const save = useSave(
    async () => {
      const saved = dish
        ? await api.put<Dish>(`/api/cook/dishes/${dish.id}`, input())
        : await api.post<Dish>('/api/cook/dishes', { clientRequestId: requestId, ...input() } satisfies Api.DishRequest)
      if (dish || !pending) return { saved, photoFailed: false }
      try {
        return { saved: await api.upload<Dish>(`/api/cook/dishes/${saved.id}/photo`, pending), photoFailed: false }
      } catch {
        return { saved, photoFailed: true } // the dish exists; its photo can be added from the dish's own screen
      }
    },
    [['dishes'], ['sets'], ['set'], keys.start],
    ({ saved }) => {
      client.setQueryData(keys.dish(saved.id), saved)
      // Back to the list, where the dish is already (the list was refreshed before this runs). Staying on the form,
      // or swapping it for the same form of the saved dish, looked as if Saqlash did nothing.
      navigation.back()
    },
    { done: (result) => (result.photoFailed ? 'dishSavedNoPhoto' : 'dishSaved') },
  )
  const archive = useSave(
    (archived: boolean) => api.post<Dish>(`/api/cook/dishes/${dish!.id}/${archived ? 'archive' : 'restore'}`),
    [['dishes'], ['sets'], ['set'], keys.start],
    (saved) => client.setQueryData(keys.dish(saved.id), saved),
    { isDone: (archived) => dish?.archived === archived },
  )
  const photo = useSave(
    (file: File) => api.upload<Dish>(`/api/cook/dishes/${dish!.id}/photo`, file),
    [['dishes'], ['sets'], ['set']],
    (saved) => client.setQueryData(keys.dish(saved.id), saved),
  )
  const check = useFormCheck({
    name: textProblem(name),
    price: numberProblem(toNumber(price), { max: limits.price, required: t('priceRequired') }),
    limit: numberProblem(toNumber(limit), { min: 1, max: limits.portions }),
  }, save.error)
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const refused = fieldRefusal(save.error, { name: t('fieldLength', { max: '100' }), description: t('fieldTooLong', { max: '500' }) })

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
        <Field label={t('name')} value={name} onChange={(event) => setName(event.target.value)} required maxLength={100} error={check.problem('name') ?? refused('name')} />
        <TextArea label={t('description')} value={description} onChange={setDescription} error={refused('description')} />
        <Select
          label={t('category')}
          value={category}
          onChange={(event) => setCategory(event.target.value as DishCategory)}
          options={dishCategories.map((value) => ({ value, label: t(`cat_${value}`) }))}
        />
        <Field label={t('price')} inputMode="numeric" value={price} onChange={(event) => setPrice(event.target.value)} required error={check.problem('price') ?? refused('price')} />
        <Field label={t('defaultLimit')} inputMode="numeric" value={limit} hint={t('limitHint')} onChange={(event) => setLimit(event.target.value)} error={check.problem('limit') ?? refused('defaultLimit')} />
      </Section>
      <Section>
        {dish ? (
          <>
            <PhotoPicker label={t('photo')} url={dish.photoUrl} alt={dish.name} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
            <ErrorText error={photo.error} />
          </>
        ) : (
          <>
            <PhotoPicker label={t('photo')} url={preview} alt={t('photo')} onFile={setPending} />
            {pending && <p className="-mt-1 mb-1 text-sm text-tg-hint">{t('dishPhotoPending')}</p>}
          </>
        )}
      </Section>
      <ErrorText error={save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      {dish && (
        <Section>
          <Button variant={dish.archived ? 'secondary' : 'danger'} onClick={() => archive.mutate(!dish.archived)} busy={archive.isPending}>
            {dish.archived ? t('restore') : t('archive')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One dish of the catalog: new, or edit with photo (800 px WebP in R2) and archive. */
export function DishScreen({ id }: { id?: number }) {
  const dish = useDish(id)
  return (
    <Screen title={id === undefined ? t('newDish') : (dish.data?.name ?? t('dishesTitle'))}>
      {id !== undefined && dish.isPending && <Loading />}
      <LoadError query={dish} />
      {(id === undefined || dish.data) && <DishForm key={dish.data?.id ?? 'new'} dish={dish.data} />}
    </Screen>
  )
}

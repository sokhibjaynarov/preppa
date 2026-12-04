import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ApiError } from '../../api/client.ts'
import { dishCategories } from '../../api/types.ts'
import type { Dish, DishCategory, DishInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, ErrorText, Field, Loading, PhotoInput, Screen, Section, Select, TextArea } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useDish, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

function DishForm({ dish }: { dish?: Dish }) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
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

  const save = useSave(
    () => (dish ? api.put<Dish>(`/api/cook/dishes/${dish.id}`, input()) : api.post<Dish>('/api/cook/dishes', input())),
    [['dishes'], keys.start],
    (saved) => {
      client.setQueryData(keys.dish(saved.id), saved)
      if (!dish) navigation.replace({ name: 'dish', id: saved.id }) // a saved dish can get its photo
    },
  )
  const archive = useSave(
    (archived: boolean) => api.post<Dish>(`/api/cook/dishes/${dish!.id}/${archived ? 'archive' : 'restore'}`),
    [['dishes'], keys.start],
    (saved) => client.setQueryData(keys.dish(saved.id), saved),
  )
  const photo = useSave(
    (file: File) => api.upload<Dish>(`/api/cook/dishes/${dish!.id}/photo`, file),
    [['dishes']],
    (saved) => client.setQueryData(keys.dish(saved.id), saved),
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })
  const fieldErrors = save.error instanceof ApiError ? save.error.fieldErrors : {}

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        save.mutate(undefined)
      }}
    >
      <Section>
        <Field label={t('name')} value={name} onChange={(event) => setName(event.target.value)} required maxLength={100} error={fieldErrors.name?.[0]} />
        <TextArea label={t('description')} value={description} onChange={setDescription} />
        <Select
          label={t('category')}
          value={category}
          onChange={(event) => setCategory(event.target.value as DishCategory)}
          options={dishCategories.map((value) => ({ value, label: t(`cat_${value}`) }))}
        />
        <Field label={t('price')} inputMode="numeric" value={price} onChange={(event) => setPrice(event.target.value)} required error={fieldErrors.price?.[0]} />
        <Field label={t('defaultLimit')} inputMode="numeric" value={limit} hint={t('limitHint')} onChange={(event) => setLimit(event.target.value)} />
      </Section>
      {dish && (
        <Section>
          <PhotoInput label={t('photo')} url={dish.photoUrl} alt={dish.name} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
          <ErrorText error={photo.error} />
        </Section>
      )}
      <ErrorText error={save.error} />
      {!native && (
        <Button variant="primary" type="submit" busy={save.isPending}>
          {t('save')}
        </Button>
      )}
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
      <ErrorText error={dish.error} onRetry={() => void dish.refetch()} />
      {(id === undefined || dish.data) && <DishForm key={dish.data?.id ?? 'new'} dish={dish.data} />}
    </Screen>
  )
}

import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useMemo, useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { Dish, DishSet, DishSetInput } from '../../api/types.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { DishPick } from '../../ui/DishPick.tsx'
import { StatusPill } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { numberProblem, textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { toNumber, readFailed } from '../../ui/helpers.ts'
import { Button, ErrorText, Field, FieldProblem, LoadError, Loading, PhotoPicker, SaveBar, Screen, Section, TextArea } from '../../ui/ui.tsx'
import { limits } from '../limits.ts'
import { keys, useDishes, useSave, useSet } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const MAX_QTY = 9

type Candidate = { id: number; name: string; price: number; photoUrl: string | null; archived: boolean }

/** − count + : one dish's count in the set, 1–9, buttons 44 px. */
function QtyStepper({ name, qty, onChange }: { name: string; qty: number; onChange: (qty: number) => void }) {
  const step = 'grid size-11 place-items-center rounded-full bg-tg-button text-tg-button-text disabled:opacity-40'
  return (
    <div className="flex items-center gap-2">
      <button type="button" className={step} aria-label={t('qtyDecrease', { name })} disabled={qty <= 1} onClick={() => onChange(qty - 1)}>
        <Icon name="minus" size={20} />
      </button>
      <input
        readOnly
        aria-label={t('qtyLabel', { name })}
        value={String(qty)}
        className="w-10 bg-transparent text-center text-lg font-bold tabular-nums"
      />
      <button type="button" className={step} aria-label={t('qtyIncrease', { name })} disabled={qty >= MAX_QTY} onClick={() => onChange(qty + 1)}>
        <Icon name="plus" size={20} />
      </button>
    </div>
  )
}

function SetForm({ dishes, set }: { dishes: Dish[]; set?: DishSet }) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
  // Made once per form: "Saqlash" pressed again after a lost answer changes the set it made, not a second one.
  const [requestId] = useState(() => globalThis.crypto.randomUUID())
  const [name, setName] = useState(set?.name ?? '')
  const [description, setDescription] = useState(set?.description ?? '')
  const [price, setPrice] = useState(set ? String(set.price) : '')
  const [limit, setLimit] = useState(set?.defaultLimit?.toString() ?? '')
  const [counts, setCounts] = useState<Record<number, number>>(() => Object.fromEntries((set?.items ?? []).map((item) => [item.dishId, item.qty])))

  // Active dishes, plus a dish of this set that was archived later (it stays until the cook unticks it).
  const candidates: Candidate[] = [
    ...dishes.map((dish) => ({ id: dish.id, name: dish.name, price: dish.price, photoUrl: dish.photoUrl, archived: false })),
    ...(set?.items ?? [])
      .filter((item) => !dishes.some((dish) => dish.id === item.dishId))
      .map((item) => ({ id: item.dishId, name: item.name, price: item.price, photoUrl: item.photoUrl, archived: true })),
  ]
  const chosen = candidates.filter((dish) => counts[dish.id] !== undefined)
  const separate = chosen.reduce((sum, dish) => sum + dish.price * counts[dish.id]!, 0)
  const typedPrice = toNumber(price)
  const setPrice_ = typedPrice !== null && Number.isInteger(typedPrice) && typedPrice > 0 ? typedPrice : null
  const portions = chosen.reduce((sum, dish) => sum + counts[dish.id]!, 0)
  const saving = setPrice_ === null ? null : separate - setPrice_

  const input = (): DishSetInput => ({
    name: name.trim(),
    description: description.trim() || null,
    price: typedPrice ?? 0,
    defaultLimit: toNumber(limit),
    items: chosen.map((dish) => ({ dishId: dish.id, qty: counts[dish.id]! })),
  })

  const [pending, setPending] = useState<File | null>(null)
  const preview = useMemo(() => (pending && typeof URL.createObjectURL === 'function' ? URL.createObjectURL(pending) : null), [pending])
  useEffect(() => () => {
    if (preview) URL.revokeObjectURL(preview)
  }, [preview])

  const save = useSave(
    async () => {
      const saved = set
        ? await api.put<DishSet>(`/api/cook/sets/${set.id}`, input())
        : await api.post<DishSet>('/api/cook/sets', { clientRequestId: requestId, ...input() } satisfies Api.SetRequest)
      if (set || !pending) return { saved, photoFailed: false }
      try {
        return { saved: await api.upload<DishSet>(`/api/cook/sets/${saved.id}/photo`, pending), photoFailed: false }
      } catch {
        return { saved, photoFailed: true }
      }
    },
    [['sets']],
    ({ saved }) => {
      client.setQueryData(keys.set(saved.id), saved)
      navigation.back()
    },
    { done: (result) => (result.photoFailed ? 'setSavedNoPhoto' : 'setSaved') },
  )
  const archive = useSave(
    (archived: boolean) => api.post<DishSet>(`/api/cook/sets/${set!.id}/${archived ? 'archive' : 'restore'}`),
    [['sets']],
    (saved) => client.setQueryData(keys.set(saved.id), saved),
    { isDone: (archived) => set?.archived === archived },
  )
  const photo = useSave(
    (file: File) => api.upload<DishSet>(`/api/cook/sets/${set!.id}/photo`, file),
    [['sets']],
    (saved) => client.setQueryData(keys.set(saved.id), saved),
  )
  const check = useFormCheck({
    name: textProblem(name),
    items:
      chosen.length > limits.setKinds
        ? t('setTooMany', { max: String(limits.setKinds) })
        : portions < limits.setPortions
          ? t('setTooFew', { min: String(limits.setPortions) })
          : null,
    price: numberProblem(typedPrice, { min: 1, max: limits.price, required: t('priceRequired') }),
    limit: numberProblem(toNumber(limit), { min: 1, max: limits.portions }),
  }, save.error)
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const refused = fieldRefusal(save.error, {
    name: t('fieldLength', { max: '80' }),
    description: t('fieldTooLong', { max: '200' }),
    price: t('fieldRange', { min: '1', max: money(limits.price) }),
  })
  const toggle = (id: number, on: boolean) =>
    setCounts((current) => {
      const next = { ...current }
      if (on) next[id] = 1
      else delete next[id]
      return next
    })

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
        <Field label={t('setName')} value={name} onChange={(event) => setName(event.target.value)} required maxLength={80} error={check.problem('name') ?? refused('name')} />
        <TextArea label={t('setDescription')} value={description} onChange={setDescription} error={refused('description')} />
        {set ? (
          <>
            <PhotoPicker label={t('setPhoto')} url={set.photoUrl} alt={set.name} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
            <ErrorText error={photo.error} />
          </>
        ) : (
          <>
            <PhotoPicker label={t('setPhoto')} url={preview} alt={t('setPhoto')} onFile={setPending} />
            {pending && <p className="-mt-1 mb-1 text-sm text-tg-hint">{t('setPhotoPending')}</p>}
          </>
        )}
        <p className="text-sm text-tg-hint">{t('setPhotoHint')}</p>
      </Section>
      <Section title={t('setComposition')}>
        <p className="mb-2 text-sm text-tg-hint">{t('setCompositionHint')}</p>
        <FieldProblem text={check.problem('items') ?? refused('items') ?? refused('items.qty') ?? refused('items.dishId')} />
        <ul>
          {candidates.map((dish) => {
            const qty = counts[dish.id]
            return (
              <DishPick
                key={dish.id}
                name={dish.name}
                photoUrl={dish.photoUrl}
                price={t('sum', { sum: money(dish.price) })}
                checked={qty !== undefined}
                onChange={(on) => toggle(dish.id, on)}
              >
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <QtyStepper name={dish.name} qty={qty ?? 1} onChange={(value) => setCounts((current) => ({ ...current, [dish.id]: value }))} />
                  <span className="font-semibold tabular-nums">{t('sum', { sum: money(dish.price * (qty ?? 1)) })}</span>
                  {dish.archived && <StatusPill tone="warning">{t('archived')}</StatusPill>}
                </div>
              </DishPick>
            )
          })}
        </ul>
      </Section>
      <Section title={t('setPriceSection')}>
        <Field label={t('setPrice')} inputMode="numeric" value={price} onChange={(event) => setPrice(event.target.value)} required error={check.problem('price') ?? refused('price')} />
        <div role="group" aria-label={t('setPriceSection')} className="mb-3 grid gap-1 rounded-control bg-tg-bg p-3 text-sm">
          <p className="flex justify-between gap-2">
            <span>{t('setSeparateSum')}</span>
            <span className="font-semibold tabular-nums">{t('sum', { sum: money(separate) })}</span>
          </p>
          {setPrice_ !== null && (
            <p className="flex justify-between gap-2">
              <span>{t('setPriceRow')}</span>
              <span className="font-semibold tabular-nums">{t('sum', { sum: money(setPrice_) })}</span>
            </p>
          )}
          {saving !== null && saving > 0 && (
            <p className="flex justify-between gap-2 border-t border-tg-line pt-1 font-semibold text-success">
              <span>{t('setSaving')}</span>
              <span className="tabular-nums">{t('setSavingValue', { sum: money(saving), percent: String(Math.round((saving * 100) / separate)) })}</span>
            </p>
          )}
          {saving !== null && saving < 0 && <p className="text-warning">{t('setPriceHigher')}</p>}
        </div>
        <Field label={t('setDefaultLimit')} inputMode="numeric" value={limit} hint={t('setDefaultLimitHint')} onChange={(event) => setLimit(event.target.value)} error={check.problem('limit') ?? refused('defaultLimit')} />
      </Section>
      <ErrorText error={save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      {set && (
        <Section>
          <Button variant={set.archived ? 'secondary' : 'danger'} onClick={() => archive.mutate(!set.archived)} busy={archive.isPending}>
            {set.archived ? t('restore') : t('archive')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One set of the catalog (step 17): its dishes with counts, one price with the saving shown, photo and archive. */
export function SetScreen({ id }: { id?: number }) {
  const set = useSet(id)
  const dishes = useDishes()
  const ready = dishes.data && (id === undefined || set.data)
  return (
    <Screen title={id === undefined ? t('newSet') : (set.data?.name ?? t('setsTitle'))}>
      {!ready && ![set, dishes].some(readFailed) && <Loading />}
      <LoadError query={[set, dishes]} />
      {ready && <SetForm key={set.data?.id ?? 'new'} dishes={dishes.data!} set={set.data} />}
    </Screen>
  )
}

import { useQueryClient } from '@tanstack/react-query'
import { useId, useRef, useState } from 'react'
import type { DeliveryMode, DeliveryPoint, DeliveryTerms, DeliveryTermsInput } from '../../api/types.ts'
import { customerView, summaryLines } from '../../delivery/terms.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { MapPicker } from '../../map/MapPicker.tsx'
import { useMainButton } from '../../telegram/sdk.ts'
import { Icon } from '../../ui/Icon.tsx'
import { Check, ErrorText, Field, FieldProblem, FieldRow, LoadError, Loading, SaveBar, Screen, Section, Status } from '../../ui/ui.tsx'
import { kmProblem, numberProblem, toKm } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { clearDraft, peekDraft, saveDraft, useDraftUntilLeft } from '../../ui/formDraft.ts'
import { toNumber } from '../../ui/helpers.ts'
import { useImpersonation } from '../impersonation.ts'
import { limits } from '../limits.ts'
import { keys, useDeliveryTerms, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'
import { CookLocationFallback } from './AddressScreen.tsx'

const modes: DeliveryMode[] = ['free', 'fixed', 'distance', 'taxi']

const digits = (value: number | null) => (value === null ? '' : String(value))
const kmText = (value: number | null) => (value === null ? '' : String(value))
const text = (value: string) => value.trim() || null

type Point = 'kitchen' | 'pickup'

/** Everything typed into the form, as it is kept while the bot's chat is open. */
type Typed = {
  mode: DeliveryMode
  fixedFee: string
  baseFee: string
  perKm: string
  radius: string
  kitchen: DeliveryPoint | null
  freeOn: boolean
  freeSum: string
  freePortions: string
  freeKm: string
  pickupOn: boolean
  pickupText: string
  landmark: string
  note: string
  pointOn: boolean
  pickupPoint: DeliveryPoint | null
  asked?: Point
}

/** The typing kept while the bot's chat was open; null without one. One that cannot be read is dropped. */
function readDraft(): Partial<Typed> | null {
  const stored = peekDraft('delivery')
  if (!stored) return null
  try {
    const typed: unknown = JSON.parse(stored.values.form ?? '')
    if (typeof typed === 'object' && typed !== null) return typed as Partial<Typed>
  } catch {
    // Dropped below.
  }
  clearDraft('delivery')
  return null
}

/** The form as the saved terms fill it. */
function typedFrom(terms: DeliveryTerms): Typed {
  // A fee never saved on purpose shows as an empty field (0 would read as "free"): also the fee of a way never chosen.
  const fee = (value: number, of: DeliveryMode) => (value !== 0 || (terms.configured && terms.mode === of) ? String(value) : '')
  return {
    mode: terms.mode,
    fixedFee: fee(terms.fixedFee, 'fixed'),
    baseFee: fee(terms.baseFee, 'distance'),
    perKm: fee(terms.perKmFee, 'distance'),
    radius: kmText(terms.maxRadiusKm),
    kitchen: terms.kitchen,
    freeOn: terms.freeFromSubtotal !== null || terms.freeFromPortions !== null || terms.freeWithinKm !== null,
    freeSum: digits(terms.freeFromSubtotal),
    freePortions: digits(terms.freeFromPortions),
    freeKm: kmText(terms.freeWithinKm),
    pickupOn: terms.pickup.enabled,
    pickupText: terms.pickup.text ?? '',
    landmark: terms.pickup.landmark ?? '',
    note: terms.pickup.note ?? '',
    pointOn: terms.pickup.point !== null,
    pickupPoint: terms.pickup.point,
  }
}

/** The four ways as cards (K1/K2): a radio with its title and a one-line hint. */
function ModeCards({ value, onChange }: { value: DeliveryMode; onChange: (mode: DeliveryMode) => void }) {
  const name = useId()
  return (
    <fieldset className="grid gap-2">
      <legend className="sr-only">{t('deliveryModeLegend')}</legend>
      {modes.map((mode) => (
        <label
          key={mode}
          className="flex min-h-11 cursor-pointer items-start gap-3 rounded-control border border-tg-line bg-tg-bg p-3 has-checked:border-tg-button has-checked:bg-tg-button/10 has-focus-visible:outline-2 has-focus-visible:outline-tg-link"
        >
          <input type="radio" name={name} className="mt-1 size-5 shrink-0 accent-tg-button" checked={value === mode} onChange={() => onChange(mode)} />
          <span className="min-w-0">
            <b className="block">{t(`deliveryMode_${mode}`)}</b>
            <span className="block text-[13px] leading-snug text-tg-hint">{t(`deliveryModeHint_${mode}`)}</span>
          </span>
        </label>
      ))}
    </fieldset>
  )
}

function DeliveryForm({ initial }: { initial: DeliveryTerms }) {
  const api = useApi()
  // The bot fallback messages the cook's own chat, not the admin acting as the cook.
  const impersonating = useImpersonation() !== null
  // Typing saved before the bot's chat opened (the map fallback) comes back, once.
  const [draft] = useState(readDraft)
  useDraftUntilLeft('delivery', draft)
  // Over the saved terms: a draft written by the previous release may lack a newer field.
  const [start] = useState<Typed>(() => ({ ...typedFrom(initial), ...draft }))
  const [mode, setMode] = useState(start.mode)
  const [fixedFee, setFixedFee] = useState(start.fixedFee)
  const [baseFee, setBaseFee] = useState(start.baseFee)
  const [perKm, setPerKm] = useState(start.perKm)
  const [radius, setRadius] = useState(start.radius)
  const [kitchen, setKitchen] = useState(start.kitchen)
  const [freeOn, setFreeOn] = useState(start.freeOn)
  const [freeSum, setFreeSum] = useState(start.freeSum)
  const [freePortions, setFreePortions] = useState(start.freePortions)
  const [freeKm, setFreeKm] = useState(start.freeKm)
  const [pickupOn, setPickupOn] = useState(start.pickupOn)
  const [pickupText, setPickupText] = useState(start.pickupText)
  const [landmark, setLandmark] = useState(start.landmark)
  const [note, setNote] = useState(start.note)
  const [pointOn, setPointOn] = useState(start.pointOn)
  const [pickupPoint, setPickupPoint] = useState(start.pickupPoint)

  // Which of the two points was asked for through the bot: the other map's fallback must not take it too.
  const asked = useRef(start.asked)
  const fromBot = (which: Point, set: (point: DeliveryPoint) => void) => ({
    beforeOpen: () => {
      asked.current = which
      const typed: Typed = {
        mode, fixedFee, baseFee, perKm, radius, kitchen, freeOn, freeSum, freePortions, freeKm, pickupOn, pickupText, landmark, note, pointOn, pickupPoint, asked: which,
      }
      clearDraft('cook')
      saveDraft('delivery', null, { form: JSON.stringify(typed) })
    },
    onPoint: (point: DeliveryPoint) => {
      if (asked.current === undefined || asked.current === which) set(point)
    },
  })

  const conditions = mode !== 'free' && freeOn
  // A field of a way that is not chosen is not on the screen: what was typed there goes only when it passes its own
  // check, or the server would refuse a field the cook cannot see.
  const feeToSend = (typed: string, saved: number, shown: boolean, max: number) => {
    const value = toNumber(typed)
    return shown || (value !== null && numberProblem(value, { max }) === null) ? (value ?? saved) : saved
  }
  const typedRadius = toKm(radius)
  const input: DeliveryTermsInput = {
    mode,
    fixedFee: feeToSend(fixedFee, initial.fixedFee, mode === 'fixed', limits.fee),
    baseFee: feeToSend(baseFee, initial.baseFee, mode === 'distance', limits.fee),
    perKmFee: feeToSend(perKm, initial.perKmFee, mode === 'distance', limits.perKmFee),
    maxRadiusKm: mode === 'distance' || kmProblem(typedRadius, limits.km) === null ? typedRadius : initial.maxRadiusKm,
    kitchen,
    freeFromSubtotal: conditions ? toNumber(freeSum) : null,
    freeFromPortions: conditions ? toNumber(freePortions) : null,
    freeWithinKm: conditions ? toKm(freeKm) : null,
    pickup: { enabled: pickupOn, text: text(pickupText), landmark: text(landmark), note: text(note), point: pickupOn && pointOn ? pickupPoint : null },
  }

  const client = useQueryClient()
  // The answer goes into the cache at once, not after the reload: a form opened again meanwhile must not show (and
  // then save back) the old values.
  const put = async () => {
    const saved = await api.put<DeliveryTerms>('/api/cook/delivery', input)
    client.setQueryData(keys.delivery, saved)
    return saved
  }
  const save = useSave(put, [keys.delivery, keys.start], () => clearDraft('delivery'))
  const feeProblem = (shown: boolean, typed: string, max: number) =>
    shown ? numberProblem(toNumber(typed), { max, required: t('priceRequired') }) : null
  const noCondition = input.freeFromSubtotal === null && input.freeFromPortions === null && input.freeWithinKm === null
  // Both the fee per km and "Km ichida", which is there in every way but the free one, are measured from it.
  const needsKitchen = mode === 'distance' || input.freeWithinKm !== null
  const check = useFormCheck({
    fixedFee: feeProblem(mode === 'fixed', fixedFee, limits.fee),
    kitchen: needsKitchen && kitchen === null ? t('deliveryKitchenRequired') : null,
    baseFee: feeProblem(mode === 'distance', baseFee, limits.fee),
    perKm: feeProblem(mode === 'distance', perKm, limits.perKmFee),
    radius: mode === 'distance' ? kmProblem(toKm(radius), limits.km) : null,
    freePortions: conditions ? numberProblem(input.freeFromPortions, { min: 1, max: limits.portions }) : null,
    freeSum: conditions ? numberProblem(input.freeFromSubtotal, { min: 1, max: limits.freeSubtotal }) : null,
    freeKm: conditions ? (noCondition ? t('deliveryFreeRequired') : kmProblem(input.freeWithinKm, limits.km)) : null,
    pickupText: pickupOn && !input.pickup.text ? t('deliveryPickupTextRequired') : null,
    pickupPoint: pickupOn && pointOn && pickupPoint === null ? t('code_address_point_required') : null,
  }, save.error)
  const refused = fieldRefusal(save.error)
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const example = (km: number) => t('sum', { sum: money(Math.round((input.baseFee + input.perKmFee * km) / 100) * 100) })
  const fallback = impersonating ? <p className="text-sm text-tg-hint">{t('code_impersonation_not_allowed')}</p> : null
  const kitchenPoint = (
    <>
      <p className="mb-2 text-sm text-tg-hint">{t('deliveryKitchenHint')}</p>
      <MapPicker api={api} value={kitchen} onChange={setKitchen} hint={t('mapPointHint')} fallback={fallback ?? <CookLocationFallback {...fromBot('kitchen', setKitchen)} />} />
      <FieldProblem text={check.problem('kitchen') ?? refused('kitchen')} />
      <p className="mb-3 flex items-center gap-1.5 text-[13px] text-tg-hint">
        <Icon name="location" size={16} />
        {t('deliveryKitchenPrivate')}
      </p>
    </>
  )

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
        <p className="mb-3 text-sm text-tg-hint">{t('deliveryAllAddresses')}</p>
        <ModeCards value={mode} onChange={setMode} />
      </Section>

      {mode === 'fixed' && (
        <Section>
          <Field label={t('deliveryFee')} inputMode="numeric" value={fixedFee} onChange={(event) => setFixedFee(event.target.value)} error={check.problem('fixedFee') ?? refused('fixedFee')} />
        </Section>
      )}

      {mode === 'distance' && (
        <Section title={t('deliveryMode_distance')}>
          {kitchenPoint}
          <FieldRow columns={2}>
            <Field label={t('deliveryBaseFee')} inputMode="numeric" value={baseFee} onChange={(event) => setBaseFee(event.target.value)} error={check.problem('baseFee') ?? refused('baseFee')} />
            <Field label={t('deliveryPerKm')} inputMode="numeric" value={perKm} onChange={(event) => setPerKm(event.target.value)} error={check.problem('perKm') ?? refused('perKmFee')} />
          </FieldRow>
          <Field label={t('deliveryRadius')} inputMode="decimal" value={radius} onChange={(event) => setRadius(event.target.value)} hint={t('deliveryRadiusHint')} error={check.problem('radius') ?? refused('maxRadiusKm')} />
          <p className="rounded-control bg-tg-bg px-3 py-2 text-sm">{t('deliveryExample', { one: example(1), three: example(3), five: example(5) })}</p>
        </Section>
      )}

      {mode === 'taxi' && (
        <Section title={t('deliveryMode_taxi')}>
          <p className="text-sm">{t('deliveryTaxiExplain')}</p>
          <p className="mt-2 text-sm text-tg-hint">{t('deliveryTaxiCard')}</p>
        </Section>
      )}

      {mode !== 'free' && (
        <Section title={t('deliveryFreeSection')}>
          <Check label={t('deliveryFreeToggle')} checked={freeOn} onChange={setFreeOn} />
          {freeOn && (
            <div className="mt-2">
              <FieldRow columns={2}>
                <Field label={t('deliveryFreePortions')} inputMode="numeric" value={freePortions} onChange={(event) => setFreePortions(event.target.value)} error={check.problem('freePortions') ?? refused('freeFromPortions')} />
                <Field label={t('deliveryFreeSum')} inputMode="numeric" value={freeSum} onChange={(event) => setFreeSum(event.target.value)} error={check.problem('freeSum') ?? refused('freeFromSubtotal')} />
              </FieldRow>
              <Field label={t('deliveryFreeKm')} inputMode="decimal" value={freeKm} onChange={(event) => setFreeKm(event.target.value)} error={check.problem('freeKm') ?? refused('freeWithinKm')} />
              <p className="text-[13px] text-tg-hint">{t('deliveryFreeAny')}</p>
              {mode !== 'distance' && needsKitchen && <div className="mt-3">{kitchenPoint}</div>}
            </div>
          )}
        </Section>
      )}

      <Section title={t('deliveryPickupSection')}>
        <Check label={t('deliveryPickupToggle')} checked={pickupOn} onChange={setPickupOn} />
        {pickupOn && (
          <div className="mt-2">
            <Field label={t('deliveryPickupText')} maxLength={200} value={pickupText} onChange={(event) => setPickupText(event.target.value)} error={check.problem('pickupText') ?? refused('pickupText')} />
            <Field label={t('deliveryPickupLandmark')} maxLength={200} value={landmark} onChange={(event) => setLandmark(event.target.value)} error={refused('pickupLandmark')} />
            <Field label={t('deliveryPickupNote')} maxLength={200} hint={t('deliveryPickupNoteHint')} value={note} onChange={(event) => setNote(event.target.value)} error={refused('pickupNote')} />
            <Check
              label={t('deliveryPickupPointToggle')}
              checked={pointOn}
              onChange={(on) => {
                setPointOn(on)
                if (on && pickupPoint === null) setPickupPoint(kitchen)
              }}
            />
            {pointOn ? (
              <div className="mt-2">
                <MapPicker api={api} value={pickupPoint} onChange={setPickupPoint} hint={t('mapPointHint')} fallback={fallback ?? <CookLocationFallback {...fromBot('pickup', setPickupPoint)} />} />
                <FieldProblem text={check.problem('pickupPoint') ?? refused('pickupPoint')} />
              </div>
            ) : (
              <p className="mt-1 text-[13px] text-tg-hint">{t('deliveryPickupNoPoint')}</p>
            )}
          </div>
        )}
      </Section>

      <section aria-labelledby="delivery-preview" className="mb-3 rounded-card border border-tg-button/40 bg-tg-button/10 p-4">
        <h2 id="delivery-preview" className="mb-2 text-sm font-bold text-tg-hint">
          {t('deliveryPreview')}
        </h2>
        <p className="flex gap-2.5">
          <span className="mt-0.5 shrink-0 text-tg-link" aria-hidden="true">
            <Icon name="truck" size={20} />
          </span>
          <span aria-live="polite" className="grid min-w-0 gap-0.5">
            {summaryLines(customerView({ ...input, configured: true })).map((line) => (
              <span key={line}>{line}</span>
            ))}
          </span>
        </p>
      </section>
      <ErrorText error={save.error} />
      <Status text={save.isSuccess ? t('saved') : null} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
    </form>
  )
}

/** "Yetkazish shartlari" (step 19, designs K1/K2): one set of terms for every address, and pickup. */
export function DeliveryScreen() {
  const terms = useDeliveryTerms()
  return (
    <Screen title={t('deliveryTermsTitle')}>
      {terms.isPending && <Loading />}
      <LoadError query={terms} />
      {terms.data && <DeliveryForm initial={terms.data} />}
    </Screen>
  )
}

import { useId, useState } from 'react'
import type { DeliveryMode, DeliveryPoint, DeliveryTerms, DeliveryTermsInput } from '../../api/types.ts'
import { customerView, summaryLines } from '../../delivery/terms.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { MapPicker } from '../../map/MapPicker.tsx'
import { useMainButton } from '../../telegram/sdk.ts'
import { Icon } from '../../ui/Icon.tsx'
import { Check, ErrorText, Field, FieldRow, Loading, SaveBar, Screen, Section, Status } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { useImpersonation } from '../impersonation.ts'
import { keys, useDeliveryTerms, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'
import { CookLocationFallback } from './AddressScreen.tsx'

const modes: DeliveryMode[] = ['free', 'fixed', 'distance', 'taxi']

/** Whole so'm as typed ("8 000" too); empty is null. */
const sum = (value: string) => toNumber(value)
/** Km as typed, to 0.1 ("7", "2,5", "2.5"); empty is null. */
const kmValue = (value: string) => {
  const text = value.trim().replace(',', '.')
  return text === '' ? null : Number(text)
}
const digits = (value: number | null) => (value === null ? '' : String(value))
const kmText = (value: number | null) => (value === null ? '' : String(value))
const text = (value: string) => value.trim() || null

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
          <span className="min-w-0 break-words">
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
  // A fee never saved on purpose shows as an empty field (0 would read as "free").
  const fee = (value: number) => (initial.configured || value !== 0 ? String(value) : '')
  const [mode, setMode] = useState(initial.mode)
  const [fixedFee, setFixedFee] = useState(fee(initial.fixedFee))
  const [baseFee, setBaseFee] = useState(fee(initial.baseFee))
  const [perKm, setPerKm] = useState(fee(initial.perKmFee))
  const [radius, setRadius] = useState(kmText(initial.maxRadiusKm))
  const [kitchen, setKitchen] = useState<DeliveryPoint | null>(initial.kitchen)
  const [freeOn, setFreeOn] = useState(initial.freeFromSubtotal !== null || initial.freeFromPortions !== null || initial.freeWithinKm !== null)
  const [freeSum, setFreeSum] = useState(digits(initial.freeFromSubtotal))
  const [freePortions, setFreePortions] = useState(digits(initial.freeFromPortions))
  const [freeKm, setFreeKm] = useState(kmText(initial.freeWithinKm))
  const [pickupOn, setPickupOn] = useState(initial.pickup.enabled)
  const [pickupText, setPickupText] = useState(initial.pickup.text ?? '')
  const [landmark, setLandmark] = useState(initial.pickup.landmark ?? '')
  const [note, setNote] = useState(initial.pickup.note ?? '')
  const [pointOn, setPointOn] = useState(initial.pickup.point !== null)
  const [pickupPoint, setPickupPoint] = useState<DeliveryPoint | null>(initial.pickup.point)
  const [checked, setChecked] = useState(false)

  const conditions = mode !== 'free' && freeOn
  const input: DeliveryTermsInput = {
    mode,
    fixedFee: sum(fixedFee) ?? 0,
    baseFee: sum(baseFee) ?? 0,
    perKmFee: sum(perKm) ?? 0,
    maxRadiusKm: kmValue(radius),
    kitchen,
    freeFromSubtotal: conditions ? sum(freeSum) : null,
    freeFromPortions: conditions ? sum(freePortions) : null,
    freeWithinKm: conditions ? kmValue(freeKm) : null,
    pickup: { enabled: pickupOn, text: text(pickupText), landmark: text(landmark), note: text(note), point: pickupOn && pointOn ? pickupPoint : null },
  }

  // What stops a save, shown under its field once the cook tried to save.
  const problems = {
    pickupText: pickupOn && !input.pickup.text ? t('deliveryPickupTextRequired') : null,
    kitchen: mode === 'distance' && kitchen === null ? t('deliveryKitchenRequired') : null,
    free: conditions && input.freeFromSubtotal === null && input.freeFromPortions === null && input.freeWithinKm === null ? t('deliveryFreeRequired') : null,
  }
  const blocked = Object.values(problems).some((problem) => problem !== null)

  const save = useSave(() => api.put<DeliveryTerms>('/api/cook/delivery', input), [keys.delivery, keys.start])
  const submit = () => {
    setChecked(true)
    if (!blocked) save.mutate(undefined)
  }
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const example = (km: number) => t('sum', { sum: money(Math.round((input.baseFee + input.perKmFee * km) / 100) * 100) })
  const show = (problem: string | null) => (checked ? (problem ?? undefined) : undefined)
  const fallback = impersonating ? <p className="text-sm text-tg-hint">{t('code_impersonation_not_allowed')}</p> : null

  return (
    <form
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
          <Field label={t('deliveryFee')} inputMode="numeric" value={fixedFee} onChange={(event) => setFixedFee(event.target.value)} />
        </Section>
      )}

      {mode === 'distance' && (
        <Section title={t('deliveryMode_distance')}>
          <p className="mb-2 text-sm text-tg-hint">{t('deliveryKitchenHint')}</p>
          <MapPicker api={api} value={kitchen} onChange={setKitchen} fallback={fallback ?? <CookLocationFallback onPoint={setKitchen} beforeOpen={() => undefined} />} />
          {show(problems.kitchen) && (
            <p role="alert" className="mb-2 text-sm font-semibold text-tg-danger">
              {problems.kitchen}
            </p>
          )}
          <p className="mb-3 flex items-center gap-1.5 text-[13px] text-tg-hint">
            <Icon name="location" size={16} />
            {t('deliveryKitchenPrivate')}
          </p>
          <FieldRow columns={2}>
            <Field label={t('deliveryBaseFee')} inputMode="numeric" value={baseFee} onChange={(event) => setBaseFee(event.target.value)} />
            <Field label={t('deliveryPerKm')} inputMode="numeric" value={perKm} onChange={(event) => setPerKm(event.target.value)} />
          </FieldRow>
          <Field label={t('deliveryRadius')} inputMode="decimal" value={radius} onChange={(event) => setRadius(event.target.value)} hint={t('deliveryRadiusHint')} />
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
                <Field label={t('deliveryFreePortions')} inputMode="numeric" value={freePortions} onChange={(event) => setFreePortions(event.target.value)} />
                <Field label={t('deliveryFreeSum')} inputMode="numeric" value={freeSum} onChange={(event) => setFreeSum(event.target.value)} />
              </FieldRow>
              <Field label={t('deliveryFreeKm')} inputMode="decimal" value={freeKm} onChange={(event) => setFreeKm(event.target.value)} error={show(problems.free)} />
              <p className="text-[13px] text-tg-hint">{t('deliveryFreeAny')}</p>
            </div>
          )}
        </Section>
      )}

      <Section title={t('deliveryPickupSection')}>
        <Check label={t('deliveryPickupToggle')} checked={pickupOn} onChange={setPickupOn} />
        {pickupOn && (
          <div className="mt-2">
            <Field label={t('deliveryPickupText')} maxLength={200} value={pickupText} onChange={(event) => setPickupText(event.target.value)} error={show(problems.pickupText)} />
            <Field label={t('deliveryPickupLandmark')} maxLength={200} value={landmark} onChange={(event) => setLandmark(event.target.value)} />
            <Field label={t('deliveryPickupNote')} maxLength={200} hint={t('deliveryPickupNoteHint')} value={note} onChange={(event) => setNote(event.target.value)} />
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
                <MapPicker api={api} value={pickupPoint} onChange={setPickupPoint} fallback={fallback ?? <CookLocationFallback onPoint={setPickupPoint} beforeOpen={() => undefined} />} />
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
          <span aria-live="polite" className="grid min-w-0 gap-0.5 break-words">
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
      <ErrorText error={terms.error} onRetry={() => void terms.refetch()} />
      {terms.data && <DeliveryForm initial={terms.data} />}
    </Screen>
  )
}

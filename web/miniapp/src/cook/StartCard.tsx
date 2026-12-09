import { useId, useState } from 'react'
import type { StartChecklist } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'
import { Icon } from '../ui/Icon.tsx'
import { List, Row } from '../ui/list.tsx'

/** `key` names the finished step ("Bot tayyor"); `todo` tells the cook what to do while it is not done. */
const steps: { key: MessageKey; todo: MessageKey; done: (start: StartChecklist) => boolean }[] = [
  { key: 'stepBot', todo: 'stepBotTodo', done: (start) => start.botReady },
  { key: 'stepMainApp', todo: 'stepMainAppTodo', done: (start) => start.mainMiniApp },
  { key: 'stepGroupLink', todo: 'stepGroupLinkTodo', done: (start) => start.groupLinkCreated },
  { key: 'stepGroups', todo: 'stepGroupsTodo', done: (start) => start.groups > 0 },
  { key: 'stepAddresses', todo: 'stepAddressesTodo', done: (start) => start.addresses > 0 },
  { key: 'stepDishes', todo: 'stepDishesTodo', done: (start) => start.dishes > 0 },
  { key: 'stepMenu', todo: 'stepMenuTodo', done: (start) => start.menuCreated },
  { key: 'stepDeliveryTerms', todo: 'stepDeliveryTermsTodo', done: (start) => start.deliveryConfigured },
]

/** The "boshlash" checklist (step 5 decision 1) folded into one card: progress ring and the next step; hidden once done. */
export function StartCard({ start }: { start: StartChecklist }) {
  const [open, setOpen] = useState(false)
  const listId = useId()
  const done = steps.filter((step) => step.done(start)).length
  const next = steps.find((step) => !step.done(start))
  if (!next) return null
  // The step in its own element ("Keyingi qadam: <step>"), wherever the language puts it.
  const [nextBefore = '', nextAfter = ''] = t('startNext', { step: '\u0000' }).split('\u0000')

  return (
    <section role="region" aria-label={t('startTitle')} className="mb-3 overflow-hidden rounded-card bg-warning/15">
      <button type="button" aria-expanded={open} aria-controls={listId} onClick={() => setOpen(!open)} className="flex min-h-11 w-full items-center gap-3 p-3 text-left">
        <span
          className="grid size-11 shrink-0 place-items-center rounded-full"
          style={{ background: `conic-gradient(var(--color-warning) ${(done / steps.length) * 360}deg, color-mix(in srgb, var(--color-warning) 25%, transparent) 0)` }}
        >
          <span className="grid size-8 place-items-center rounded-full bg-tg-bg text-xs font-extrabold tabular-nums">
            {done}/{steps.length}
          </span>
        </span>
        <span className="min-w-0 flex-1 break-words">
          <b className="block text-sm">{t('startCardTitle')}</b>
          <span className="block text-[13px] text-tg-hint">
            {nextBefore}
            <span>{t(next.todo)}</span>
            {nextAfter}
          </span>
        </span>
        <Icon name="chevron" size={20} className={`shrink-0 text-tg-hint transition-transform ${open ? 'rotate-90' : ''}`} />
      </button>
      {open && (
        <div id={listId} className="px-3 pb-3">
          <List className="mb-0">
            {steps.map((step) => (
              <Row key={step.key} done={step.done(start)}>
                <span>{t(step.done(start) ? step.key : step.todo)}</span>
                {step.key === 'stepMainApp' && !step.done(start) && <small className="block text-[13px] text-tg-hint">{t('stepMainAppHint')}</small>}
              </Row>
            ))}
          </List>
        </div>
      )}
    </section>
  )
}

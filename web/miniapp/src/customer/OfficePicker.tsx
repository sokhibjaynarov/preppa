import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import type { CustomerMe, CustomerOffice } from '../api/customerTypes.ts'
import { useSave } from '../api/useSave.ts'
import { money } from '../format.ts'
import { t } from '../i18n/index.ts'
import { Button, Loading, Section, Status, TextArea } from '../ui/ui.tsx'
import { customerKeys, useGroupOffices } from './queries.ts'
import { useCustomerSession } from './routes.ts'
import { officeLabel } from './text.ts'
import { CustomerError } from './ui.tsx'

/** "Mening ofisim yo'q": tells the cook (through the platform bot) that the customer's office is missing. */
export function OfficeRequest() {
  const { api, launch } = useCustomerSession()
  const [comment, setComment] = useState('')
  const [sent, setSent] = useState(false)
  const send = useSave(
    () => api.post('/api/customer/office-request', { comment: comment.trim() || null, group: launch.groupRef }),
    [],
    () => setSent(true),
  )

  if (sent) return <Status text={t('custOfficeRequestSent')} />
  return (
    <Section title={t('custNoOffice')}>
      <p className="mb-2 text-sm text-tg-hint">{t('custNoOfficeHint')}</p>
      <TextArea label={t('custOfficeRequestComment')} value={comment} onChange={setComment} />
      <CustomerError error={send.error} />
      <Button onClick={() => send.mutate(undefined)} busy={send.isPending}>
        {t('custOfficeRequestSend')}
      </Button>
    </Section>
  )
}

type Props = {
  current: CustomerOffice | null
  /** Onboarding: a group with one office picks it without asking. */
  autoSelectSingle: boolean
  onChosen: () => void
}

/**
 * The customer's office, chosen only among the offices linked to the group they came from (signed group ref):
 * the cook's other client companies are never listed. Without a group there is no list, only the request.
 */
export function OfficePicker({ current, autoSelectSingle, onChosen }: Props) {
  const { api, launch } = useCustomerSession()
  const client = useQueryClient()
  const offices = useGroupOffices(launch.groupRef)
  const [missing, setMissing] = useState(false)
  const choose = useSave(
    (office: CustomerOffice) => api.patch<CustomerMe>('/api/customer/profile', { officeId: office.id, group: launch.groupRef }),
    [],
    (me) => {
      client.setQueryData(customerKeys.me, me)
      void client.invalidateQueries({ queryKey: customerKeys.menus })
      onChosen()
    },
  )

  const list = offices.data ?? []
  const single = autoSelectSingle && list.length === 1 ? list[0]! : null
  const autoChosen = useRef(false)
  useEffect(() => {
    if (!single || autoChosen.current) return
    autoChosen.current = true
    if (current?.id === single.id) onChosen()
    else choose.mutate(single)
  }, [single, current, choose, onChosen])

  if (launch.groupRef === null) return <OfficeRequest />
  if (offices.isPending) return <Loading />
  if (offices.error) return <CustomerError error={offices.error} onRetry={() => void offices.refetch()} />
  if (list.length === 0) return <OfficeRequest />
  if (single) return choose.error ? <CustomerError error={choose.error} onRetry={() => choose.mutate(single)} /> : <Loading />

  return (
    <>
      <Section title={t('custChooseOffice')}>
        <ul className="divide-y divide-tg-line">
          {list.map((office) => (
            <li key={office.id}>
              <button
                type="button"
                className="flex min-h-11 w-full items-center justify-between gap-3 py-3 text-left aria-pressed:font-bold aria-pressed:text-tg-link"
                aria-pressed={current?.id === office.id}
                disabled={choose.isPending}
                onClick={() => choose.mutate(office)}
              >
                <span className="min-w-0 flex-1 break-words">
                  {officeLabel(office.name, office.floorNote)}
                  {office.address && <small className="text-[13px] text-tg-hint"> · {office.address}</small>}
                </span>
                <small className="text-[13px] text-tg-hint">{t('custDeliveryFee', { sum: money(office.deliveryFee) })}</small>
              </button>
            </li>
          ))}
        </ul>
        <CustomerError error={choose.error} />
        {!missing && (
          <Button variant="link" onClick={() => setMissing(true)}>
            {t('custNoOffice')}
          </Button>
        )}
      </Section>
      {missing && <OfficeRequest />}
    </>
  )
}

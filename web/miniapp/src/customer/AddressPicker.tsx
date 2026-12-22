import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import type { Ref } from 'react'
import type * as Api from '../api/contract.generated.ts'
import type { CustomerAddress, CustomerMe } from '../api/customerTypes.ts'
import { useSave } from '../api/useSave.ts'
import { km } from '../delivery/terms.ts'
import { t } from '../i18n/index.ts'
import { addressTitle } from '../ui/address.ts'
import { Button, Loading, Section } from '../ui/ui.tsx'
import { customerKeys, useCustomerAddresses } from './queries.ts'
import { useCustomerSession } from './routes.ts'
import { CustomerError, LoadError } from './ui.tsx'

type Props = {
  /** The selected address (highlighted). */
  current: CustomerAddress | null
  /** Onboarding: a group with one shared address picks it without asking (when the customer has none of their own). */
  autoSelectSingle?: boolean
  /** Picks for one order only (the cart); without it the pick becomes the profile's default. */
  onSelect?: (address: CustomerAddress) => void
  onChosen?: () => void
  /** "Yangi manzil qo'shish": the map and the form. */
  onAddNew: () => void
  /** Told when the list turns out empty (onboarding then opens the form at once). */
  onEmpty?: () => void
  /** Inside a card already (the cart): no card of its own, only a small heading. */
  bare?: boolean
  /** The small heading of `bare`: takes the focus when the list opens in place of a button. */
  headingRef?: Ref<HTMLHeadingElement>
}

/**
 * The customer's addresses to order to: their own personal ones, their default, and the shared addresses linked to
 * the group they came from (signed group ref). The cook's other shared addresses are never listed.
 */
export function AddressPicker({ current, autoSelectSingle = false, onSelect, onChosen, onAddNew, onEmpty, bare = false, headingRef }: Props) {
  const { api, launch } = useCustomerSession()
  const client = useQueryClient()
  const addresses = useCustomerAddresses(launch.groupRef)
  const choose = useSave(
    (address: CustomerAddress) => api.patch<CustomerMe>('/api/customer/profile', { addressId: address.id, group: launch.groupRef } satisfies Api.CustomerProfilePatch),
    [],
    (me) => {
      client.setQueryData(customerKeys.me, me)
      void client.invalidateQueries({ queryKey: customerKeys.menus })
      void client.invalidateQueries({ queryKey: ['customer', 'addresses'] })
      onChosen?.()
    },
  )
  const pick = (address: CustomerAddress) => {
    if (onSelect) {
      onSelect(address)
      onChosen?.()
    } else choose.mutate(address)
  }

  const list = addresses.data
  const single = autoSelectSingle && list?.length === 1 && list[0]!.kind === 'shared' ? list[0]! : null
  const autoChosen = useRef(false)
  useEffect(() => {
    if (!single || autoChosen.current) return
    autoChosen.current = true
    if (current?.id === single.id) onChosen?.()
    else choose.mutate(single)
  }, [single, current, choose, onChosen])

  const empty = list?.length === 0
  useEffect(() => {
    if (empty) onEmpty?.()
  }, [empty, onEmpty])

  if (addresses.isPending) return <Loading />
  if (!list) return <LoadError query={addresses} />
  if (single) return choose.error ? <CustomerError error={choose.error} onRetry={() => choose.mutate(single)} /> : <Loading />

  const body = (
    <>
      <ul className="divide-y divide-tg-line">
        {list.map((address) => (
          <li key={address.id}>
            <button
              type="button"
              className="grid min-h-11 w-full grid-cols-[minmax(0,1fr)_auto] items-center gap-x-3 gap-y-0.5 rounded-control px-1 py-3 text-left aria-pressed:bg-tg-button/10"
              aria-pressed={current?.id === address.id}
              disabled={choose.isPending}
              onClick={() => pick(address)}
            >
              <b className="break-words">{addressTitle(address.name, address.floor)}</b>
              <small className="row-span-2 self-center whitespace-nowrap text-right text-[13px] text-tg-hint">
                {address.distanceKm != null ? t('custDistanceKm', { km: km(address.distanceKm, true) }) : null}
              </small>
              {address.addressText && <span className="break-words text-sm text-tg-hint">{address.addressText}</span>}
            </button>
          </li>
        ))}
      </ul>
      <CustomerError error={choose.error} />
      <Button variant="link" onClick={onAddNew}>
        {t('custNewAddress')}
      </Button>
    </>
  )

  if (bare) {
    return (
      <div className="mt-2 border-t border-tg-line pt-3">
        <h3 ref={headingRef} tabIndex={-1} className="mb-1 font-bold">
          {t('custChooseAddress')}
        </h3>
        {body}
      </div>
    )
  }

  return <Section title={t('custChooseAddress')}>{body}</Section>
}

import { useState } from 'react'
import { money } from '../../format.ts'
import { listClass, rowButtonClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen } from '../../ui/ui.tsx'
import { useOffices } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/** Ofislar (SPEC "Oshpaz paneli" 7). Archived offices are kept: orders point at them. */
export function OfficesScreen() {
  const navigation = useNavigation()
  const [active, setActive] = useState(true)
  const offices = useOffices(active)

  return (
    <Screen title={t('officesTitle')} actions={<Button onClick={() => navigation.push({ name: 'office' })}>{t('addOffice')}</Button>}>
      <Button variant="link" onClick={() => setActive(!active)}>
        {active ? t('showArchived') : t('showActive')}
      </Button>
      {offices.isPending && <Loading />}
      <ErrorText error={offices.error} onRetry={() => void offices.refetch()} />
      {offices.data && offices.data.length === 0 && <Empty text={t('empty')} />}
      <ul className={listClass}>
        {offices.data?.map((office) => (
          <li key={office.id}>
            <button type="button" className={rowButtonClass} onClick={() => navigation.push({ name: 'office', id: office.id })}>
              <span>
                {office.name}
                {office.address && (
                  <>
                    <br />
                    <small className="text-[13px] text-tg-hint">{office.address}</small>
                  </>
                )}
              </span>
              <span>{t('sum', { sum: money(office.deliveryFee) })}</span>
            </button>
          </li>
        ))}
      </ul>
    </Screen>
  )
}

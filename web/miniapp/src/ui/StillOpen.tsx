import type * as Api from '../api/contract.generated.ts'
import { date as formatDate, money } from '../format.ts'
import { t } from '../i18n/index.ts'

const sentence = ({ kind, amount, date }: Api.ForgetBlocker) =>
  t(`forget_${kind}`, { sum: t('sum', { sum: money(amount ?? 0) }), date: date ? formatDate(date) : '' })

/**
 * Why a customer's data cannot be erased yet (SPEC "Boshqa qoidalar"), a sentence each: "Malika: 45 000 so'm to'lanmagan".
 * `ofCook`: the cook reads it about their own customer, so it names no cook.
 */
export function StillOpen({ blockers, ofCook = false }: { blockers: Api.ForgetBlocker[]; ofCook?: boolean }) {
  return (
    <div role="alert" className="my-3 rounded-control bg-tg-danger/10 px-4 py-3 text-tg-danger-ink">
      <p className="font-semibold">{t('code_forget_blocked')}</p>
      <ul className="mt-1 grid gap-1">
        {blockers.map((blocker, index) => (
          <li key={index} className="min-w-0 break-words">
            {ofCook ? sentence(blocker) : `${blocker.cook}: ${sentence(blocker)}`}
          </li>
        ))}
      </ul>
    </div>
  )
}

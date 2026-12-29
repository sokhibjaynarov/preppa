import type { ReactNode } from 'react'
import { useState } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { summaryLines } from '../delivery/terms.ts'
import { formatPeriod, time } from '../format.ts'
import { currentLanguage, languages, t } from '../i18n/index.ts'
import type { Language } from '../i18n/index.ts'
import { BonusBanner } from '../ui/bonus.tsx'
import { commonBonuses } from '../ui/bonusText.ts'
import { buttonClass, isGone } from '../ui/helpers.ts'
import { useScreenHeading } from '../ui/focus.ts'
import { menuDayLabel } from '../ui/menuDay.ts'
import { AllDishes, MenuList } from './MenuList.tsx'
import { LoadFailed, Message, OrderBar, TelegramHelp } from './parts.tsx'
import { useDishes, useMenu } from './queries.ts'
import { s } from './texts.ts'
import { deadlineText } from './words.ts'

const DAY = 'day'

/** The day of the address (`?day=2026-12-30`), so a day can be sent to somebody and stays after a dish was looked at. */
function startDay(days: Api.StoreDay[]): number | null {
  const asked = new URLSearchParams(window.location.search).get(DAY)
  return (days.find((day) => day.date === asked) ?? days.find((day) => day.acceptingOrders) ?? days[0])?.id ?? null
}

export function LanguageSelect({ onChange }: { onChange: (language: Language) => void }) {
  return (
    <span className="relative inline-flex text-tg-button-text">
      {/* Without its native look: WebKit draws a light control under the white text. */}
      <select
        aria-label={s('language')}
        value={currentLanguage()}
        onChange={(event) => onChange(event.target.value as Language)}
        className="min-h-11 appearance-none rounded-control bg-tg-hero-to pr-9 pl-3 font-semibold"
      >
        {languages.map((language) => (
          <option key={language} value={language}>
            {t(`lang_${language}`)}
          </option>
        ))}
      </select>
      <svg aria-hidden viewBox="0 0 12 12" className="pointer-events-none absolute top-1/2 right-3 size-3 -translate-y-1/2" fill="none" stroke="currentColor" strokeWidth="2">
        <path d="M2 4l4 4 4-4" />
      </svg>
    </span>
  )
}

function Head({ store, language, children }: { store: Api.StoreResponse; language: ReactNode; children?: ReactNode }) {
  const heading = useScreenHeading()
  return (
    <header className={children ? 'store-head pb-0' : 'store-head'}>
      <div className="mb-6 flex items-start justify-between gap-4">
        {store.photoUrl ? <img src={store.photoUrl} alt="" width={160} height={160} className="size-20 rounded-card object-cover" /> : <span />}
        {language}
      </div>
      <h1 ref={heading} tabIndex={-1} className="store-name">{store.name}</h1>
      {store.about && <p className="mt-3 text-lg leading-snug">{store.about}</p>}
      {(store.district || store.instagramUrl) && (
        <p className="mt-2 flex flex-wrap items-center gap-x-5">
          {store.district && <span>{store.district}</span>}
          {store.instagramUrl && (
            <a href={store.instagramUrl} target="_blank" rel="noreferrer" className="inline-flex min-h-11 items-center font-semibold underline underline-offset-4">
              Instagram
            </a>
          )}
        </p>
      )}
      {children}
    </header>
  )
}

function Days({ days, today, picked, onPick }: { days: Api.StoreDay[]; today: string; picked: number | null; onPick: (day: Api.StoreDay) => void }) {
  return (
    <nav aria-label={t('menuDays')} className="mt-5">
      <ul className="-mx-5 flex overflow-x-auto px-5">
        {days.map((day) => (
          <li key={day.id} className="shrink-0">
            <button type="button" className="store-tab" aria-current={day.id === picked ? 'true' : undefined} onClick={() => onPick(day)}>
              {menuDayLabel(day.date, today)}
            </button>
          </li>
        ))}
      </ul>
    </nav>
  )
}

/** The picked day: until when and when, what is on it, and the way to an open day when this one is closed. */
function Day({ store, day, onPick }: { store: Api.StoreResponse; day: Api.StoreDay; onPick: (day: Api.StoreDay) => void }) {
  const menu = useMenu(day.id)
  const next = store.days.find((other) => other.acceptingOrders && other.id !== day.id)
  const shown = isGone(menu.error) ? undefined : menu.data
  return (
    <section aria-labelledby="day">
      <h2 id="day" className="text-3xl leading-tight font-extrabold tracking-tight">
        {formatPeriod('day', day.date, day.date)}
      </h2>
      <p className={`mt-1 text-lg ${day.acceptingOrders ? '' : 'font-semibold text-tg-danger'}`}>
        {!day.acceptingOrders ? t('acceptClosed') : day.orderUrl ? deadlineText(day.deadlineAt, store.today) : s('noOrders')}
      </p>
      {shown?.deliveryFrom && shown.deliveryTo && <p>{t('custDelivery', { from: time(shown.deliveryFrom), to: time(shown.deliveryTo) })}</p>}
      {!day.acceptingOrders && next && (
        <button type="button" className={`${buttonClass('secondary')} mt-3`} onClick={() => onPick(next)}>
          {t('custGoDay', { date: formatPeriod('day', next.date, next.date) })}
        </button>
      )}
      {shown && (
        <div className="mt-4">
          <BonusBanner names={commonBonuses(shown.items)} />
        </div>
      )}
      {shown ? <MenuList menu={shown} /> : isGone(menu.error) ? <Message title={t('custMenuGone')} /> : menu.error ? <LoadFailed error={menu.error} onRetry={() => void menu.refetch()} /> : <p className="py-8 text-tg-hint">{t('loading')}</p>}
    </section>
  )
}

export function HomePage({ store, onLanguage }: { store: Api.StoreResponse; onLanguage: (language: Language) => void }) {
  const [picked, setPicked] = useState(() => startDay(store.days))
  const dishes = useDishes()
  const day = store.days.find((candidate) => candidate.id === picked) ?? store.days[0]

  const pick = (next: Api.StoreDay) => {
    setPicked(next.id)
    window.history.replaceState(window.history.state, '', `?${DAY}=${next.date}`)
  }

  return (
    <>
      <Head store={store} language={<LanguageSelect onChange={onLanguage} />}>
        {store.days.length > 0 && <Days days={store.days} today={store.today} picked={day?.id ?? null} onPick={pick} />}
      </Head>
      <main className="mx-auto max-w-250 px-5 pt-6 pb-10">
        {day ? <Day key={day.id} store={store} day={day} onPick={pick} /> : <Message title={t('noMenuToday')} text={t('custMenuSoon')} />}
        <section aria-labelledby="delivery" className="mt-10 grid gap-1 rounded-card bg-tg-section p-5">
          <h2 id="delivery" className="text-xl font-extrabold tracking-tight">
            {s('delivery')}
          </h2>
          {summaryLines(store.delivery).map((line) => (
            <p key={line}>{line}</p>
          ))}
          {store.delivery.pickup && <p className="text-tg-hint">{s('pickupPlace')}</p>}
        </section>
        {dishes.data && dishes.data.length > 0 && <AllDishes dishes={dishes.data} />}
        {day?.orderUrl && store.botUsername && (
          <div className="mt-10">
            <TelegramHelp url={day.orderUrl} bot={store.botUsername} />
          </div>
        )}
      </main>
      {day?.orderUrl && <OrderBar url={day.orderUrl} />}
    </>
  )
}

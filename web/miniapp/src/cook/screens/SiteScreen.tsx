import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useId, useState } from 'react'
import type { CookSite, CookSiteInput, SiteAccent } from '../../api/types.ts'
import { date, tashkentToday } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { openExternalLink, useMainButton } from '../../telegram/sdk.ts'
import { copyText } from '../../ui/copy.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { sideBySide } from '../../ui/tokens.ts'
import { Button, Check, ErrorText, Field, FieldProblem, LoadError, Loading, SaveBar, Screen, Section, Status, TextArea } from '../../ui/ui.tsx'
import { limits } from '../limits.ts'
import { keys, useSave, useSite, useSiteName } from '../queries.ts'
import { useApi } from '../routes.ts'

/** Written out: Tailwind finds only whole class names. */
const accents: { value: SiteAccent; swatch: string }[] = [
  { value: 'berry', swatch: 'bg-site-berry' },
  { value: 'orange', swatch: 'bg-site-orange' },
  { value: 'green', swatch: 'bg-site-green' },
  { value: 'teal', swatch: 'bg-site-teal' },
  { value: 'blue', swatch: 'bg-site-blue' },
  { value: 'plum', swatch: 'bg-site-plum' },
]

/** The server's rule for a name (`SiteSlug.IsValid`). */
const isName = (name: string) => /^[a-z][a-z0-9-]{1,28}[a-z0-9]$/.test(name) && !name.includes('--')

/** Asked once the typing has stopped. */
const NAME_PAUSE_MS = 400

function usePaused(value: string): string {
  const [paused, setPaused] = useState(value)
  useEffect(() => {
    const timer = setTimeout(() => setPaused(value), NAME_PAUSE_MS)
    return () => clearTimeout(timer)
  }, [value])
  return paused
}

/** The open site's address, to copy into Instagram, and a look at it. */
function SiteLink({ address, url }: { address: string; url: string }) {
  const [copied, setCopied] = useState<boolean | null>(null)
  return (
    <Section>
      <p className="mb-3 font-bold">{address}</p>
      <div className={sideBySide}>
        <Button variant="primary" onClick={() => void copyText(url).then(setCopied)}>
          {t('copyLink')}
        </Button>
        <Button onClick={() => openExternalLink(url)}>{t('siteView')}</Button>
      </div>
      <Status text={copied === null ? null : t(copied ? 'courierCopied' : 'courierCopyFailed')} />
    </Section>
  )
}

function ColorPicker({ value, onChange }: { value: SiteAccent; onChange: (accent: SiteAccent) => void }) {
  const name = useId()
  return (
    <fieldset>
      <legend className="mb-2 font-semibold">{t('siteColor')}</legend>
      <div className={sideBySide}>
        {accents.map((accent) => (
          <label
            key={accent.value}
            className="flex min-h-11 cursor-pointer items-center gap-2 rounded-control border border-tg-line bg-tg-bg px-3 py-2 wrap-normal has-checked:border-tg-button has-checked:bg-tg-button/10 has-focus-visible:outline-2 has-focus-visible:outline-tg-link"
          >
            <input type="radio" name={name} className="size-5 shrink-0 accent-tg-button" checked={value === accent.value} onChange={() => onChange(accent.value)} />
            <span aria-hidden="true" className={`size-5 shrink-0 rounded-full ${accent.swatch}`} />
            {t(`siteColor_${accent.value}`)}
          </label>
        ))}
      </div>
    </fieldset>
  )
}

function SiteForm({ site, hostSuffix }: { site: CookSite; hostSuffix: string }) {
  const api = useApi()
  const client = useQueryClient()
  const [enabled, setEnabled] = useState(site.enabled)
  const [name, setName] = useState(site.slug ?? site.suggestion ?? '')
  const [about, setAbout] = useState(site.about ?? '')
  const [instagram, setInstagram] = useState(site.instagram ?? '')
  const [accent, setAccent] = useState(site.accent)
  const lockedUntil = site.slugLockedUntil
  // Locked, also by a change on another phone: the site's own name, whatever was typed here, or no save would pass.
  const shownName = lockedUntil !== null && site.slug !== null ? site.slug : name
  const typed = shownName.trim().toLowerCase()

  // A name that is the site's already, or cannot be one, is not asked about.
  const paused = usePaused(typed)
  const isNew = typed !== site.slug
  const asked = useSiteName(paused, isNew && paused === typed && isName(typed))
  const answer = isNew && paused === typed ? asked.data : undefined

  const put = async () => {
    const input: CookSiteInput = { slug: typed, enabled, about: about.trim() || null, instagram: instagram.trim() || null, accent }
    const saved = await api.put<CookSite>('/api/cook/site', input)
    client.setQueryData(keys.site, saved)
    return saved
  }
  const save = useSave(
    put,
    [keys.site],
    // As the server keeps them: the name out of a pasted profile link, small letters.
    (saved) => {
      setName(saved.slug ?? '')
      setAbout(saved.about ?? '')
      setInstagram(saved.instagram ?? '')
    },
    { done: 'saved', staleOn: ['slug_taken', 'slug_locked'] },
  )
  const nameProblem = !isName(typed)
    ? t('fieldSiteName')
    : answer?.state === 'taken'
      ? t('code_slug_taken')
      : answer?.state === 'reserved'
        ? t('code_slug_reserved')
        : null
  const check = useFormCheck({ name: nameProblem }, save.error)
  const refused = fieldRefusal(save.error)
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const suggestion = answer?.suggestion

  return (
    <>
      {site.enabled && site.url && <SiteLink address={`${site.slug}${hostSuffix}`} url={site.url} />}
      <form
        ref={check.form}
        noValidate
        onSubmit={(event) => {
          event.preventDefault()
          submit()
        }}
      >
        <Section>
          <p className="mb-3">{t('siteIntro')}</p>
          <p className="mb-2 text-sm">{t('sitePublic')}</p>
          <p className="mb-3 text-sm">{t('siteHidden')}</p>
          <Check label={t('siteEnable')} checked={enabled} onChange={setEnabled} />
        </Section>
        <Section>
          <Field
            label={t('siteName')}
            value={shownName}
            maxLength={30}
            autoCapitalize="none"
            autoCorrect="off"
            autoComplete="off"
            spellCheck={false}
            disabled={lockedUntil !== null}
            onChange={(event) => setName(event.target.value)}
            hint={lockedUntil !== null ? t('siteNameLocked', { date: date(tashkentToday(new Date(lockedUntil))) }) : isNew && site.slug !== null ? t('siteNameMoves') : undefined}
            // A name somebody has is said at once; a half-typed one only when saving.
            error={(answer ? nameProblem : check.problem('name')) ?? refused('slug')}
          />
          <p aria-live="polite" className="mb-3 text-sm wrap-anywhere">
            {answer?.state === 'free' || answer?.state === 'yours' ? t('siteNameFree', { address: `${typed}${hostSuffix}` }) : null}
          </p>
          {suggestion && (
            <div className="mb-3">
              <Button onClick={() => setName(suggestion)}>{t('siteNameUse', { name: suggestion })}</Button>
            </div>
          )}
          <TextArea label={t('siteAbout')} value={about} maxLength={limits.siteAbout} onChange={setAbout} error={refused('about')} />
          <Field
            label={t('siteInstagram')}
            value={instagram}
            placeholder="@"
            autoCapitalize="none"
            autoCorrect="off"
            autoComplete="off"
            spellCheck={false}
            onChange={(event) => setInstagram(event.target.value)}
            error={refused('instagram')}
          />
          <ColorPicker value={accent} onChange={setAccent} />
          <FieldProblem text={refused('accent')} />
        </Section>
        <ErrorText error={save.error} />
        {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      </form>
    </>
  )
}

/** "Saytim" (21-qadam, docs/superpowers/specs/2026-12-29-cook-site.md): the cook's public page with the menu. */
export function SiteScreen() {
  const site = useSite()
  return (
    <Screen title={t('siteTitle')}>
      {site.isPending && <Loading />}
      <LoadError query={site} />
      {site.data?.hostSuffix && <SiteForm site={site.data} hostSuffix={site.data.hostSuffix} />}
    </Screen>
  )
}

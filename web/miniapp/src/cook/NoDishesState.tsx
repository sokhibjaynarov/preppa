import { t } from '../i18n/index.ts'
import { Icon } from '../ui/Icon.tsx'
import { Button, Section } from '../ui/ui.tsx'
import { useNavigation } from './routes.ts'

/** "Avval taom qo'shing": shown instead of copy and new menu while the catalog has no active dish. */
export function NoDishesState({ allArchived }: { allArchived: boolean }) {
  const navigation = useNavigation()
  return (
    <Section>
      <div className="flex flex-col items-center text-center">
        <span className="mb-3 grid size-14 place-items-center rounded-full bg-tg-button/10 text-tg-button" aria-hidden="true">
          <Icon name="dish" size={30} />
        </span>
        <b className="text-lg">{t('menuNeedsDishesTitle')}</b>
        <p className="mt-1 mb-4 text-sm text-tg-hint">{allArchived ? t('menuNeedsDishesArchivedHint') : t('menuNeedsDishesHint')}</p>
        <Button variant="primary" block onClick={() => navigation.push({ name: 'dish' })}>
          {t('addDish')}
        </Button>
      </div>
    </Section>
  )
}

import { useQueryClient } from '@tanstack/react-query'
import { ApiError } from '../../api/client.ts'
import type { CopiedMenu } from '../../api/types.ts'
import { addDays, date, tashkentToday, time } from '../../format.ts'
import { StatusPill } from '../../ui/display.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { t } from '../../i18n/index.ts'
import { Button, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { keys, useMenus, useSave } from '../queries.ts'
import { useDishCatalog } from '../dishCatalog.ts'
import { NoDishesState } from '../NoDishesState.tsx'
import { useApi, useNavigation } from '../routes.ts'
import { menuTone } from './orderTones.ts'

/**
 * Menyu list (SPEC "Oshpaz paneli" 4). "Oxirgi menyuni nusxalash" makes tomorrow's draft from the latest menu and
 * opens it with the old groups ticked, so copy + publish is two taps. With no active dish the "Avval taom qo'shing" card
 * stands in for both buttons (spec "Taom yo'q bo'lsa menyu yaratilmaydi"); the old menus stay listed below it.
 */
export function MenusScreen() {
  const api = useApi()
  const navigation = useNavigation()
  const menus = useMenus()
  const catalog = useDishCatalog()
  const client = useQueryClient()
  const copy = useSave(
    () =>
      api.post<CopiedMenu>('/api/cook/menus/copy-last', { date: addDays(tashkentToday(), 1) }).catch((error: unknown) => {
        // The cached catalog was stale (the last dish archived elsewhere): reload it, so the card replaces the buttons.
        if (error instanceof ApiError && error.code === 'no_dishes') void client.invalidateQueries({ queryKey: ['dishes'] })
        throw error
      }),
    [keys.menus, keys.start],
    (copied) => navigation.push({ name: 'menu', id: copied.menu.id, groupIds: copied.groupIds }),
  )

  const existing = copy.error instanceof ApiError && copy.error.code === 'menu_exists' ? Number(copy.error.body.existingMenuId) : null

  return (
    <Screen title={t('menusTitle')}>
      {catalog.active.isPending && <Loading />}
      <ErrorText error={catalog.active.error} onRetry={() => void catalog.active.refetch()} />
      {catalog.none && <NoDishesState allArchived={catalog.allArchived} />}
      {catalog.active.data && catalog.active.data.length > 0 && (
        <Section>
          {/* Stacked, both the full width of the card, the same height and radius: a content-wide second button looked off. */}
          <div className="mb-3 grid gap-2">
            <Button variant="primary" block onClick={() => copy.mutate(undefined)} busy={copy.isPending}>
              {t('copyLast')}
            </Button>
            <Button block onClick={() => navigation.push({ name: 'menu-new' })}>
              {t('newMenu')}
            </Button>
          </div>
          {/* Below the buttons: the list may answer later, and nothing above them may move under a finger. */}
          {menus.data && menus.data.length === 0 && <p className="mb-3 text-center text-tg-hint">{t('menusEmpty')}</p>}
          {copy.error instanceof ApiError && copy.error.code === 'no_previous_menu' ? (
            <p role="alert">{t('code_no_previous_menu')}</p>
          ) : existing ? (
            <p role="alert">
              {t('code_menu_exists')} <Button variant="link" onClick={() => navigation.push({ name: 'menu', id: existing })}>{t('editMenu')}</Button>
            </p>
          ) : (
            <ErrorText error={copy.error} />
          )}
        </Section>
      )}
      {menus.isPending && <Loading />}
      <ErrorText error={menus.error} onRetry={() => void menus.refetch()} />
      {/* After the card above has its place, or its arrival would push the rows down. */}
      {!catalog.active.isPending && menus.data && menus.data.length > 0 && (
        <List>
          {menus.data.map((menu) => (
            <RowButton
              key={menu.id}
              title={date(menu.date)}
              subtitle={time(menu.deadlineAt)}
              end={<StatusPill tone={menuTone[menu.status]}>{t(`status_${menu.status}`)}</StatusPill>}
              onClick={() => navigation.push({ name: 'menu', id: menu.id })}
            />
          ))}
        </List>
      )}
    </Screen>
  )
}

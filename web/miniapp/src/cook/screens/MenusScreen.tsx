import { ApiError } from '../../api/client.ts'
import type { CopiedMenu } from '../../api/types.ts'
import { addDays, date, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { keys, useMenus, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

/**
 * Menyu list (SPEC "Oshpaz paneli" 4). "Oxirgi menyuni nusxalash" makes tomorrow's draft from the latest menu and
 * opens it with the old groups ticked, so copy + publish is two taps.
 */
export function MenusScreen() {
  const api = useApi()
  const navigation = useNavigation()
  const menus = useMenus()
  const copy = useSave(
    () => api.post<CopiedMenu>('/api/cook/menus/copy-last', { date: addDays(tashkentToday(), 1) }),
    [keys.menus, keys.start],
    (copied) => navigation.push({ name: 'menu', id: copied.menu.id, groupIds: copied.groupIds }),
  )

  const existing = copy.error instanceof ApiError && copy.error.code === 'menu_exists' ? Number(copy.error.body.existingMenuId) : null

  return (
    <Screen title={t('menusTitle')}>
      <Section>
        <div className="screen-actions">
          <Button variant="primary" onClick={() => copy.mutate(undefined)} busy={copy.isPending}>
            {t('copyLast')}
          </Button>
          <Button onClick={() => navigation.push({ name: 'menu-new' })}>{t('newMenu')}</Button>
        </div>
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
      {menus.isPending && <Loading />}
      <ErrorText error={menus.error} onRetry={() => void menus.refetch()} />
      {menus.data && menus.data.length === 0 && <Empty text={t('empty')} />}
      {menus.data && menus.data.length > 0 && (
        <ul className="list">
          {menus.data.map((menu) => (
            <li key={menu.id}>
              <button type="button" className="row-button" onClick={() => navigation.push({ name: 'menu', id: menu.id })}>
                <span>{date(menu.date)}</span>
                <span className="muted">
                  {t(`status_${menu.status}`)} · {time(menu.deadlineAt)}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </Screen>
  )
}

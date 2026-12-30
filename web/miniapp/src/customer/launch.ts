import { readSession, writeSession } from './storage.ts'

/** What the customer app was opened with: the group post's menu and group, or the bot's /orders button. */
export type CustomerLaunch = {
  /** The menu to open; null opens today's menu. */
  menuId: number | null
  /**
   * The signed group ref (`<groupId>_<16 hex>`) of the group post the customer came from: only that group's addresses
   * are offered. Opaque here; the server checks the signature.
   */
  groupRef: string | null
  /**
   * `orders` opens "Buyurtmalarim" (the bot's /orders button); `location` a new address, after the map fallback's
   * location reached the bot (its "Mini App'ga qaytish" button).
   */
  page: 'orders' | 'location' | null
  /** The token of the cart filled on the cook's site (21-qadam), until this session has taken it over. */
  webCart: string | null
}

const GROUP_REF = /^\d{1,19}_[0-9a-f]{16}$/
const START_PARAM = /^m_(\d{1,19})(?:_g_(\d{1,19}_[0-9a-f]{16}))?$/
const WEB_CART = /^[A-Za-z0-9_-]{22}$/
const WEB_CART_PARAM = /^w_([A-Za-z0-9_-]{22})$/

const takenKey = (botId: number | null) => `preppa.webCart.${botId ?? 0}`

/** The site's cart is in this phone's cart now: a reload must not put it over what the customer changed since. */
export function markWebCartTaken(botId: number | null, token: string, menuId: number): void {
  writeSession(takenKey(botId), `${token} ${menuId}`)
}

function positiveId(value: string | null | undefined): number | null {
  if (!value || !/^[1-9]\d*$/.test(value)) return null
  const id = Number(value)
  return Number.isSafeInteger(id) ? id : null
}

/**
 * Reads `start_param` (`m_<menuId>`, `m_<menuId>_g_<groupRef>` or `w_<token>`, from a Main Mini App link) or the query (`m`,
 * `g`, `w`, `p`, from a bot's web_app button). The group belongs to this launch only (SPEC "Mijoz Mini App'i" 2): opened without
 * one (e.g. from /menu or /orders), the app offers no address list, and a group an earlier launch may have left in
 * sessionStorage is removed.
 */
export function parseLaunch(search: string, startParam: string | null, botId: number | null): CustomerLaunch {
  const query = new URLSearchParams(search)
  let menuId = positiveId(query.get('m'))
  let groupRef = query.get('g')
  const match = startParam ? START_PARAM.exec(startParam) : null
  if (match) {
    menuId = positiveId(match[1]) ?? menuId
    groupRef = match[2] ?? groupRef
  }

  if (botId !== null) writeSession(`preppa.group.${botId}`, null)
  if (groupRef !== null && !GROUP_REF.test(groupRef)) groupRef = null

  let webCart = (startParam && WEB_CART_PARAM.exec(startParam)?.[1]) || query.get('w')
  if (webCart !== null && !WEB_CART.test(webCart)) webCart = null
  const [takenToken, takenMenu] = (readSession(takenKey(botId)) ?? '').split(' ')
  if (webCart !== null && webCart === takenToken) {
    webCart = null
    menuId = positiveId(takenMenu) ?? menuId
  }

  const page = query.get('p')
  return { menuId, groupRef, page: page === 'orders' || page === 'location' ? page : null, webCart }
}

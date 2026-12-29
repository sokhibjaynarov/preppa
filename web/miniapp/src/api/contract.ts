// The hand-written types of the API against the API's own description (contract.generated.ts), checked by `tsc -b` in
// `npm run build`. The app never imports this file. An error here names the type and the field: change the type (and the
// code that relies on it), or the C# record when that is the wrong one. How to: web/scripts/contract-check.ts.
import type { Answer, Body, Check } from '../../../scripts/contract-check.ts'
import type * as Auth from '../auth/authApi.ts'
import type * as Links from '../cook/courierTypes.ts'
import type * as Courier from '../courier/types.ts'
import type * as Api from './contract.generated.ts'
import type * as Customer from './customerTypes.ts'
import type * as T from './types.ts'

// Sign-in. `impersonation` is put there by the app itself; `roles` is a list of texts in the API, and the app refuses a
// session with any other word in it (`isMiniAppSession`).
export type SignIn = [
  Check<Answer<'MiniAppSession', Omit<Auth.MiniAppSession, 'impersonation' | 'roles'>, Api.MiniAppLoginResponse>>,
  Check<Answer<'MiniAppSession', Omit<Auth.MiniAppSession, 'impersonation' | 'roles'>, Api.ImpersonationTokenResponse>>,
  Check<Answer<'ImpersonationInfo', Auth.ImpersonationInfo, Api.ImpersonationTokenResponse>>,
]

export type Dishes = [
  Check<Answer<'DishCategory', T.DishCategory, Api.DishCategory>>,
  Check<Answer<'Dish', T.Dish, Api.DishResponse>>,
  Check<Body<'DishInput', T.DishInput, Api.DishRequest>>,
  Check<Answer<'DishSetItem', T.DishSetItem, Api.SetItemResponse>>,
  Check<Answer<'DishSet', T.DishSet, Api.SetResponse>>,
  Check<Body<'DishSetInput', T.DishSetInput, Api.SetRequest>>,
  Check<Answer<'SetComponent', T.SetComponent, Api.MenuSetComponentResponse>>,
]

export type Bonuses = [
  Check<Answer<'Bonus', T.Bonus, Api.BonusResponse>>,
  Check<Answer<'MenuBonus', T.MenuBonus, Api.MenuBonusResponse>>,
  Check<Answer<'BonusDefaults', T.BonusDefaults, Api.BonusDefaultsResponse>>,
  Check<Answer<'BonusCount', T.BonusCount, Api.SummaryBonusLine>>,
]

export type Menus = [
  Check<Answer<'MenuSellMode', T.MenuSellMode, Api.MenuSellMode>>,
  Check<Answer<'MenuStatus', T.MenuStatus, Api.MenuStatus>>,
  Check<Answer<'MenuPostStatus', T.MenuPostStatus, Api.MenuPostStatus>>,
  Check<Answer<'MenuPostReason', T.MenuPostReason, Api.MenuPostReason>>,
  Check<Answer<'MenuItemKind', T.MenuItemKind, Api.MenuItemKind>>,
  Check<Answer<'MenuItem', T.MenuItem, Api.MenuItemResponse>>,
  Check<Answer<'MenuPost', T.MenuPost, Api.MenuPostResponse>>,
  Check<Answer<'Menu', T.Menu, Api.MenuResponse>>,
  Check<Answer<'MenuListItem', T.MenuListItem, Api.MenuListItem>>,
  Check<Answer<'CopiedMenu', T.CopiedMenu, Api.CopiedMenuResponse>>,
  Check<Body<'MenuItemInput', T.MenuItemInput, Api.MenuItemRequest>>,
  Check<Body<'MenuInput', T.MenuInput, Api.MenuRequest>>,
]

export type Addresses = [
  Check<Answer<'AddressKind', T.AddressKind, Api.AddressKind>>,
  Check<Answer<'Address', T.Address, Api.AddressResponse>>,
  Check<Body<'AddressInput', T.AddressInput, Api.AddressRequest>>,
  Check<Body<'AddressFields', T.AddressFields, Api.AddressFields>>,
  Check<Answer<'PersonalAddress', T.PersonalAddress, Api.PersonalAddressResponse>>,
  Check<Answer<'AddressSnapshot', T.AddressSnapshot, Api.CustomerOrderAddress>>,
  Check<Answer<'CookOrderAddress', T.CookOrderAddress, Api.CookOrderAddress>>,
  Check<Answer<'LocationRequestState', T.LocationRequestState, Api.LocationRequestResponse>>,
  Check<Answer<'MapsConfig', T.MapsConfig, Api.MapsConfigResponse>>,
]

export type Delivery = [
  Check<Answer<'DeliveryPoint', T.DeliveryPoint, Api.DeliveryPoint>>,
  Check<Answer<'DeliveryMode', T.DeliveryMode, Api.DeliveryMode>>,
  Check<Answer<'OrderFulfillment', T.OrderFulfillment, Api.OrderFulfillment>>,
  Check<Answer<'DeliveryPickup', T.DeliveryPickup, Api.DeliveryPickup>>,
  Check<Answer<'DeliveryTerms', T.DeliveryTerms, Api.DeliveryTermsResponse>>,
  Check<Body<'DeliveryTermsInput', T.DeliveryTermsInput, Api.DeliveryTermsRequest>>,
]

export type GroupsAndSettings = [
  Check<Answer<'Language', T.Language, Api.Language>>,
  Check<Answer<'Group', T.Group, Api.CookGroupResponse>>,
  Check<Answer<'StartChecklist', T.StartChecklist, Api.StartChecklistResponse>>,
  Check<Answer<'CookSettings', T.CookSettings, Api.CookSettingsResponse>>,
  Check<Body<'CookSettingsInput', T.CookSettingsInput, Api.CookSettingsRequest>>,
  Check<Answer<'SiteAccent', T.SiteAccent, Api.SiteAccent>>,
  Check<Answer<'CookSite', T.CookSite, Api.CookSiteResponse>>,
  Check<Body<'CookSiteInput', T.CookSiteInput, Api.CookSiteRequest>>,
  Check<Answer<'SiteName', T.SiteName, Api.SiteSlugResponse>>,
]

export type CustomersAndPayments = [
  Check<Answer<'Customer', T.Customer, Api.CookCustomerResponse>>,
  Check<Answer<'CookCustomerRow', T.CookCustomerRow, Api.CookCustomerListItem>>,
  Check<Answer<'UnpaidOrder', T.UnpaidOrder, Api.UnpaidOrderView>>,
  Check<Answer<'CustomerPayment', T.CustomerPayment, Api.PaymentView>>,
  Check<Answer<'CustomerDebtDetail', T.CustomerDebtDetail, Api.CustomerDebtDetail>>,
  Check<Body<'PaymentRequest', T.PaymentRequest, Api.RecordPaymentRequest>>,
  Check<Answer<'PaymentAllocation', T.PaymentAllocation, Api.AllocationView>>,
  Check<Answer<'PaymentRecorded', T.PaymentRecorded, Api.PaymentRecordedResponse>>,
]

export type Orders = [
  Check<Answer<'PaymentMethod', T.PaymentMethod, Api.OrderPaymentMethod>>,
  Check<Answer<'OrderStatus', T.OrderStatus, Api.OrderStatus>>,
  Check<Answer<'OrderItem', T.OrderItem, Api.OrderItemResponse>>,
  Check<Answer<'Order', T.Order, Api.CookOrderDetail>>,
  Check<Answer<'PlacedOrder', T.PlacedOrder, Api.PlacedOrderResponse>>,
  Check<Answer<'MenuOrders', T.MenuOrders, Api.MenuOrdersResponse>>,
  Check<Answer<'MarkedPaid', T.MarkedPaid, Api.MarkedPaidResponse>>,
]

export type Receipts = [
  Check<Answer<'ReceiptStatus', T.ReceiptStatus, Api.ReceiptStatus>>,
  Check<Answer<'CookReceipt', T.CookReceipt, Api.CookReceiptResponse>>,
  Check<Answer<'CookReceipts', T.CookReceipts, Api.CookReceiptsResponse>>,
]

export type TodayAndSummary = [
  Check<Answer<'Today', T.Today, Api.TodayResponse>>,
  Check<Answer<'UpcomingMenu', T.UpcomingMenu, Api.UpcomingMenu>>,
  Check<Answer<'SummaryLine', T.SummaryLine, Api.SummaryPackingLine>>,
  Check<Answer<'KitchenSource', T.KitchenSource, Api.SummaryKitchenSource>>,
  Check<Answer<'KitchenLine', T.KitchenLine, Api.SummaryKitchenLine>>,
  Check<Answer<'SoldSet', T.SoldSet, Api.SummarySetLine>>,
  Check<Answer<'SummaryOrder', T.SummaryOrder, Api.SummaryPackingOrder>>,
  Check<Answer<'SummaryAddress', T.SummaryAddress, Api.SummaryAddressResponse>>,
  Check<Answer<'MenuSummary', T.MenuSummary, Api.MenuSummaryResponse>>,
]

export type Reports = [
  Check<Answer<'ReportGranularity', T.ReportGranularity, Api.ReportGranularity>>,
  Check<Answer<'ReportBucket', T.ReportBucket, Api.ReportBucket>>,
  Check<Answer<'ReportDish', T.ReportDish, Api.ReportDish>>,
  Check<Answer<'ReportAddress', T.ReportAddress, Api.ReportAddress>>,
  Check<Answer<'ReportUnpaid', T.ReportUnpaid, Api.ReportUnpaid>>,
  Check<Answer<'CookReport', T.CookReport, Api.CookReport>>,
]

/** The cook's side of the courier: links and the cash to confirm. */
export type CourierLinks = [
  Check<Answer<'CourierLinkState', Links.CourierLinkState, Api.CourierLinkState>>,
  Check<Answer<'CookCourierAddress', Links.CookCourierAddress, Api.CookCourierAddressResponse>>,
  Check<Answer<'CookCourierPayment', Links.CookCourierPayment, Api.CookCourierPaymentResponse>>,
  Check<Answer<'CookCourierLink', Links.CookCourierLink, Api.CookCourierLinkResponse>>,
  Check<Answer<'CookCourierLinks', Links.CookCourierLinks, Api.CookCourierLinksResponse>>,
  Check<Answer<'CourierConfirmAll', Links.CourierConfirmAll, Api.CourierConfirmAllResponse>>,
]

/** The page the courier opens. */
export type CourierPage = [
  Check<Answer<'CourierPageData', Courier.CourierPageData, Api.CourierPageResponse>>,
  Check<Answer<'CourierStop', Courier.CourierStop, Api.CourierStopResponse>>,
  Check<Answer<'CourierOrder', Courier.CourierOrder, Api.CourierOrderResponse>>,
]

export type CustomerProfiles = [
  Check<Answer<'CustomerMe', Customer.CustomerMe, Api.CustomerMeResponse>>,
  Check<Answer<'CustomerProfile', Customer.CustomerProfile, Api.CustomerProfileResponse>>,
  Check<Body<'CustomerProfilePatch', Customer.CustomerProfilePatch, Api.CustomerProfilePatch>>,
  Check<Answer<'CustomerAddress', Customer.CustomerAddress, Api.CustomerAddressResponse>>,
  Check<Body<'CustomerAddressInput', Customer.CustomerAddressInput, Api.CustomerAddressRequest>>,
  Check<Answer<'CustomerDeliveryTerms', Customer.CustomerDeliveryTerms, Api.CustomerDeliveryTerms>>,
  Check<Answer<'CustomerPickup', Customer.CustomerPickup, Api.CustomerPickup>>,
  Check<Answer<'CustomerBalance', Customer.CustomerBalance, Api.CustomerBalanceResponse>>,
  Check<Answer<'PaymentCard', Customer.PaymentCard, Api.PaymentCardResponse>>,
]

export type CustomerMenus = [
  Check<Answer<'CustomerMenu', Customer.CustomerMenu, Api.CustomerMenuResponse>>,
  Check<Answer<'CustomerMenuItem', Customer.CustomerMenuItem, Api.CustomerMenuItemResponse>>,
  Check<Answer<'CustomerSetComponent', Customer.CustomerSetComponent, Api.CustomerSetComponent>>,
  Check<Answer<'CustomerMenuDay', Customer.CustomerMenuDay, Api.CustomerMenuDay>>,
  Check<Answer<'CustomerMenuDays', Customer.CustomerMenuDays, Api.CustomerMenuDaysResponse>>,
  Check<Answer<'CustomerDish', Customer.CustomerDish, Api.CustomerDishResponse>>,
]

export type CustomerOrders = [
  Check<Answer<'CustomerOrder', Customer.CustomerOrder, Api.CustomerOrderResponse>>,
  Check<Answer<'CustomerOrderItem', Customer.CustomerOrderItem, Api.CustomerOrderItemResponse>>,
  Check<Answer<'CustomerPlacedOrder', Customer.CustomerPlacedOrder, Api.CustomerPlacedOrderResponse>>,
  Check<Answer<'CustomerOrdersPage', Customer.CustomerOrdersPage, Api.CustomerOrdersPage>>,
  Check<Answer<'CustomerReceipt', Customer.CustomerReceipt, Api.CustomerReceiptResponse>>,
  Check<Answer<'ReceiptStatus', Customer.ReceiptStatus, Api.ReceiptStatus>>,
  Check<Body<'OrderLineInput', Customer.OrderLineInput, Api.OrderLineRequest>>,
]

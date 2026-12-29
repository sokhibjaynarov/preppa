// The hand-written types of the API against the API's own description (contract.generated.ts), checked by `tsc -b` in
// `npm run build`. The app never imports this file. An error here names the type and the field: change the type (and the
// code that relies on it), or the C# record when that is the wrong one. How to: web/scripts/contract-check.ts.
import type { Answer, Body, Check } from '../../../scripts/contract-check.ts'
import type * as Session from '../auth/session.ts'
import type * as Api from './contract.generated.ts'
import type * as Impersonation from './impersonation.ts'
import type * as T from './types.ts'

// `role` is a text in this answer: the panel refuses a session with any other word in it (`isAdminSession`).
export type SignIn = [
  Check<Answer<'AdminRole', Session.AdminRole, Api.AdminRole>>,
  Check<Answer<'AdminSession', Omit<Session.AdminSession, 'role'>, Api.AdminLoginResponse>>,
]

export type Dashboard = [
  Check<Answer<'DashboardKpis', T.DashboardKpis, Api.DashboardKpis>>,
  Check<Answer<'PlatformDay', T.PlatformDay, Api.PlatformDay>>,
  Check<Answer<'AttentionKind', T.AttentionKind, Api.AttentionKind>>,
  Check<Answer<'AttentionItem', T.AttentionItem, Api.AttentionItem>>,
  Check<Answer<'DashboardResponse', T.DashboardResponse, Api.DashboardResponse>>,
]

export type Cooks = [
  Check<Answer<'CookStatus', T.CookStatus, Api.CookStatus>>,
  Check<Answer<'CookListItem', T.CookListItem, Api.CookListItem>>,
  Check<Answer<'CookListResponse', T.CookListResponse, Api.CookListResponse>>,
  Check<Body<'CookListQuery', T.CookListQuery, Api.GetAdminCooksQuery>>,
  Check<Answer<'CookDetail', T.CookDetail, Api.CookDetailResponse>>,
  Check<Body<'UpdateCookRequest', T.UpdateCookRequest, Api.UpdateCookRequest>>,
  Check<Body<'ExtendTrialRequest', T.ExtendTrialRequest, Api.ExtendTrialRequest>>,
]

export type CookActivity = [
  Check<Answer<'MenuStatus', T.MenuStatus, Api.MenuStatus>>,
  Check<Answer<'ActivityDay', T.ActivityDay, Api.ActivityDay>>,
  Check<Answer<'ActivityMenu', T.ActivityMenu, Api.ActivityMenu>>,
  Check<Answer<'TopDish', T.TopDish, Api.TopDish>>,
  Check<Answer<'CookActivityResponse', T.CookActivityResponse, Api.CookActivityResponse>>,
]

export type CookBot = [
  Check<Answer<'CookBotStatus', T.CookBotStatus, Api.CookBotStatus>>,
  Check<Answer<'BotSetupStepKind', T.BotSetupStepKind, Api.BotSetupStepKind>>,
  Check<Answer<'BotSetupStep', T.BotSetupStep, Api.BotSetupStepDto>>,
  Check<Answer<'CookBot', T.CookBot, Api.CookBotDto>>,
  Check<Answer<'GroupBotStatus', T.GroupBotStatus, Api.GroupBotStatus>>,
  Check<Answer<'MenuPostStatus', T.MenuPostStatus, Api.MenuPostStatus>>,
  Check<Answer<'CookGroup', T.CookGroup, Api.CookGroupDto>>,
  Check<Answer<'CookBotResponse', T.CookBotResponse, Api.CookBotResponse>>,
]

export type CookSites = [
  Check<Answer<'SiteFunnel', T.SiteFunnel, Api.SiteFunnel>>,
  Check<Answer<'CookSite', T.CookSite, Api.AdminCookSiteResponse>>,
  Check<Body<'CookSiteUpdate', T.CookSiteUpdate, Api.AdminCookSiteRequest>>,
]

export type CookAddresses = [
  Check<Answer<'CookSharedAddress', T.CookSharedAddress, Api.CookSharedAddressDto>>,
  Check<Answer<'CookAddressesResponse', T.CookAddressesResponse, Api.CookAddressesResponse>>,
]

export type Invites = [
  Check<Answer<'InviteResponse', T.InviteResponse, Api.InviteResponse>>,
  Check<Answer<'ActiveInvite', T.ActiveInvite, Api.ActiveInviteDto>>,
  Check<Answer<'ActiveInvitesResponse', T.ActiveInvitesResponse, Api.ActiveInviteList>>,
  Check<Answer<'HandoverState', T.HandoverState, Api.HandoverStateResponse>>,
  Check<Answer<'HandoverLinkResponse', T.HandoverLinkResponse, Api.HandoverLinkResponse>>,
]

export type ActingAsTheCook = [
  Check<Body<'ImpersonationRequest', Impersonation.ImpersonationRequest, Api.ImpersonationStartRequest>>,
  Check<Answer<'ImpersonationResponse', Impersonation.ImpersonationResponse, Api.ImpersonationStartResponse>>,
]

export type Invoices = [
  Check<Answer<'InvoiceStatus', T.InvoiceStatus, Api.InvoiceStatus>>,
  Check<Answer<'InvoiceMethod', T.InvoiceMethod, Api.InvoicePaymentMethod>>,
  Check<Body<'PaymentMethod', T.PaymentMethod, Api.InvoicePaymentMethod>>,
  Check<Answer<'InvoiceListItem', T.InvoiceListItem, Api.InvoiceListItem>>,
  Check<Answer<'InvoiceListResponse', T.InvoiceListResponse, Api.InvoiceListResponse>>,
  Check<Body<'InvoiceListQuery', T.InvoiceListQuery, Api.GetAdminInvoicesQuery>>,
  Check<Answer<'InvoiceActionResponse', T.InvoiceActionResponse, Api.InvoiceResponse>>,
]

export type Billing = [
  Check<Answer<'Plan', T.Plan, Api.PlanResponse>>,
  Check<Body<'CreatePlanRequest', T.CreatePlanRequest, Api.CreatePlanRequest>>,
  Check<Body<'UpdatePlanRequest', T.UpdatePlanRequest, Api.UpdatePlanRequest>>,
  Check<Answer<'BillingSettings', T.BillingSettings, Api.BillingSettingsResponse>>,
  Check<Body<'BillingSettings', T.BillingSettings, Api.BillingSettingsRequest>>,
  Check<Answer<'BillingReportMonth', T.BillingReportMonth, Api.BillingReportMonth>>,
  Check<Answer<'BillingDebtor', T.BillingDebtor, Api.BillingDebtor>>,
  Check<Answer<'BillingReportResponse', T.BillingReportResponse, Api.BillingReportResponse>>,
]

export type Monitoring = [
  Check<Answer<'WebhookCheck', T.WebhookCheck, Api.WebhookCheckDto>>,
  Check<Answer<'WebhookMonitor', T.WebhookMonitor, Api.WebhookMonitorDto>>,
  Check<Answer<'RecurringJob', T.RecurringJob, Api.RecurringJobDto>>,
  Check<Answer<'OutboxState', T.OutboxState, Api.OutboxState>>,
  Check<Answer<'MonitoringResponse', T.MonitoringResponse, Api.MonitoringResponse>>,
  Check<Answer<'BotError', T.BotError, Api.BotErrorDto>>,
  Check<Answer<'BotErrorsResponse', T.BotErrorsResponse, Api.BotErrorPage>>,
  Check<Body<'BotErrorsQuery', T.BotErrorsQuery, Api.GetAdminBotErrorsQuery>>,
]

export type Audit = [
  Check<Answer<'AuditActorType', T.AuditActorType, Api.AuditActorType>>,
  Check<Answer<'AuditEntry', T.AuditEntry, Api.AuditItemDto>>,
  Check<Answer<'AuditResponse', T.AuditResponse, Api.AuditPage>>,
  Check<Body<'AuditQuery', T.AuditQuery, Api.GetAdminAuditQuery>>,
]

export type Orders = [
  Check<Answer<'OrderStatus', T.OrderStatus, Api.OrderStatus>>,
  Check<Answer<'OrderPaidStatus', T.OrderPaidStatus, Api.PaidStatus>>,
  Check<Answer<'OrderAddressKind', T.OrderAddressKind, Api.OrderAddressKind>>,
  Check<Answer<'OrderPaymentMethod', T.OrderPaymentMethod, Api.OrderPaymentMethod>>,
  Check<Answer<'AdminOrder', T.AdminOrder, Api.AdminOrderDto>>,
  Check<Answer<'AdminOrdersResponse', T.AdminOrdersResponse, Api.AdminOrderPage>>,
  Check<Body<'AdminOrdersQuery', T.AdminOrdersQuery, Api.GetAdminOrdersQuery>>,
]

export type Broadcasts = [
  Check<Answer<'BroadcastAudience', T.BroadcastAudience, Api.BroadcastAudience>>,
  Check<Answer<'BroadcastStatus', T.BroadcastStatus, Api.BroadcastStatus>>,
  Check<Answer<'Broadcast', T.Broadcast, Api.BroadcastDto>>,
  Check<Body<'BroadcastRequest', T.BroadcastRequest, Api.BroadcastRequest>>,
  Check<Answer<'BroadcastSaved', T.BroadcastSaved, Api.BroadcastSaved>>,
]

export type Settings = [
  Check<Answer<'PlatformSettings', T.PlatformSettings, Api.PlatformSettingsDto>>,
  Check<Body<'PlatformSettings', T.PlatformSettings, Api.PlatformSettingsRequest>>,
  Check<Answer<'AdminUser', T.AdminUser, Api.AdminUserDto>>,
  Check<Answer<'AdminUsersResponse', T.AdminUsersResponse, Api.AdminUserList>>,
  Check<Answer<'TemplateLang', T.TemplateLang, Api.Language>>,
  Check<Answer<'MessageTemplate', T.MessageTemplate, Api.MessageTemplateDto>>,
  Check<Answer<'MessageTemplatesResponse', T.MessageTemplatesResponse, Api.MessageTemplateList>>,
  Check<Body<'MessageTemplateRequest', T.MessageTemplateRequest, Api.MessageTemplateRequest>>,
]

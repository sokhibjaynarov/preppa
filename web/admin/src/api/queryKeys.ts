/** Query keys: one root per resource, so a mutation can invalidate a whole family. */
export const queryKeys = {
  dashboard: ['dashboard'] as const,
  cooks: ['cooks'] as const,
  cookList: (search: string) => ['cooks', 'list', search] as const,
  cook: (id: number) => ['cooks', 'detail', id] as const,
  cookActivity: (id: number) => ['cooks', 'activity', id] as const,
  cookBot: (id: number) => ['cooks', 'bot', id] as const,
  cookAddresses: (id: number) => ['cooks', 'addresses', id] as const,
  botErrorList: (search: string) => ['bot-errors', 'list', search] as const,
  monitoring: ['monitoring'] as const,
  auditList: (search: string) => ['audit', 'list', search] as const,
  plans: ['plans'] as const,
  invoices: ['invoices'] as const,
  invoiceList: (search: string) => ['invoices', 'list', search] as const,
  billingReport: (months: number) => ['billing', 'report', months] as const,
  billingSettings: ['billing', 'settings'] as const,
  billing: ['billing'] as const,
}

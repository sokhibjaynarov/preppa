/** Query keys: one root per resource, so a mutation can invalidate a whole family. */
export const queryKeys = {
  dashboard: ['dashboard'] as const,
  cooks: ['cooks'] as const,
  cookList: (search: string) => ['cooks', 'list', search] as const,
  cook: (id: number) => ['cooks', 'detail', id] as const,
  cookActivity: (id: number) => ['cooks', 'activity', id] as const,
  plans: ['plans'] as const,
}

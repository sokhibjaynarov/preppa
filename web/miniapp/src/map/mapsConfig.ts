import { useQuery } from '@tanstack/react-query'
import type { ApiClient } from '../api/client.ts'
import type { MapsConfig } from '../api/types.ts'

/** The map style URL (`Maps:StyleUrl` on the server): never written in the Mini App. */
export function useMapsConfig(api: ApiClient, enabled: boolean) {
  return useQuery({
    queryKey: ['maps', 'config'],
    queryFn: ({ signal }) => api.get<MapsConfig>('/api/maps/config', signal),
    staleTime: Infinity,
    enabled,
  })
}

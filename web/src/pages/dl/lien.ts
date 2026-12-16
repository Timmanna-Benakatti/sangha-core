import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import type { DlLien } from '../../api/types'

/** The running loan held against a deposit, or null. */
export function useLien(depositAccountNo: string | undefined, enabled = true) {
  return useQuery({
    queryKey: ['dl', 'lien', depositAccountNo],
    queryFn: async () => (await api<DlLien | undefined>(`/dl/lien/${depositAccountNo}`)) ?? null,
    enabled: !!depositAccountNo && enabled,
  })
}

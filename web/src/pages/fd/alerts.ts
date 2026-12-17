import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import type { FdList } from '../../api/types'
import { useSession } from '../../auth/session'

/** FDs maturing in the next 7 days or already matured and unpaid: the badge on the FD menu entry and tab. */
export function useFdAlerts() {
  const { branch, can } = useSession()
  return useQuery({
    queryKey: ['fd', 'alerts', branch?.id],
    queryFn: async () => { const l = await api<FdList>('/fd?view=SOON&days=7'); return l.count + l.matured },
    enabled: !!branch && can('member.view'), staleTime: 5 * 60_000,
  })
}

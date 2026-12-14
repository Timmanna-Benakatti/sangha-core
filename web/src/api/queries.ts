import { useQuery } from '@tanstack/react-query'
import { useSession } from '../auth/session'
import { api } from './client'
import type { Approval, Session } from './types'

/** Session info for the selected branch, including the business day. */
export function useBranchSession() {
  const { branch } = useSession()
  return useQuery({
    queryKey: ['session', branch?.id],
    queryFn: () => api<Session>('/session'),
    enabled: !!branch,
    refetchInterval: 60_000,
  })
}

export function useDrawer(enabled = true) {
  const { branch } = useSession()
  return useQuery({
    queryKey: ['drawer', branch?.id],
    queryFn: () => api<{ accountNo: string; balance: string }>('/teller/drawer'),
    enabled: enabled && !!branch,
    retry: false,
  })
}

export function useApprovals() {
  const { branch, can } = useSession()
  return useQuery({
    queryKey: ['approvals', branch?.id],
    queryFn: () => api<Approval[]>('/approvals'),
    enabled: !!branch && can('txn.post'),
    refetchInterval: 30_000,
  })
}

import { useQuery } from '@tanstack/react-query'
import { useSession } from '../auth/session'
import { api, apiBlobUrl } from './client'
import type { GoldRateEntry, GoldScheme, AdmissionCharge, Approval, FdScheme, SanghaProfile, Session } from './types'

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

/** Charges a new member pays besides shares (admission fee, funds), as set by the sangha. */
export function useAdmissionCharges() {
  return useQuery({ queryKey: ['admission-charges'], queryFn: () => api<AdmissionCharge[]>('/settings/admission-charges'), staleTime: 60_000 })
}

/** The sangha's letterhead details; changes rarely, so cached for the session. */
export function useSanghaProfile() {
  const { branch } = useSession()
  return useQuery({
    queryKey: ['sangha-profile'],
    queryFn: () => api<SanghaProfile>('/settings/profile'),
    enabled: !!branch,
    staleTime: 10 * 60_000,
  })
}

/** An object URL for the logo, refetched whenever the profile changes. */
export function useLogoUrl(profile: SanghaProfile | undefined) {
  return useQuery({
    queryKey: ['sangha-logo', profile?.version],
    queryFn: () => apiBlobUrl('/settings/profile/logo'),
    enabled: !!profile?.hasLogo,
    staleTime: Infinity,
  })
}

export function useGoldSchemes() {
  return useQuery({ queryKey: ['gold-schemes'], queryFn: () => api<GoldScheme[]>('/gold/schemes'), staleTime: 60_000 })
}

/** Gold rates, newest first; the first is the one in force. */
export function useGoldRates() {
  return useQuery({ queryKey: ['gold-rates'], queryFn: () => api<GoldRateEntry[]>('/gold/rates'), staleTime: 60_000 })
}

export function useFdSchemes() {
  return useQuery({ queryKey: ['fd-schemes'], queryFn: () => api<FdScheme[]>('/fd/schemes'), staleTime: 60_000 })
}

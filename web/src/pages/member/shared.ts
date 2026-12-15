import { useQuery } from '@tanstack/react-query'
import { apiBlobUrl } from '../../api/client'
import type { AddressDto, ProductKind } from '../../api/types'

export const DOC_KINDS = ['PHOTO', 'SIGNATURE', 'AADHAAR', 'PAN', 'VOTER', 'DL'] as const
export type DocKind = typeof DOC_KINDS[number]

/** A saved member picture as an object URL (the API needs the token, so <img src> cannot fetch it directly). */
export function useDocUrl(memberId: string | number | undefined, kind: string, enabled: boolean) {
  return useQuery({
    queryKey: ['member-doc', String(memberId), kind],
    queryFn: () => apiBlobUrl(`/members/${memberId}/documents/${kind}`),
    enabled: enabled && memberId !== undefined,
    staleTime: Infinity,
  })
}

export const addressText = (a?: AddressDto) =>
  a ? [a.line, a.villageCity, a.taluk, a.district, a.pin].filter(Boolean).join(', ') : ''

/** Loans are what the member owes; everything else is what the sangha owes the member. */
export const isLoan = (k: ProductKind) => k === 'LOAN'

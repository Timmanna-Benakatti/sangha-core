import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { api } from '../api/client'
import type { MemberSummary } from '../api/types'

/** Suggestions start after this many letters or digits */
export const MEMBER_SEARCH_MIN = 3

/** The text, settled: changes only after the user stops typing for a moment. */
export function useDebounced<T>(value: T, ms = 250): T {
  const [v, setV] = useState(value)
  useEffect(() => { const id = setTimeout(() => setV(value), ms); return () => clearTimeout(id) }, [value, ms])
  return v
}

/**
 * Members matching what has been typed so far: part of the name (English or Kannada), father's or spouse's
 * name, member or account number, mobile, village, or the last four digits of Aadhaar.
 */
export function useMemberSearch(text: string, pageSize = 10) {
  const term = useDebounced(text.trim())
  return useQuery({
    queryKey: ['members', 'search', term, pageSize],
    queryFn: () => api<{ items: MemberSummary[]; total: number }>(`/members?q=${encodeURIComponent(term)}&pageSize=${pageSize}`),
    enabled: term.length >= MEMBER_SEARCH_MIN,
    placeholderData: prev => prev,
    staleTime: 30_000,
  })
}


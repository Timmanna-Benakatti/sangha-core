import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import { formatMoney } from '../../lib/money'
import type { BankSummary } from './types'

export const rs = (v: number | string) => `₹ ${formatMoney(Number(v).toFixed(2))}`

export function useBankSummary() {
  return useQuery({ queryKey: ['bank', 'summary'], queryFn: () => api<BankSummary>('/bank/summary'), staleTime: 15_000 })
}


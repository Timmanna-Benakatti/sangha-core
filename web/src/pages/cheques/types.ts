export type ChequeStatus = 'RECEIVED' | 'DEPOSITED' | 'CLEARED' | 'BOUNCED' | 'RETURNED'
export const CHEQUE_PURPOSES = ['LOAN_CLOSE', 'LOAN_PAYMENT', 'SAVINGS', 'FD', 'RD', 'OTHER'] as const
export interface Cheque {
  id: number; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; phone: string | null; sbAccountNo: string
  purpose: string; forAccountNo: string | null; chequeNo: string; chequeDate: string; draweeBank: string; drawerName: string | null; amount: string
  status: ChequeStatus; receivedOn: string; receivedBy: string; depositedOn: string | null; depositedGl: string | null; bankName: string | null
  clearedOn: string | null; clearedBy: string | null; voucherId: number | null; voucherNo: string | null; bouncedOn: string | null
  bounceReason: string | null; bounceCharge: string; bounceVoucherNo: string | null; notes: string | null; postDated: boolean; stale: boolean
  sbBalance: string; forLink: string | null; forStatus: string | null
}
export interface ChequeList { items: Cheque[]; inHand: number; atBank: number; cleared: number; bounced: number; inHandAmount: string; atBankAmount: string }
export interface ChequeBank { code: string; nameEn: string; nameKn: string }
export const CHEQUE_COLOR: Record<ChequeStatus, string> = { RECEIVED: 'gold', DEPOSITED: 'blue', CLEARED: 'green', BOUNCED: 'red', RETURNED: 'default' }

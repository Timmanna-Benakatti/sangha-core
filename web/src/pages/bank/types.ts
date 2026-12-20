export interface BankSettings {
  mode: 'OFF' | 'SIMULATE' | 'LIVE'; provider: 'ICICI' | 'AXIS'; bankGl: string; bankGlName: string | null; accountNo: string | null; ifsc: string | null
  vanPrefix: string; perPaymentLimit: number; dailyLimit: number; hookSecret: string; clientId: string | null; hasClientSecret: boolean; apiBaseUrl: string | null
  problems: string[]
}
export interface MemberBankAccount {
  id: number; memberId: number; accountNo: string; ifsc: string; holderName: string; bankName: string | null
  status: 'UNVERIFIED' | 'VERIFIED' | 'MISMATCH' | 'INVALID'; nameAtBank: string | null; verifiedAt: string | null; isPrimary: boolean; addedBy: string; addedAt: string
}
export interface MemberBankInfo { van: string; sanghaIfsc: string | null; accounts: MemberBankAccount[] }
export type PaymentStatus = 'PREPARED' | 'SENT' | 'PAID' | 'FAILED' | 'RETURNED' | 'REJECTED' | 'CANCELLED'
export interface BankPayment {
  id: number; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; sbAccountNo: string; sbBalance: number
  toAccount: string; toIfsc: string; toName: string; toBank: string | null; bankAccountStatus: string; amount: number; purpose: string; narration: string | null
  mode: string | null; status: PaymentStatus; preparedBy: string; preparedById: number; preparedAt: string; approvedBy: string | null; sentAt: string | null
  bankRef: string | null; utr: string | null; finishedAt: string | null; failureReason: string | null; rejectedReason: string | null
  voucherId: number | null; voucherNo: string | null; reversalVoucherId: number | null; reversalVoucherNo: string | null; reversalPending: boolean
}
export interface PaymentList { items: BankPayment[]; toApprove: number; atBank: number; paidToday: number; failed: number; sentToday: number; dailyLimit: number }
export interface Inward {
  id: number; utr: string; van: string; amount: number; mode: string; payerName: string | null; payerAccount: string | null; payerIfsc: string | null
  receivedAt: string; memberId: number | null; memberNo: string | null; memberName: string | null; memberNameKn: string | null; sbAccountNo: string | null
  status: 'PENDING' | 'CREDITED' | 'UNMATCHED' | 'PLACED' | 'RETURNED'; voucherId: number | null; voucherNo: string | null; placedVoucherNo: string | null
  placedBy: string | null; note: string | null
}
export interface InwardList { items: Inward[]; unmatched: number; pending: number; today: number; unmatchedAmount: number }
export interface StatementLine {
  id: number; valueDate: string; narration: string; ref: string | null; debit: number; credit: number
  matchedKind: 'PAYMENT' | 'INWARD' | 'CHEQUE' | 'POSTED' | 'IGNORED' | null; matchedId: number | null; voucherNo: string | null; matchedBy: string | null; fetchedAt: string
}
export interface StatementView {
  items: StatementLine[]; bookBalance: number; unmatched: number; unmatchedDebit: number; unmatchedCredit: number
  notInStatement: number; notInStatementAmount: number; lastFetched: string | null
}
export interface BankSummary { mode: 'OFF' | 'SIMULATE' | 'LIVE'; provider: string; toApprove: number; atBank: number; unmatched: number; statementOpen: number; perPaymentLimit: number }

export const PAY_COLOR: Record<PaymentStatus, string> = { PREPARED: 'gold', SENT: 'blue', PAID: 'green', FAILED: 'red', RETURNED: 'volcano', REJECTED: 'default', CANCELLED: 'default' }
export const ACCOUNT_COLOR: Record<string, string> = { UNVERIFIED: 'default', VERIFIED: 'green', MISMATCH: 'orange', INVALID: 'red' }
export const INWARD_COLOR: Record<string, string> = { PENDING: 'gold', CREDITED: 'green', UNMATCHED: 'orange', PLACED: 'green', RETURNED: 'default' }
export const PURPOSES = ['LOAN_AMOUNT', 'FD_PAYOUT', 'SAVINGS', 'OTHER'] as const

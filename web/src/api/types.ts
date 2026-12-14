// Mirrors api/openapi.yaml. Money is always a string with two decimals.
export type Money = string
export type Lang = 'kn' | 'en'
export type Role = 'ADMIN' | 'MANAGER' | 'CLERK' | 'CASHIER' | 'AUDITOR'

export interface SanghaInfo { code: string; nameEn: string; nameKn: string }
export interface UserInfo { id: number; username: string; fullName: string; preferredLang: Lang }
export interface BranchAccess {
  id: number; code: string; nameEn: string; nameKn: string; role: Role; permissions: string[]
}
export interface LoginResponse {
  token: string; expiresAt: string; sangha: SanghaInfo; user: UserInfo; branches: BranchAccess[]
}
export interface BusinessDay { businessDate: string; state: 'OPEN' | 'CLOSED' }
export interface Session { sangha: SanghaInfo; user: UserInfo; branch: BranchAccess; day: BusinessDay | null }

export interface MemberSummary {
  id: number; memberNo: string; nameEn: string; nameKn: string | null; phone: string | null
  status: 'ACTIVE' | 'CLOSED' | 'DECEASED'
}
export interface Account {
  accountNo: string; productCode: string
  productKind: 'SHARE' | 'SAVINGS' | 'FIXED' | 'RECURRING' | 'PIGMY' | 'LOAN'
  productNameEn: string; productNameKn: string; memberId: number | null; ownerName: string
  status: 'ACTIVE' | 'FROZEN' | 'CLOSED'; balance: Money; availableBalance: Money; branchCode: string
}
export interface MemberDetail extends MemberSummary {
  fatherOrSpouse: string | null; gender: string | null; dateOfBirth: string | null
  addressEn: string | null; addressKn: string | null; aadhaarLast4: string | null
  joinedOn: string; homeBranchCode: string; accounts: Account[]
}
export interface Paged<T> { items: T[]; total: number }
export interface StatementLine {
  voucherId: number; voucherNo: string; businessDate: string; eventCode: string
  narration: string | null; debit: Money; credit: Money; balance: Money
}
export interface TxnResult {
  status: 'POSTED' | 'PENDING_APPROVAL'; voucherId: number | null; voucherNo: string | null
  approvalId: number | null; newBalance: Money
}
export interface Approval {
  id: number; kind: string; amount: Money; accountNo: string; ownerName: string
  makerName: string; reason: string | null; createdAt: string
}
export interface TrialBalance {
  asOf: string; totalDebit: Money; totalCredit: Money
  rows: { glCode: string; nameEn: string; nameKn: string; debit: Money; credit: Money }[]
}
export interface Voucher {
  id: number; voucherNo: string; businessDate: string; voucherType: string; eventCode: string
  narration: string | null; makerName: string; checkerName: string | null; reversesVoucherNo: string | null
  lines: { glCode: string; glNameEn: string; glNameKn: string; accountNo: string | null; debit: Money; credit: Money }[]
}
export interface AdmitMemberRequest {
  nameEn: string; nameKn?: string; fatherOrSpouse?: string; gender?: 'M' | 'F' | 'O'
  dateOfBirth?: string; phone?: string; addressEn?: string; addressKn?: string
  aadhaarLast4?: string; pan?: string; joinedOn: string
  nominee?: { name: string; relationship: string }
  shares: number; savingsOpeningDeposit?: Money; idempotencyKey: string
}

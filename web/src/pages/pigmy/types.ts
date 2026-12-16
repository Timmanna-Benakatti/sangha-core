export interface PgScheme {
  code: string; nameEn: string; nameKn: string; months: number; rate: string; minDaily: string
  prematureMinMonths: number; prematureDeduction: string; prematureRateCut: string; isActive: boolean; sort: number; commissionRecoveryMonths: number
}
export interface PgAgent {
  id: number; userId: number; username: string; fullName: string; phone: string | null; accountNo: string; memberId: number | null
  memberNo: string | null; memberName: string | null; commissionPct: string; securityDeposit: string; area: string | null; isActive: boolean
  joinedOn: string; cashHeld: string; accounts: number; todayCollected: string; todayCount: number
}
export interface PgRouteItem {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; phone: string | null
  dailyAmount: string; balance: string; todayAmount: string; lastCollectedOn: string | null; maturityDate: string; matured: boolean
}
export interface PgRoute { agentId: number; agentName: string; area: string | null; day: string; items: PgRouteItem[]; todayTotal: string; todayCount: number; cashHeld: string }
export interface PgCollection { id: number; collectedOn: string; amount: string; mode: 'FIELD' | 'SHEET'; agentName: string; voucherId: number; voucherNo: string; enteredBy: string; enteredAt: string; reversed: boolean }
export interface PgClosureQuote { type: 'MATURITY' | 'PREMATURE'; closingOn: string; monthsHeld: number; deposited: string; rateApplied: string; basis: 'CONTRACT' | 'TOO_EARLY' | 'RATE_LESS_CUT'; interest: string; deduction: string; payable: string; blocker: string | null }
export interface PgView {
  accountNo: string; status: 'ACTIVE' | 'CLOSED'; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; phone: string | null
  schemeCode: string; schemeNameEn: string; schemeNameKn: string; dailyAmount: string; months: number; rate: string; openedOn: string; maturityDate: string
  balance: string; agentId: number; agentName: string; daysCollected: number; lastCollectedOn: string | null; interestSoFar: string
  closedOn: string | null; closureType: string | null; interestPaid: string; deduction: string; closeVoucherId: number | null; closeVoucherNo: string | null
  closure: PgClosureQuote | null; collections: PgCollection[]; businessDate: string
}
export interface PgListItem {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; schemeCode: string; agentId: number; agentName: string
  dailyAmount: string; openedOn: string; maturityDate: string; balance: string; lastCollectedOn: string | null; daysSinceCollection: number; status: string; closedOn: string | null
}
export interface PgList { items: PgListItem[]; count: number; totalBalance: string; businessDate: string; active: number; idle: number; matured: number; closed: number }
export type PgViewKind = 'ACTIVE' | 'IDLE' | 'MATURED' | 'CLOSED' | 'ALL'
export const PG_PATHS: Record<PgViewKind, string> = { ACTIVE: '/pigmy', IDLE: '/pigmy/idle', MATURED: '/pigmy/matured', CLOSED: '/pigmy/closed', ALL: '/pigmy/all' }
export interface PgDaySheet { agentId: number; agentName: string; area: string | null; day: string; rows: { accountNo: string; memberNo: string; memberName: string; memberNameKn: string | null; amount: string; mode: string; enteredAt: string; voucherNo: string }[]; total: string }
export interface PgCommissionRow {
  agentId: number; agentName: string; month: string; collected: string; pct: string; gross: string; recovery: string; amount: string; id: number | null; voucherNo: string | null
  paidOn: string | null; paidVia: 'CASH' | 'SB' | null; paidVoucherNo: string | null; canPayToSavings: boolean
}
export interface PgCommissionMonth { month: string; posted: boolean; rows: PgCommissionRow[]; total: string }
export interface PgSummaryRow {
  agentId: number; agentName: string; area: string | null; branchCode: string; daysWorked: number; collections: number; accounts: number
  collected: string; handedOver: string; short: string; excess: string; heldNow: string
}
export interface PgSummary {
  from: string; to: string; allBranches: boolean; agents: PgSummaryRow[]; days: { day: string; collections: number; collected: string }[]
  collected: string; handedOver: string; short: string; excess: string; heldNow: string
}

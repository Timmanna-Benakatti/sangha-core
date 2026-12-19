// Mirrors api/openapi.yaml. Money is always a string with two decimals.
export type Money = string
export type Lang = 'kn' | 'en'
export type Role = 'ADMIN' | 'MANAGER' | 'CLERK' | 'CASHIER' | 'AUDITOR'

export interface SanghaInfo { code: string; nameEn: string; nameKn: string }
export interface UserInfo { id: number; username: string; fullName: string; preferredLang: Lang; mustChangePassword?: boolean }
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
  fatherOrSpouse: string | null; village: string | null; aadhaarLast4: string | null
  /** Why it matched, when not by name or member number */
  matchedOn: 'AADHAAR' | 'PHONE' | 'ACCOUNT' | 'FATHER' | 'OLD_NO' | 'VILLAGE' | null
  /** Their savings account, if they have one */
  savingsAccountNo?: string | null
}
export interface Account {
  accountNo: string; productCode: string
  productKind: 'SHARE' | 'SAVINGS' | 'FIXED' | 'RECURRING' | 'PIGMY' | 'LOAN'
  productNameEn: string; productNameKn: string; memberId: number | null; ownerName: string
  status: 'ACTIVE' | 'FROZEN' | 'CLOSED'; balance: Money; availableBalance: Money; branchCode: string
  /** The screen for this loan or deposit; savings and shares have none */
  link?: string | null
}
export interface AddressDto {
  kind: 'CURRENT' | 'PERMANENT'; sameAsCurrent: boolean; line: string | null; villageCity: string | null
  taluk: string | null; district: string | null; state: string | null; pin: string | null; landmark: string | null
  residenceType: string | null
}
export interface FamilyDto {
  seq: number; name: string; relationship: string; age: number | null; phone: string | null
  isDependent: boolean; isNominee: boolean; nomineePercent: string | null; linkedMemberNo: string | null
}
export interface ReferenceDto { seq: number; name: string; phone: string | null; relationship: string | null; linkedMemberNo: string | null }
export interface MemberDetail extends MemberSummary {
  fatherOrSpouse: string | null; motherName: string | null; gender: string | null; dateOfBirth: string | null
  maritalStatus: string | null; occupation: string | null; monthlyIncome: string | null; whatsapp: string | null
  email: string | null; addressEn: string | null; addressKn: string | null; aadhaarLast4: string | null
  pan: string | null; voterId: string | null; oldAccountNo: string | null; referrerMemberNo: string | null
  joinedOn: string; homeBranchCode: string; addresses: AddressDto[]; family: FamilyDto[]; references: ReferenceDto[]
  bank: { bankName: string; holderName: string; accountNoMasked: string; ifsc: string } | null
  documents: string[]; profilePercent: number; accounts: Account[]
  homeBranchNameEn: string; homeBranchNameKn: string; admittedBy: string | null; referrerName: string | null; version: number; admissionVoucherId: number | null; closedOn: string | null; closureReason: string | null
}
export interface DuplicateMatch {
  id: number; memberNo: string; nameEn: string; phone: string | null; dateOfBirth: string | null
  reason: 'PHONE' | 'DOB_AADHAAR' | 'NAME_DOB'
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
  id: number; kind: string; amount: Money; accountNo: string | null; ownerName: string | null
  makerName: string; reason: string | null; createdAt: string
  voucherKind?: VoucherKind | null; party?: string | null; lines?: ApprovalLine[] | null; goldLoanId?: number | null; termLoanId?: number | null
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
export interface AddressInput {
  line?: string; villageCity?: string; taluk?: string; district?: string; state?: string; pin?: string
  landmark?: string; residenceType?: 'OWN' | 'RENTED' | 'FAMILY' | 'OTHER'
}
export interface AdmitMemberRequest {
  nameEn: string; nameKn?: string; fatherOrSpouse: string; motherName?: string; gender: 'M' | 'F' | 'O'
  dateOfBirth: string; maritalStatus?: string; occupation?: string; monthlyIncome?: Money; phone: string
  whatsapp?: string; email?: string; oldAccountNo?: string
  currentAddress: AddressInput; permanentSameAsCurrent: boolean; permanentAddress?: AddressInput
  family: { name: string; relationship: string; age?: number; phone?: string; isDependent: boolean; isNominee: boolean; nomineePercent?: number; linkedMemberNo?: string }[]
  aadhaarLast4?: string; pan?: string; voterId?: string
  documents: { kind: string; contentType: string; base64: string; aadhaarMasked?: boolean }[]
  references: { name: string; phone?: string; relationship?: string; linkedMemberNo?: string }[]
  bank?: { bankName: string; holderName: string; accountNo: string; ifsc: string }
  referrerMemberNo?: string
  joinedOn: string; shares: number; savingsOpeningDeposit?: Money; idempotencyKey: string
  optionalCharges?: string[]
}

// ---------- Member page ----------
export type ProductKind = Account['productKind']
export interface PassbookAccount {
  accountNo: string; productCode: string; productKind: ProductKind; nameEn: string; nameKn: string
  openingBalance: Money; closingBalance: Money
}
export interface PassbookLine { accountNo: string; productKind: ProductKind; debit: Money; credit: Money; balance: Money }
export interface PassbookEntry {
  voucherId: number; voucherNo: string; businessDate: string; postedAt: string; eventCode: string
  voucherType: 'RECEIPT' | 'PAYMENT' | 'TRANSFER' | 'CONTRA'; narration: string | null; makerName: string
  reversed: boolean; isReversal: boolean; lines: PassbookLine[]
}
export interface Passbook { from: string | null; to: string | null; accounts: PassbookAccount[]; entries: PassbookEntry[] }
export interface ActivityItem {
  id: number; at: string; action: string; userName: string | null; role: Role | null
  reference: string | null; note: string | null; amount: Money | null
  section: string | null; changes: { field: string; from: string | null; to: string | null }[] | null
}

// ---------- Receipt (GET /vouchers/{id}/receipt) ----------
export interface ReceiptLine {
  accountNo: string | null; productKind: ProductKind | null; nameEn: string; nameKn: string
  amount: Money; side: 'CR' | 'DR'; balanceAfter: Money | null
}
export interface Receipt {
  voucherId: number; voucherNo: string; voucherType: 'RECEIPT' | 'PAYMENT' | 'TRANSFER' | 'CONTRA'; eventCode: string
  businessDate: string; postedAt: string; narration: string | null; makerName: string; checkerName: string | null
  mode: 'CASH' | 'TRANSFER'; reversesVoucherNo: string | null; reversesVoucherId: number | null
  reversedByVoucherNo: string | null; reversedByVoucherId: number | null; reversalReason: string | null
  total: Money; printCount: number
  sangha: { nameEn: string; nameKn: string; registrationNo: string | null; addressEn: string | null; addressKn: string | null; phone: string | null; branchNameEn: string; branchNameKn: string; branchCode: string }
  member: { id: number; memberNo: string; nameEn: string; nameKn: string | null; fatherOrSpouse: string | null; phone: string | null } | null
  lines: ReceiptLine[]
}

// ---------- Member list ----------
export interface MemberListItem {
  id: number; memberNo: string; nameEn: string; nameKn: string | null; fatherOrSpouse: string | null; phone: string | null
  status: 'ACTIVE' | 'CLOSED' | 'DECEASED'; joinedOn: string; branchCode: string; branchNameEn: string; branchNameKn: string
  addedBy: string | null; hasPhoto: boolean; village: string | null
}
export interface MemberListResult { items: MemberListItem[]; total: number; statusCounts: Record<'ACTIVE' | 'CLOSED' | 'DECEASED', number> }
export interface FilterOption { id: number; nameEn: string; nameKn: string }

// ---------- Admission charges and closure ----------
export interface AdmissionCharge {
  code: string; nameEn: string; nameKn: string; glCode: string; amount: Money
  mandatory: boolean; defaultOn: boolean; isActive: boolean
}
export interface ClosurePreview {
  memberId: number; memberNo: string; nameEn: string; nameKn: string | null; status: string
  refund: { accountNo: string; productKind: ProductKind; nameEn: string; nameKn: string; balance: Money }[]
  total: Money; notRefunded: { nameEn: string; nameKn: string; amount: Money }[]
  blockers: { code: string; message: string }[]; pendingRequestId: number | null
  closedOn: string | null; closureReason: string | null; applicationOn: string | null; payoutVoucherId: number | null
}

// ---------- Dashboard ----------
export interface Dashboard {
  allBranches: boolean; scopeNameEn: string; scopeNameKn: string
  day: { date: string; state: 'OPEN' | 'CLOSED' | 'NONE'; openedBy: string | null; isToday: boolean }
  today: { in: Money; out: Money; net: Money; vouchers: number; newMembers: number; closures: number }
  inBy: { eventCode: string; amount: Money; count: number }[]
  outBy: { eventCode: string; amount: Money; count: number }[]
  chargesToday: { nameEn: string; nameKn: string; amount: Money }[]
  trend: { date: string; in: Money; out: Money }[]
  branches: { branchId: number; nameEn: string; nameKn: string; dayState: string | null; in: Money; out: Money; newMembers: number; activeMembers: number }[]
  staff: { name: string; vouchers: number; in: Money; out: Money }[]
  position: { activeMembers: number; closedMembers: number; membersThisMonth: number; shareCapital: Money; savings: Money; savingsAccounts: number; cashInDrawers: Money }
  attention: { pendingApprovals: number; pendingClosures: number; noNominee: number; noPhoto: number; noAadhaar: number }
  recent: { voucherId: number; voucherNo: string; eventCode: string; postedAt: string; amount: Money; direction: 'IN' | 'OUT'; memberNo: string | null; memberName: string | null; makerName: string; reversed: boolean }[]
}

// ---------- Activity log ----------
export type AuditCategory = 'MONEY' | 'MEMBER' | 'APPROVAL' | 'DAY' | 'SETTINGS' | 'PRINT' | 'OTHER'
export type AccessCategory = 'SIGNIN' | 'FAILED' | 'PASSWORD' | 'USERS'
export interface StaffAccount {
  id: number; name: string; username: string; status: 'ACTIVE' | 'LOCKED' | 'DISABLED' | string; failedLogins: number
  lastLoginAt: string | null; passwordChangedAt: string | null; mustChangePassword: boolean; roles: string | null
}
export interface AuditEntry {
  id: number; at: string; action: string; category: AuditCategory | AccessCategory; userId: number | null; userName: string | null; role: Role | null
  branchNameEn: string | null; branchNameKn: string | null; memberId: number | null; memberNo: string | null; memberName: string | null
  voucherId: number | null; voucherNo: string | null; amount: Money | null; details: string | null; clientIp: string | null; device: string | null
}
export interface AuditPage { items: AuditEntry[]; total: number; categoryCounts: Record<string, number> }

export type UserStatus = 'ACTIVE' | 'LOCKED' | 'DISABLED'
export interface StaffRole { branchId: number; branchCode: string; branchNameEn: string; branchNameKn: string; role: Role }
export interface StaffDrawer { branchId: number; accountNo: string; balance: string; status: string }
export interface StaffUser {
  id: number; username: string; fullName: string; phone: string | null; preferredLang: Lang; status: UserStatus
  statusReason: string | null; mustChangePassword: boolean; failedLogins: number; lastLoginAt: string | null; createdAt: string
  roles: StaffRole[]; drawers: StaffDrawer[]; manageable: boolean
}
export interface RoleOption { code: Role; nameEn: string; nameKn: string; permissions: string[] }
export interface BranchOption { id: number; code: string; nameEn: string; nameKn: string }
export interface UserAdminOptions { roles: RoleOption[]; branches: BranchOption[] }
export interface UserWithPassword { user: StaffUser; temporaryPassword: string }

export type VoucherKind = 'PAYMENT' | 'RECEIPT' | 'TRANSFER' | 'JOURNAL'
export interface HeadOption { code: string; nameEn: string; nameKn: string; groupCode: string; groupEn: string; groupKn: string; accountType: string }
export interface FundOption { key: string; kind: 'DRAWER' | 'SAFE' | 'BANK'; nameEn: string; nameKn: string; accountNo: string | null; balance: Money }
export interface VoucherOptions {
  paymentHeads: HeadOption[]; receiptHeads: HeadOption[]; journalHeads: HeadOption[]; funds: FundOption[]
  postsDirectly: boolean; businessDate: string | null
}
export interface ManualVoucherResult { status: 'POSTED' | 'PENDING_APPROVAL'; voucherId: number | null; voucherNo: string | null; requestId: number | null; amount: Money }
export interface VoucherViewLine { glCode: string; glNameEn: string; glNameKn: string; accountNo: string | null; ownerName: string | null; debit: Money; credit: Money; note: string | null }
export interface VoucherView {
  id: number; voucherNo: string; businessDate: string; voucherType: string; eventCode: string; narration: string | null
  branchCode: string; branchNameEn: string; branchNameKn: string; makerName: string; checkerName: string | null; createdAt: string
  kind: VoucherKind | null; party: string | null; referenceNo: string | null; paymentMode: string | null; instrumentNo: string | null
  reversesId: number | null; reversesNo: string | null; reversedById: number | null; reversedByNo: string | null
  total: Money; lines: VoucherViewLine[]
}
export interface Head {
  code: string; parentCode: string | null; level: 1 | 2 | 3; accountType: string; normalBalance: 'D' | 'C'
  isControl: boolean; allowManual: boolean; isSystem: boolean; isActive: boolean; nameEn: string; nameKn: string
  debit: Money; credit: Money; balance: Money; canAddUnder: boolean
}
export interface LedgerLine {
  voucherId: number; voucherNo: string; businessDate: string; eventCode: string; narration: string | null; party: string | null
  accountNo: string | null; ownerName: string | null; debit: Money; credit: Money; balance: Money; isReversal: boolean; isReversed: boolean
}
export interface Ledger {
  code: string; nameEn: string; nameKn: string; normalBalance: 'D' | 'C'; isControl: boolean; from: string; to: string
  opening: Money; totalDebit: Money; totalCredit: Money; closing: Money; lines: LedgerLine[]; truncated: boolean
}
export interface ApprovalLine { glCode: string; nameEn: string; nameKn: string; accountNo: string | null; debit: Money; credit: Money }

export interface BranchProfile {
  id: number; code: string; nameEn: string; nameKn: string; isHeadOffice: boolean; status: string
  addressEn: string | null; addressKn: string | null; pinCode: string | null; phone: string | null
}
export interface SanghaProfile {
  code: string; nameEn: string; nameKn: string; registeredAct: 'KCS_1959' | 'SOUHARDA_1997'; registrationNo: string | null
  registeredOn: string | null; addressEn: string | null; addressKn: string | null; pinCode: string | null; phone: string | null
  email: string | null; pan: string | null; tan: string | null; hasLogo: boolean; version: number; branches: BranchProfile[]
}

export interface OpeningHead {
  code: string; parentCode: string; groupEn: string; groupKn: string; nameEn: string; nameKn: string
  accountType: string; normalBalance: 'D' | 'C'; isControl: boolean; editable: boolean; debit: Money; credit: Money; note: string | null
}
export interface OpeningCheck { code: 'AS_OF' | 'NOT_STARTED' | 'HAS_LINES' | 'BALANCED' | 'NOT_POSTED'; ok: boolean; detail: string | null }
export interface Opening {
  branchId: number; branchCode: string; status: 'NONE' | 'DRAFT' | 'POSTED'; asOf: string | null; branchStarted: boolean; canPost: boolean
  voucherId: number | null; voucherNo: string | null; postedAt: string | null; postedBy: string | null
  totalDebit: Money; totalCredit: Money
  members: { members: number; shareAccounts: number; shares: Money; savingsAccounts: number; savings: Money }
  heads: OpeningHead[]; checks: OpeningCheck[]
}
export interface ImportProblem { row: number; field: string; message: string }
export interface ImportResult { imported: boolean; rows: number; errors: number; shares: Money; savings: Money; problems: ImportProblem[] }

export type FdMode = 'CUMULATIVE' | 'MONTHLY' | 'QUARTERLY'
export interface FdScheme {
  code: string; nameEn: string; nameKn: string; minDays: number; maxDays: number; rate: Money; seniorExtra: Money; womenExtra: Money
  interestMode: FdMode; minAmount: Money; maxAmount: Money | null; prematurePenalty: Money; prematureMinDays: number; isActive: boolean; sort: number
}
export interface PayoutPeriod { no: number; from: string; to: string; interest: Money }
export interface FdQuote {
  schemeCode: string; baseRate: Money; premium: Money; premiumKind: 'SENIOR' | 'WOMEN' | null; rate: Money; interestMode: FdMode
  openedOn: string; maturityDate: string; tenureDays: number; principal: Money; totalInterest: Money; maturityAmount: Money
  periodicPayout: Money | null; schedule: PayoutPeriod[]
}
export interface FdView {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; fatherOrSpouse: string | null
  schemeCode: string; schemeNameEn: string; schemeNameKn: string; principal: Money; rate: Money; premium: Money; premiumKind: 'SENIOR' | 'WOMEN' | null
  interestMode: FdMode; openedOn: string; tenureDays: number; maturityDate: string; maturityAmount: Money; payoutAccountNo: string | null
  paidTill: string; interestPaid: Money; status: 'ACTIVE' | 'CLOSED'; closedOn: string | null; closureType: 'MATURITY' | 'PREMATURE' | null
  renewedFrom: string | null; renewedTo: string | null; openVoucherId: number | null; openVoucherNo: string | null
  closeVoucherId: number | null; closeVoucherNo: string | null; branchCode: string; balance: Money; schedule: PayoutPeriod[]
  openedBy: string | null; openedAt: string | null; paidVia: 'CASH' | 'SB' | 'FD' | null; paidFromAccountNo: string | null
  transactions: FdTxn[]
}
export type FdTxnKind = 'DEPOSIT' | 'INTEREST' | 'CLOSURE' | 'RENEWAL' | 'REVERSAL'
export interface FdTxn {
  voucherId: number; voucherNo: string; postedAt: string; businessDate: string; kind: FdTxnKind | string; principal: Money; interest: Money
  via: 'CASH' | 'SB' | 'FD' | null; viaAccountNo: string | null; narration: string | null; by: string; reversed: boolean
}
export interface FdListItem {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; schemeCode: string
  schemeNameEn: string; schemeNameKn: string; principal: Money; rate: Money; interestMode: FdMode; openedOn: string; tenureDays: number
  maturityDate: string; maturityAmount: Money; interestPaid: Money; status: 'ACTIVE' | 'CLOSED'; closedOn: string | null
  closureType: 'MATURITY' | 'PREMATURE' | null; openedBy: string | null
  paidAtClosure: Money | null; paidVia: 'CASH' | 'SB' | 'FD' | null; paidToAccountNo: string | null; closedBy: string | null
}
export type FdListView = 'ACTIVE' | 'RUNNING' | 'SOON' | 'MATURED' | 'CLOSED' | 'PREMATURE' | 'PAID' | 'ALL'
export interface FdList {
  items: FdListItem[]; count: number; totalPrincipal: Money; totalMaturity: Money; businessDate: string; days: number
  active: number; maturingSoon: number; matured: number; closed: number; activePrincipal: Money; payoutsDue: number; payoutsDueAmount: Money
  makers: { id: number; name: string }[]
}
export interface FdPayoutDue {
  accountNo: string; memberNo: string; memberName: string; interestMode: FdMode; payoutAccountNo: string; periods: number
  periodFrom: string; periodTo: string; amount: Money
}
export type FdPayoutKind = 'PERIODIC' | 'MATURITY' | 'PREMATURE' | 'RENEWAL'
export interface FdPayoutLogItem {
  voucherId: number; voucherNo: string; paidOn: string; kind: FdPayoutKind; accountNo: string; memberNo: string; memberName: string
  memberNameKn: string | null; amount: Money; paidTo: string | null; paidVia: 'SB' | 'CASH' | 'FD'; narration: string | null; paidBy: string; reversed: boolean
}
export interface FdPayoutLog { items: FdPayoutLogItem[]; from: string; to: string; count: number; total: Money }
export interface FdClosureQuote {
  accountNo: string; type: 'MATURITY' | 'PREMATURE' | 'CLOSED'; closingOn: string; daysHeld: number; principal: Money; rateApplied: Money
  rateBasis: 'CONTRACT' | 'SAVINGS' | 'HELD_PERIOD' | ''; interestEarned: Money; interestPaid: Money; interestNow: Money; payable: Money
  allowed: boolean; blocker: string | null
}
export interface FdCloseResult { accountNo: string; voucherId: number; voucherNo: string; payable: Money; newAccountNo: string | null }

// ---------------- Gold loans ----------------
export interface GoldScheme {
  code: string; nameEn: string; nameKn: string; rate: Money; penalRate: Money; maxMonths: number; maxLtv: Money; perGramCap: Money | null
  minAmount: Money; maxAmount: Money | null; processingPct: Money; processingMin: Money; appraisalFee: Money; minInterestDays: number
  isActive: boolean; sort: number
}
export interface GoldRateEntry { id: number; effectiveOn: string; rate22k: Money; note: string | null; setBy: string; setAt: string }
export const GOLD_KINDS = ['CHAIN', 'NECKLACE', 'MANGALSUTRA', 'BANGLE', 'BRACELET', 'RING', 'EARRING', 'NOSE_RING', 'ANKLET', 'PENDANT', 'COIN', 'OTHER'] as const
export type GoldKind = typeof GOLD_KINDS[number]
export interface GoldItemInput { kind: GoldKind; description: string | null; pieces: number; grossWeight: number; deduction: number; carat: number }
export interface GoldItem {
  seq: number; kind: GoldKind; description: string | null; pieces: number; grossWeight: Money; deduction: Money; netWeight: Money
  carat: Money; fineWeight: Money; value: Money
}
export interface GoldQuote {
  schemeCode: string; goldRate: Money; rateDate: string; items: GoldItem[]; grossWeight: Money; netWeight: Money; fineWeight: Money
  goldValue: Money; ltvLimit: Money; perGramLimit: Money | null; schemeLimit: Money | null; eligible: Money; amount: Money | null
  processingFee: Money; appraisalFee: Money; netPayout: Money; rate: Money; penalRate: Money; months: number; dueDate: string
  monthlyInterest: Money; ltv: Money | null; minInterestDays: number; problem: string | null
}
export interface GoldOpenResult { id: number; status: 'ACTIVE' | 'PENDING'; accountNo: string | null; requestId: number | null; voucherId: number | null; voucherNo: string | null }
export interface GoldDues { asOf: string; principal: Money; interest: Money; penal: Money; total: Money; days: number; overdueDays: number; minimumApplied: boolean }
export type GoldTxnKind = 'DISBURSE' | 'PAYMENT' | 'CLOSURE' | 'REVERSAL'
export interface GoldTxn {
  voucherId: number; voucherNo: string; postedAt: string; businessDate: string; kind: GoldTxnKind | string; principal: Money; interest: Money
  penal: Money; fees: Money; via: 'CASH' | 'SB' | null; viaAccountNo: string | null; narration: string | null; by: string; reversed: boolean
}
export type GoldStatus = 'PENDING' | 'ACTIVE' | 'CLOSED' | 'REJECTED'
export interface GoldPhoto { seq: number; stage: 'PLEDGE' | 'RELEASE'; caption: string | null; takenBy: string; takenAt: string }
export interface GoldLoanView {
  id: number; accountNo: string | null; status: GoldStatus; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null
  schemeCode: string; schemeNameEn: string; schemeNameKn: string; appliedOn: string; sanctionedOn: string | null; dueDate: string | null; months: number
  principal: Money; outstanding: Money; rate: Money; penalRate: Money; minInterestDays: number; goldRate: Money; grossWeight: Money
  netWeight: Money; fineWeight: Money; goldValue: Money; eligible: Money; processingFee: Money; appraisalFee: Money; disburseTo: 'CASH' | 'SB'
  disburseAccountNo: string | null; packetNo: string; appraiser: string | null; remarks: string | null; interestPaid: Money; penalPaid: Money
  closedOn: string | null; releasedTo: string | null; releasedAt: string | null; requestId: number | null; openVoucherId: number | null
  openVoucherNo: string | null; closeVoucherId: number | null; closeVoucherNo: string | null; createdBy: string; sanctionedBy: string | null
  branchCode: string; businessDate: string; todayGoldRate: Money | null; todayValue: Money | null; ltvNow: Money | null
  dues: GoldDues | null; closingDues: GoldDues | null; items: GoldItem[]; transactions: GoldTxn[]; photos: GoldPhoto[]
}
export type GoldView = 'ACTIVE' | 'PENDING' | 'OVERDUE' | 'SOON' | 'CLOSED' | 'ALL'
export interface GoldListItem {
  id: number; accountNo: string | null; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; schemeCode: string
  schemeNameEn: string; schemeNameKn: string; status: GoldStatus; appliedOn: string; sanctionedOn: string | null; dueDate: string | null
  principal: Money; outstanding: Money; rate: Money; netWeight: Money; fineWeight: Money; packetNo: string | null; closedOn: string | null
  interestPaid: Money; createdBy: string; releasedTo: string | null
}
export interface GoldList {
  items: GoldListItem[]; count: number; totalPrincipal: Money; totalOutstanding: Money; totalNetWeight: Money; businessDate: string; days: number
  active: number; pending: number; overdue: number; dueSoon: number; closed: number; activeOutstanding: Money; activeNetWeight: Money
  todayGoldRate: Money | null; todayRateDate: string | null
}
export interface GoldPayResult { voucherId: number; voucherNo: string; penal: Money; interest: Money; principal: Money; outstanding: Money; closed: boolean }

// ---- Cash: safe, drawers and the day-end handover
export interface CashHandover {
  id: number; businessDate: string; drawerAccountNo: string; cashierId: number; cashierName: string
  denominations: Record<string, number>; looseAmount: Money; counted: Money; bookBalance: Money; difference: Money
  remarks: string | null; status: 'SUBMITTED' | 'ACCEPTED' | 'RETURNED'; submittedAt: string; decidedBy: string | null
  decidedAt: string | null; decisionNote: string | null; voucherId: number | null; voucherNo: string | null; bookNow: Money | null
}
export interface DrawerPosition {
  accountNo: string; userId: number; ownerName: string; balance: Money; waiting: CashHandover | null
  handedOverToday: number; openingToday: Money; issuedToday: Money; receivedToday: Money; paidToday: Money; handedToday: Money
}
export interface CashPosition {
  businessDate: string | null; dayOpen: boolean; safeBalance: Money; drawersTotal: Money; drawers: DrawerPosition[]
  today: CashHandover[]; canManage: boolean; myDrawer: string | null; denominations: string[]
}

// ---- Savings interest
export type InterestFrequency = 'MONTHLY' | 'QUARTERLY' | 'HALF_YEARLY' | 'YEARLY'
export interface SavingsRate { effectiveFrom: string; rate: Money; seniorExtra: Money; approvedBy: string | null }
export interface SavingsInterestSettings {
  frequency: InterestFrequency; fromDay: number; roundRupee: boolean; rate: Money; seniorExtra: Money; rateFrom: string | null; rateHistory: SavingsRate[]
}
export interface InterestMonth { month: string; minBalance: Money; rate: Money; interest: Money }
export interface InterestLine {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; senior: boolean
  balance: Money; months: InterestMonth[]; interest: Money
}
export interface InterestPreview {
  periodFrom: string | null; periodTo: string | null; frequency: InterestFrequency; fromDay: number; roundRupee: boolean
  lines: InterestLine[]; accounts: number; withoutInterest: number; total: Money; businessDate: string | null
  dueEnds: string[]; nextEnd: string | null; problem: string | null
}
export interface InterestRun {
  id: number; periodFrom: string; periodTo: string; frequency: InterestFrequency; fromDay: number; accounts: number; total: Money
  status: 'POSTED' | 'REVERSED'; voucherId: number | null; voucherNo: string | null; runBy: string; runAt: string; businessDate: string
  reversedBy: string | null; reversedAt: string | null; reverseReason: string | null; reverseVoucherId: number | null; reverseVoucherNo: string | null
}
export interface InterestRunDetail { run: InterestRun; lines: InterestLine[]; canReverse: boolean }

// ---- Recurring deposits
export interface RdScheme {
  code: string; nameEn: string; nameKn: string; months: number; rate: Money; seniorExtra: Money; womenExtra: Money; minInstalment: Money
  maxInstalment: Money | null; lateFeePer100: Money; maxMissed: number; prematurePenalty: Money; prematureMinMonths: number; isActive: boolean; sort: number
}
export interface RdQuote {
  schemeCode: string; instalment: Money; months: number; baseRate: Money; premium: Money; premiumKind: 'SENIOR' | 'WOMEN' | null; rate: Money
  openedOn: string; maturityDate: string; totalDeposit: Money; maturityAmount: Money; interest: Money; problem: string | null
}
export type RdInstalmentStatus = 'PAID' | 'PAID_LATE' | 'DUE' | 'OVERDUE' | 'UPCOMING' | 'NOT_PAID'
export interface RdScheduleRow { seq: number; dueOn: string; paidOn: string | null; fine: Money | null; fineWaived: Money | null; status: RdInstalmentStatus; voucherId: number | null; voucherNo: string | null }
export interface RdDues { dueCount: number; paid: number; missed: number; remaining: number; nextDueOn: string | null; fineNow: Money; amountToClearDues: Money; blocked: boolean; matured: boolean }
export interface RdClosureQuote { type: 'MATURITY' | 'PREMATURE'; closingOn: string; monthsHeld: number; deposited: Money; rateApplied: Money; basis: string; interest: Money; payable: Money; blocker: string | null }
export interface RdView {
  accountNo: string; status: 'ACTIVE' | 'CLOSED'; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null
  schemeCode: string; schemeNameEn: string; schemeNameKn: string; instalment: Money; months: number; rate: Money; premium: Money
  premiumKind: 'SENIOR' | 'WOMEN' | null; lateFeePer100: Money; maxMissed: number; openedOn: string; maturityDate: string; maturityAmount: Money
  balance: Money; instalmentsPaid: number; finesPaid: Money; finesWaived: Money; closedOn: string | null; closureType: 'MATURITY' | 'PREMATURE' | null
  interestPaid: Money; allowedBy: string | null; allowedAt: string | null; openVoucherId: number | null; openVoucherNo: string | null
  closeVoucherId: number | null; closeVoucherNo: string | null; openedBy: string; businessDate: string; dues: RdDues; closure: RdClosureQuote | null
  schedule: RdScheduleRow[]
}
export interface RdPayResult { voucherId: number; voucherNo: string; instalments: number; amount: Money; fine: Money; waived: Money; total: Money }
export type RdViewKind = 'ACTIVE' | 'DUE' | 'DEFAULT' | 'MATURED' | 'CLOSED' | 'ALL'
export interface RdListItem {
  accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; schemeCode: string; instalment: Money
  months: number; rate: Money; openedOn: string; maturityDate: string; maturityAmount: Money; instalmentsPaid: number; dueCount: number
  missed: number; blocked: boolean; balance: Money; status: 'ACTIVE' | 'CLOSED'; closedOn: string | null; closureType: string | null
}
export interface RdList {
  items: RdListItem[]; count: number; totalBalance: Money; monthlyCollection: Money; businessDate: string
  active: number; due: number; defaulted: number; matured: number; closed: number
}

// ---- Loans against deposits
export interface DlSettings { ltv: Money; margin: Money; penal: Money; minAmount: Money; pigmyLtv: Money }
export interface DlQuote {
  depositAccountNo: string; depositKind: 'FIXED' | 'RECURRING' | 'PIGMY'; memberId: number; memberName: string; depositBalance: Money; depositRate: Money
  depositMaturity: string; ltv: Money; eligible: Money; rate: Money; penalRate: Money; dueDate: string; minAmount: Money; lienLoanId: number | null
  lienAccountNo: string | null; problem: string | null
}
export interface DlLien { id: number; accountNo: string; outstanding: Money; toSettle: Money; dueDate: string }
export interface DlTxn {
  voucherId: number; voucherNo: string; postedAt: string; businessDate: string; kind: 'DISBURSE' | 'PAYMENT' | 'CLOSURE' | 'FROM_DEPOSIT' | 'REVERSAL' | string
  principal: Money; interest: Money; penal: Money; narration: string | null; by: string; reversed: boolean
}
export interface DlView {
  id: number; accountNo: string; status: 'ACTIVE' | 'CLOSED'; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null
  depositAccountNo: string; depositKind: 'FIXED' | 'RECURRING' | 'PIGMY'; depositStatus: string; depositBalance: Money; depositRate: Money; ltv: Money
  sanctionedOn: string; dueDate: string; principal: Money; outstanding: Money; rate: Money; penalRate: Money; interestPaid: Money; penalPaid: Money
  disburseTo: 'CASH' | 'SB'; closedOn: string | null; closedBy: 'REPAID' | 'DEPOSIT' | null; openVoucherId: number | null; openVoucherNo: string | null
  closeVoucherId: number | null; closeVoucherNo: string | null; createdBy: string; businessDate: string; dues: GoldDues | null; closingDues: GoldDues | null
  transactions: DlTxn[]
}
export interface DlListItem {
  id: number; accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; depositAccountNo: string
  depositKind: 'FIXED' | 'RECURRING' | 'PIGMY'; sanctionedOn: string; dueDate: string; principal: Money; outstanding: Money; rate: Money; status: 'ACTIVE' | 'CLOSED'
  closedOn: string | null; closedBy: 'REPAID' | 'DEPOSIT' | null
}
export interface DlList { items: DlListItem[]; count: number; totalOutstanding: Money; businessDate: string; active: number; overdue: number; closed: number }

// ---- Member loans with sureties
export interface LnScheme {
  code: string; nameEn: string; nameKn: string; productCode: 'SL' | 'VL'; interestGl: string; rate: Money; penalRate: Money; minAmount: Money
  maxAmount: Money; maxMonths: number; minSureties: number; maxSureties: number; processingPct: Money; processingMin: Money; isActive: boolean; sort: number
}
export interface EmiRow { seq: number; dueOn: string; emi: Money; interest: Money; principal: Money; balance: Money }
export interface LnSuretyCheck { memberId: number; memberNo: string; name: string; nameKn: string | null; phone: string | null; guarantees: number; problem: string | null }
export interface LnQuote {
  schemeCode: string; amount: Money; months: number; rate: Money; emi: Money; totalInterest: Money; processingFee: Money; netPayout: Money
  schedule: EmiRow[]; sureties: LnSuretyCheck[]; minSureties: number; maxSureties: number; problem: string | null
}
export interface LnApplyResult { id: number; status: 'ACTIVE' | 'PENDING'; accountNo: string | null; requestId: number | null; voucherNo: string | null }
export interface TermDues {
  asOf: string; outstanding: Money; interest: Money; penal: Money; overduePrincipal: Money; emisOverdue: number; daysOverdue: number
  dueNow: Money; toClose: Money; nextDueOn: string | null; nextEmi: Money
}
export type LnRowStatus = 'PLANNED' | 'PAID' | 'PART_PAID' | 'DUE' | 'OVERDUE' | 'PART_OVERDUE' | 'UPCOMING'
export interface LnScheduleRow { seq: number; dueOn: string; emi: Money; interest: Money; principal: Money; balance: Money; principalPaid: Money; status: LnRowStatus }
export interface LnTxn { voucherId: number; voucherNo: string; postedAt: string; businessDate: string; kind: string; principal: Money; interest: Money; penal: Money; fees: Money; by: string; reversed: boolean }
export interface LnView {
  id: number; accountNo: string | null; status: 'PENDING' | 'ACTIVE' | 'CLOSED' | 'REJECTED'; memberId: number; memberNo: string; memberName: string
  memberNameKn: string | null; schemeCode: string; schemeNameEn: string; schemeNameKn: string; purpose: string; appliedOn: string; sanctionedOn: string | null
  amount: Money; months: number; rate: Money; penalRate: Money; emi: Money; processingFee: Money; disburseTo: 'CASH' | 'SB'; firstDue: string | null
  lastDue: string | null; outstanding: Money; principalRepaid: Money; interestPaid: Money; penalPaid: Money; closedOn: string | null; remarks: string | null
  requestId: number | null; openVoucherId: number | null; openVoucherNo: string | null; closeVoucherId: number | null; closeVoucherNo: string | null
  createdBy: string; sanctionedBy: string | null; businessDate: string; dues: TermDues | null; sureties: LnSuretyCheck[]; schedule: LnScheduleRow[]; transactions: LnTxn[]
}
export interface LnListItem {
  id: number; accountNo: string | null; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; schemeCode: string
  status: 'PENDING' | 'ACTIVE' | 'CLOSED' | 'REJECTED'; appliedOn: string; sanctionedOn: string | null; amount: Money; months: number; emi: Money
  outstanding: Money; overduePrincipal: Money; emisOverdue: number; daysOverdue: number; dueNow: Money; lastDue: string | null; sureties: string
}
export interface LnList { items: LnListItem[]; count: number; totalOutstanding: Money; totalOverdue: Money; businessDate: string; pending: number; active: number; overdue: number; npa: number; closed: number }
export interface LnGuarantee { loanId: number; accountNo: string | null; status: string; borrowerName: string; borrowerNo: string; outstanding: Money; daysOverdue: number }

// ---- Reports: books and statements ----
export interface CashBookLine {
  voucherId: number; voucherNo: string; eventCode: string; narration: string | null
  particularsEn: string; particularsKn: string; memberName: string | null; receipt: string; payment: string
}
export interface CashBookDay { date: string; opening: string; lines: CashBookLine[]; receipts: string; payments: string; closing: string }
export interface CashBook { from: string; to: string; allBranches: boolean; opening: string; days: CashBookDay[]; receipts: string; payments: string; closing: string }

export interface HeadAmount {
  groupCode: string; groupNameEn: string; groupNameKn: string; glCode: string; nameEn: string; nameKn: string; amount: string; previous: string
}
export interface ReceiptsPayments {
  from: string; to: string; allBranches: boolean
  openingBalances: HeadAmount[]; receipts: HeadAmount[]; payments: HeadAmount[]; closingBalances: HeadAmount[]
  openingTotal: string; receiptTotal: string; paymentTotal: string; closingTotal: string
}
export interface StatementLine { code: string; nameEn: string; nameKn: string; amount: string; previous: string; heads: HeadAmount[] }
export interface ProfitLoss {
  from: string; to: string; prevFrom: string; prevTo: string; allBranches: boolean
  income: StatementLine[]; expenses: StatementLine[]
  totalIncome: string; totalExpenses: string; netProfit: string; prevIncome: string; prevExpenses: string; prevNetProfit: string
}
export interface BalanceSheet {
  asOf: string; prevAsOf: string; financialYear: string; allBranches: boolean
  capitalAndLiabilities: StatementLine[]; assets: StatementLine[]
  totalLiabilities: string; totalAssets: string; prevTotalLiabilities: string; prevTotalAssets: string
  profitThisYear: string; profitEarlierYears: string
}
export interface DcbRow {
  loanId: number; accountNo: string; memberId: number; memberNo: string; memberName: string; memberNameKn: string | null; phone: string | null
  schemeCode: string; schemeNameEn: string; schemeNameKn: string; amount: string; emi: string; sanctionedOn: string
  outstandingStart: string; disbursed: string; arrearsStart: string; currentDemand: string; totalDemand: string
  principalCollected: string; againstDemand: string; advance: string; interestCollected: string; penalCollected: string
  overdueEnd: string; daysOverdue: number; outstandingEnd: string; recoveryPct: string | null
  status: 'REGULAR' | 'OVERDUE' | 'NPA' | 'CLOSED'
}
export interface DcbTotals {
  outstandingStart: string; disbursed: string; arrearsStart: string; currentDemand: string; totalDemand: string
  principalCollected: string; againstDemand: string; advance: string; interestCollected: string; penalCollected: string
  overdueEnd: string; outstandingEnd: string; recoveryPct: string | null; loans: number; overdueLoans: number; npaLoans: number
}
export interface DcbGroup { schemeCode: string; schemeNameEn: string; schemeNameKn: string; rows: DcbRow[]; totals: DcbTotals }
export interface DcbRegister { from: string; to: string; allBranches: boolean; groups: DcbGroup[]; totals: DcbTotals }

export interface StatementEntry { date: string; voucherId: number; voucherNo: string; eventCode: string; narration: string | null; debit: string; credit: string; balance: string }
export interface StatementAccount {
  accountNo: string; kind: string; productCode: string; productNameEn: string; productNameKn: string; status: string
  openedOn: string; closedOn: string | null; isLoan: boolean; opening: string; closing: string; entries: StatementEntry[]
}
export interface MemberStatement {
  from: string; to: string; memberId: number; memberNo: string; nameEn: string; nameKn: string | null; phone: string | null
  addressEn: string | null; addressKn: string | null; status: string; accounts: StatementAccount[]
  guarantees: { loanId: number; accountNo: string | null; borrowerName: string; borrowerNameKn: string | null; borrowerNo: string; outstanding: string; status: string }[]
  totalHeld: string; totalOwed: string
}
export interface AccountsRow {
  groupCode: string; groupNameEn: string; groupNameKn: string; statement: 'BS' | 'PL'; glCode: string; nameEn: string; nameKn: string
  opening: string; debit: string; credit: string; closing: string
}
export interface AccountsReport { from: string; to: string; allBranches: boolean; rows: AccountsRow[]; totalDebit: string; totalCredit: string }
export interface MoneyRow { glCode: string; nameEn: string; nameKn: string; isCash: boolean; opening: string; in: string; out: string; closing: string }
export interface CashBankPosition { from: string; to: string; allBranches: boolean; rows: MoneyRow[]; cashClosing: string; bankClosing: string; totalClosing: string }

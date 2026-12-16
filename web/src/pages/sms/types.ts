export type SmsMode = 'OFF' | 'RECORD' | 'SEND'
export const SMS_CODES = ['SAVINGS_CREDIT', 'SAVINGS_DEBIT', 'PIGMY_COLLECT', 'LOAN_PAYMENT', 'LOAN_DUE', 'LOAN_OVERDUE', 'LOAN_PAID_OUT', 'RD_DUE', 'FD_MATURITY', 'GOLD_RETURNED'] as const
export interface SmsSettings {
  mode: SmsMode; activeSince: string | null; entityId: string | null; header: string | null; officePhone: string | null
  shortNameEn: string | null; shortNameKn: string | null; gatewayUrl: string | null; hasGatewayKey: boolean; reminderTime: string
  loanDueDays: number; rdDueDays: number; fdDays: number; overdueAfterDays: number; overdueEveryDays: number; remindersOn: string | null; problems: string[]
}
export interface SmsTemplate {
  code: string; lang: 'en' | 'kn'; body: string; varNames: string[]; dltTemplateId: string | null; isActive: boolean; memberCanStop: boolean
  sort: number; toRegister: string; sample: string; parts: number; length: number
}
export type SmsStatus = 'RECORDED' | 'QUEUED' | 'SENT' | 'FAILED' | 'SKIPPED'
export interface SmsMessage {
  id: number; memberId: number | null; memberNo: string | null; memberName: string | null; mobile: string | null; code: string; lang: string; text: string
  status: SmsStatus; reason: string | null; voucherId: number | null; voucherNo: string | null; createdAt: string; sentAt: string | null; attempts: number
  gatewayReply: string | null; isTest: boolean
}
export interface SmsMessageList { items: SmsMessage[]; count: number; recorded: number; queued: number; sent: number; failed: number; skipped: number }
export interface SmsMemberPrefs {
  memberId: number; mobile: string | null; mobileOk: boolean; lang: 'kn' | 'en'; stopped: string[]
  choices: { code: string; memberCanStop: boolean; on: boolean }[]; recent: SmsMessage[]
}
export const SMS_STATUS_COLOR: Record<SmsStatus, string> = { RECORDED: 'blue', QUEUED: 'gold', SENT: 'green', FAILED: 'red', SKIPPED: 'default' }

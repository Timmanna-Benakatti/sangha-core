import { Result } from 'antd'
import { lazy, Suspense } from 'react'
import { useTranslation } from 'react-i18next'
import { Navigate, Route, Routes } from 'react-router-dom'
import { useSession } from './auth/session'
import AppShell from './layout/AppShell'
import Login from './pages/Login'
import Today from './pages/Today'

const Counter = lazy(() => import('./pages/Counter'))
const CashPage = lazy(() => import('./pages/cash/CashPage'))
const RdNew = lazy(() => import('./pages/rd/RdNew'))
const PigmyNew = lazy(() => import('./pages/pigmy/PigmyNew'))
const PigmyRegister = lazy(() => import('./pages/pigmy/PigmyRegister'))
const PigmyPage = lazy(() => import('./pages/pigmy/PigmyPage'))
const AgentCollect = lazy(() => import('./pages/pigmy/AgentCollect'))
const CollectionSheet = lazy(() => import('./pages/pigmy/CollectionSheet'))
const PigmyAgentsPage = lazy(() => import('./pages/pigmy/AgentsPage'))
const DaySheetPrint = lazy(() => import('./pages/pigmy/DaySheetPrint'))
const ReportsLayout = lazy(() => import('./pages/reports/ReportsLayout'))
const SettingsLayout = lazy(() => import('./pages/settings/SettingsLayout'))
const SettingsHome = lazy(() => import('./pages/settings/SettingsLayout').then(m => ({ default: m.SettingsHome })))
const SmsSettingsPage = lazy(() => import('./pages/settings/SmsSettingsPage'))
const BankPayments = lazy(() => import('./pages/bank/PaymentsPage'))
const BankPaymentNew = lazy(() => import('./pages/bank/PaymentNew'))
const BankInward = lazy(() => import('./pages/bank/InwardPage'))
const BankStatement = lazy(() => import('./pages/bank/StatementPage'))
const BankSettingsPage = lazy(() => import('./pages/settings/BankSettingsPage'))
const ChequesPage = lazy(() => import('./pages/cheques/ChequesPage'))
const ChequeNew = lazy(() => import('./pages/cheques/ChequeNew'))
const ChequeAck = lazy(() => import('./pages/cheques/ChequeAck'))
const SmsOutbox = lazy(() => import('./pages/sms/SmsOutbox'))
const PigmySchemesPage = lazy(() => import('./pages/settings/PigmySchemesPage'))
const DlPage = lazy(() => import('./pages/dl/DlPage'))
const LoanNew = lazy(() => import('./pages/loans/LoanNew'))
const LoanPage = lazy(() => import('./pages/loans/LoanPage'))
const LoanRegister = lazy(() => import('./pages/loans/LoanRegister'))
const LoanSchemesPage = lazy(() => import('./pages/settings/LoanSchemesPage'))
const DlRegister = lazy(() => import('./pages/dl/DlRegister'))
const DlSettingsPage = lazy(() => import('./pages/settings/DlSettingsPage'))
const RdRegister = lazy(() => import('./pages/rd/RdRegister'))
const RdPage = lazy(() => import('./pages/rd/RdPage'))
const RdSchemesPage = lazy(() => import('./pages/settings/RdSchemesPage'))
const SavingsInterestPage = lazy(() => import('./pages/savings/SavingsInterestPage'))
const SavingsInterestSettingsPage = lazy(() => import('./pages/settings/SavingsInterestSettingsPage'))
const Members = lazy(() => import('./pages/Members'))
const MemberDetail = lazy(() => import('./pages/MemberDetail'))
const ReceiptPage = lazy(() => import('./pages/ReceiptPage'))
const LoginLog = lazy(() => import('./pages/LoginLog'))
const ActivityLog = lazy(() => import('./pages/ActivityLog'))
const QuickAdmit = lazy(() => import('./pages/admit/QuickAdmit'))
const MembershipForm = lazy(() => import('./pages/member/MembershipForm'))
const ClosureForm = lazy(() => import('./pages/member/ClosureForm'))
const UsersPage = lazy(() => import('./pages/settings/UsersPage'))
const ChangePassword = lazy(() => import('./pages/account/ChangePassword'))
const VoucherEntry = lazy(() => import('./pages/books/VoucherEntry'))
const VoucherPage = lazy(() => import('./pages/books/VoucherPage'))
const HeadsPage = lazy(() => import('./pages/books/HeadsPage'))
const LedgerPage = lazy(() => import('./pages/books/LedgerPage'))
const SanghaProfilePage = lazy(() => import('./pages/settings/SanghaProfilePage'))
const OpeningBalancesPage = lazy(() => import('./pages/settings/OpeningBalancesPage'))
const BackupsPage = lazy(() => import('./pages/settings/BackupsPage'))
const SystemLogPage = lazy(() => import('./pages/settings/SystemLogPage'))
const FdSchemesPage = lazy(() => import('./pages/settings/FdSchemesPage'))
const FdRegister = lazy(() => import('./pages/fd/FdRegister'))
const FdPayouts = lazy(() => import('./pages/fd/FdPayouts'))
const FdBond = lazy(() => import('./pages/fd/FdBond'))
const FdPayoutLog = lazy(() => import('./pages/fd/FdPayoutLog'))
const FdPage = lazy(() => import('./pages/fd/FdPage'))
const FdOpen = lazy(() => import('./pages/fd/FdOpen'))
const GoldNew = lazy(() => import('./pages/gold/GoldNew'))
const GoldRegister = lazy(() => import('./pages/gold/GoldRegister'))
const GoldPage = lazy(() => import('./pages/gold/GoldPage'))
const GoldReturnNote = lazy(() => import('./pages/gold/GoldReturnNote'))
const GoldReceipt = lazy(() => import('./pages/gold/GoldReceipt'))
const GoldSettingsPage = lazy(() => import('./pages/settings/GoldSettingsPage'))
const AdmissionChargesPage = lazy(() => import('./pages/settings/AdmissionChargesPage'))
const AdmitMember = lazy(() => import('./pages/admit/AdmitWizard'))
const Approvals = lazy(() => import('./pages/Approvals'))
const TrialBalance = lazy(() => import('./pages/Reports').then(m => ({ default: m.TrialBalance })))
const DayBook = lazy(() => import('./pages/Reports').then(m => ({ default: m.DayBook })))
const ReportsHome = lazy(() => import('./pages/reports/Registers').then(m => ({ default: m.ReportsHome })))
const CashBookPage = lazy(() => import('./pages/reports/Registers').then(m => ({ default: m.CashBookPage })))
const LoanDcbPage = lazy(() => import('./pages/reports/Registers').then(m => ({ default: m.LoanDcbPage })))
const MemberStatementPage = lazy(() => import('./pages/reports/Registers').then(m => ({ default: m.MemberStatementPage })))
const AccountsReportPage = lazy(() => import('./pages/reports/Books').then(m => ({ default: m.AccountsReportPage })))
const PigmyCollectionsPage = lazy(() => import('./pages/reports/PigmyReport').then(m => ({ default: m.PigmyCollectionsPage })))
const CashBankPage = lazy(() => import('./pages/reports/Books').then(m => ({ default: m.CashBankPage })))
const BankBookPage = lazy(() => import('./pages/reports/Books').then(m => ({ default: m.BankBookPage })))
const ProfitLossPage = lazy(() => import('./pages/reports/Statements').then(m => ({ default: m.ProfitLossPage })))
const BalanceSheetPage = lazy(() => import('./pages/reports/Statements').then(m => ({ default: m.BalanceSheetPage })))
const ReceiptsPaymentsPage = lazy(() => import('./pages/reports/Statements').then(m => ({ default: m.ReceiptsPaymentsPage })))

/** The first screen after sign-in: agents go straight to their collection list. */
function Home() {
  const { can } = useSession()
  return can('pigmy.collect') && !can('member.view') ? <Navigate to="/pigmy/my" replace /> : <Today />
}

function Guard({ permission, children }: { permission: string; children: React.ReactNode }) {
  const { can } = useSession()
  const { t } = useTranslation()
  return can(permission) ? <>{children}</> : <Result status="403" title={t('errors.FORBIDDEN')} />
}

export default function App() {
  const { auth } = useSession()
  const { t } = useTranslation()
  if (!auth) return <Login />
  if (auth.user.mustChangePassword) return <Suspense fallback={null}><ChangePassword forced /></Suspense>

  return (
    <Suspense fallback={<div className="page muted">{t('common.loading')}</div>}>
      <Routes>
        <Route element={<AppShell />}>
          <Route index element={<Home />} />
          <Route path="counter" element={<Guard permission="txn.post"><Counter /></Guard>} />
          <Route path="cash" element={<Guard permission="txn.post"><CashPage /></Guard>} />
          <Route path="rd/new" element={<Guard permission="txn.post"><RdNew /></Guard>} />
          <Route path="pigmy/new" element={<Guard permission="account.open"><PigmyNew /></Guard>} />
          <Route path="pigmy/my" element={<Guard permission="pigmy.collect"><AgentCollect /></Guard>} />
          <Route path="pigmy/sheet" element={<Guard permission="txn.post"><CollectionSheet /></Guard>} />
          <Route path="pigmy/agents" element={<Guard permission="member.view"><PigmyAgentsPage /></Guard>} />
          <Route path="pigmy/agents/:id/day" element={<DaySheetPrint />} />
          {['pigmy', 'pigmy/idle', 'pigmy/matured', 'pigmy/closed', 'pigmy/all'].map(p =>
            <Route key={p} path={p} element={<Guard permission="member.view"><PigmyRegister /></Guard>} />)}
          <Route path="pigmy/:accountNo" element={<Guard permission="member.view"><PigmyPage /></Guard>} />
          <Route path="sms" element={<Navigate to="/reports/sms" replace />} />
          {['dl', 'dl/overdue', 'dl/closed', 'dl/all'].map(p => <Route key={p} path={p} element={<Guard permission="member.view"><DlRegister /></Guard>} />)}
          <Route path="dl/:id" element={<Guard permission="member.view"><DlPage /></Guard>} />
          <Route path="loans/new" element={<Guard permission="txn.post"><LoanNew /></Guard>} />
          {['loans', 'loans/pending', 'loans/overdue', 'loans/npa', 'loans/closed', 'loans/all'].map(p => <Route key={p} path={p} element={<Guard permission="member.view"><LoanRegister /></Guard>} />)}
          <Route path="loans/:id" element={<Guard permission="member.view"><LoanPage /></Guard>} />
          {['rd', 'rd/due', 'rd/stopped', 'rd/matured', 'rd/closed', 'rd/all'].map(p => <Route key={p} path={p} element={<Guard permission="member.view"><RdRegister /></Guard>} />)}
          <Route path="rd/:accountNo" element={<Guard permission="member.view"><RdPage /></Guard>} />
          <Route path="savings/interest" element={<Guard permission="txn.approve"><SavingsInterestPage /></Guard>} />
          <Route path="members" element={<Guard permission="member.view"><Members /></Guard>} />
          <Route path="members/new" element={<Guard permission="member.create"><AdmitMember /></Guard>} />
          <Route path="members/quick" element={<Guard permission="member.create"><QuickAdmit /></Guard>} />
          <Route path="members/:id/closure-form" element={<Guard permission="member.view"><ClosureForm /></Guard>} />
          <Route path="books/new" element={<Guard permission="txn.post"><VoucherEntry /></Guard>} />
          <Route path="books/vouchers/:id" element={<Guard permission="member.view"><VoucherPage /></Guard>} />
          <Route path="books/heads" element={<Guard permission="report.view"><HeadsPage /></Guard>} />
          <Route path="books/ledger/:code" element={<Guard permission="report.view"><LedgerPage /></Guard>} />
          <Route path="fd" element={<Guard permission="member.view"><FdRegister kind="active" /></Guard>} />
          <Route path="fd/new" element={<Guard permission="txn.post"><FdOpen /></Guard>} />
          <Route path="gold/new" element={<Guard permission="txn.post"><GoldNew /></Guard>} />
          <Route path="gold" element={<Guard permission="member.view"><GoldRegister key="ACTIVE" view="ACTIVE" /></Guard>} />
          <Route path="gold/pending" element={<Guard permission="member.view"><GoldRegister key="PENDING" view="PENDING" /></Guard>} />
          <Route path="gold/overdue" element={<Guard permission="member.view"><GoldRegister key="OVERDUE" view="OVERDUE" /></Guard>} />
          <Route path="gold/due-soon" element={<Guard permission="member.view"><GoldRegister key="SOON" view="SOON" /></Guard>} />
          <Route path="gold/closed" element={<Guard permission="member.view"><GoldRegister key="CLOSED" view="CLOSED" /></Guard>} />
          <Route path="gold/all" element={<Guard permission="member.view"><GoldRegister key="ALL" view="ALL" /></Guard>} />
          <Route path="gold/:id" element={<Guard permission="member.view"><GoldPage /></Guard>} />
          <Route path="gold/:id/receipt" element={<Guard permission="member.view"><GoldReceipt /></Guard>} />
          <Route path="gold/:id/return-note" element={<Guard permission="member.view"><GoldReturnNote /></Guard>} />
          <Route path="fd/payouts" element={<Guard permission="member.view"><FdPayouts /></Guard>} />
          <Route path="fd/payout-log" element={<Guard permission="member.view"><FdPayoutLog /></Guard>} />
          <Route path="fd/premature" element={<Guard permission="member.view"><FdRegister kind="premature" /></Guard>} />
          <Route path="fd/matured" element={<Guard permission="member.view"><FdRegister kind="matured" /></Guard>} />
          <Route path="fd/:accountNo/bond" element={<Guard permission="member.view"><FdBond /></Guard>} />
          <Route path="fd/near-maturity" element={<Guard permission="member.view"><FdRegister kind="soon" /></Guard>} />
          <Route path="fd/:accountNo" element={<Guard permission="member.view"><FdPage /></Guard>} />
          <Route path="members/:id/fd/new" element={<Guard permission="txn.post"><FdOpen /></Guard>} />
          <Route path="account/password" element={<ChangePassword />} />
          <Route path="members/:id/form" element={<Guard permission="member.view"><MembershipForm /></Guard>} />
          <Route path="members/:id" element={<Guard permission="member.view"><MemberDetail /></Guard>} />
          <Route path="vouchers/:id" element={<Guard permission="member.view"><ReceiptPage /></Guard>} />
          <Route path="activity" element={<Guard permission="audit.view"><ActivityLog /></Guard>} />
          <Route path="activity/logins" element={<Guard permission="audit.view"><LoginLog /></Guard>} />
          <Route path="approvals" element={<Guard permission="txn.post"><Approvals /></Guard>} />
          <Route path="members/:id/statement" element={<Guard permission="member.view"><MemberStatementPage /></Guard>} />
          <Route path="cheques" element={<Guard permission="member.view"><ChequesPage /></Guard>} />
          <Route path="bank" element={<Guard permission="member.view"><BankPayments /></Guard>} />
          <Route path="bank/pay/new" element={<Guard permission="txn.post"><BankPaymentNew /></Guard>} />
          <Route path="bank/in" element={<Guard permission="member.view"><BankInward /></Guard>} />
          <Route path="bank/statement" element={<Guard permission="member.view"><BankStatement /></Guard>} />
          <Route path="cheques/new" element={<Guard permission="txn.post"><ChequeNew /></Guard>} />
          <Route path="cheques/:id/print" element={<Guard permission="member.view"><ChequeAck /></Guard>} />
          <Route path="reports" element={<Guard permission="report.view"><ReportsLayout /></Guard>}>
            <Route index element={<ReportsHome />} />
            <Route path="sms" element={<SmsOutbox />} />
            <Route path="trial-balance" element={<TrialBalance />} />
            <Route path="day-book" element={<DayBook />} />
            <Route path="cash-book" element={<CashBookPage />} />
            <Route path="receipts-payments" element={<ReceiptsPaymentsPage />} />
            <Route path="profit-loss" element={<ProfitLossPage />} />
            <Route path="balance-sheet" element={<BalanceSheetPage />} />
            <Route path="loan-dcb" element={<LoanDcbPage />} />
            <Route path="accounts" element={<AccountsReportPage />} />
            <Route path="pigmy" element={<PigmyCollectionsPage />} />
            <Route path="cash-bank" element={<CashBankPage />} />
            <Route path="bank-book" element={<BankBookPage />} />
          </Route>
          <Route path="settings" element={<SettingsLayout />}>
            <Route index element={<SettingsHome />} />
            <Route path="sms" element={<Guard permission="settings.edit"><SmsSettingsPage /></Guard>} />
            <Route path="pigmy-schemes" element={<Guard permission="settings.edit"><PigmySchemesPage /></Guard>} />
            <Route path="loan-schemes" element={<Guard permission="settings.edit"><LoanSchemesPage /></Guard>} />
            <Route path="deposit-loans" element={<Guard permission="settings.edit"><DlSettingsPage /></Guard>} />
            <Route path="rd-schemes" element={<Guard permission="settings.edit"><RdSchemesPage /></Guard>} />
            <Route path="savings-interest" element={<Guard permission="settings.edit"><SavingsInterestSettingsPage /></Guard>} />
            <Route path="profile" element={<Guard permission="settings.edit"><SanghaProfilePage /></Guard>} />
            <Route path="opening" element={<Guard permission="settings.edit"><OpeningBalancesPage /></Guard>} />
            <Route path="backups" element={<Guard permission="settings.edit"><BackupsPage /></Guard>} />
            <Route path="system-log" element={<Guard permission="settings.edit"><SystemLogPage /></Guard>} />
            <Route path="bank" element={<Guard permission="settings.edit"><BankSettingsPage /></Guard>} />
            <Route path="fd-schemes" element={<Guard permission="settings.edit"><FdSchemesPage /></Guard>} />
            <Route path="gold" element={<Guard permission="member.view"><GoldSettingsPage /></Guard>} />
            <Route path="users" element={<Guard permission="user.manage"><UsersPage /></Guard>} />
            <Route path="admission-charges" element={<Guard permission="member.view"><AdmissionChargesPage /></Guard>} />
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Routes>
    </Suspense>
  )
}

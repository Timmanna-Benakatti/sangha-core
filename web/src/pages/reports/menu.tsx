import { BankOutlined, BookOutlined, FundOutlined, MessageOutlined, ReconciliationOutlined, SolutionOutlined, SwapOutlined, TableOutlined,
  TeamOutlined, UnorderedListOutlined, WalletOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import type { FrameGroup } from '../../components/SectionFrame'

/** Every report, grouped by how often it is looked at. */
export function useReportsMenu(): FrameGroup[] {
  const { t } = useTranslation()
  return [
    { key: 'daily', title: t('rep.daily'), items: [
      { path: '/reports/cash-book', icon: <BankOutlined />, title: t('rep.cash'), text: t('rep.cashText') },
      { path: '/reports/day-book', icon: <BookOutlined />, title: t('reports.dayBook'), text: t('rep.dayBookText') },
      { path: '/reports/cash-bank', icon: <WalletOutlined />, title: t('rep.cashBank'), text: t('rep.cashBankText') },
      { path: '/reports/pigmy', icon: <TeamOutlined />, title: t('rep.pigmy'), text: t('rep.pigmyText') },
      { path: '/reports/sms', icon: <MessageOutlined />, title: t('sms.outbox'), text: t('rep.smsText') },
    ] },
    { key: 'monthly', title: t('rep.monthly'), items: [
      { path: '/reports/receipts-payments', icon: <SwapOutlined />, title: t('rep.rp'), text: t('rep.rpText') },
      { path: '/reports/loan-dcb', icon: <SolutionOutlined />, title: t('rep.dcb'), text: t('rep.dcbText') },
      { path: '/reports/bank-book', icon: <BankOutlined />, title: t('rep.bankBook'), text: t('rep.bankBookText') },
      { path: '/reports/accounts', icon: <UnorderedListOutlined />, title: t('rep.accountsRep'), text: t('rep.accountsText') },
    ] },
    { key: 'annual', title: t('rep.annual'), items: [
      { path: '/reports/balance-sheet', icon: <ReconciliationOutlined />, title: t('rep.bs'), text: t('rep.bsText') },
      { path: '/reports/profit-loss', icon: <FundOutlined />, title: t('rep.pl'), text: t('rep.plText') },
      { path: '/reports/trial-balance', icon: <TableOutlined />, title: t('reports.trialBalance'), text: t('rep.tbText') },
    ] },
  ]
}

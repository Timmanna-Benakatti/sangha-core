import { ArrowDownOutlined, PlusCircleOutlined, ArrowUpOutlined, BankOutlined, CalendarOutlined, FileTextOutlined, GoldOutlined, ProfileOutlined, ReconciliationOutlined, StopOutlined, SolutionOutlined, FieldTimeOutlined, CreditCardOutlined } from '@ant-design/icons'
import { Button, Tooltip } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import type { MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { OpenSavingsModal } from './OpenSavingsModal'

/**
 * Quick actions for this member. Deposit and withdraw open the counter on the member's savings account.
 * FD, RD and loans are shown where they will live, disabled until those modules are built.
 */
export function MemberActions({ m, closurePending, onPassbook, onClose }: { m: MemberDetail; closurePending: boolean; onPassbook: () => void; onClose: () => void }) {
  const { t } = useTranslation()
  const nav = useNavigate()
  const { can } = useSession()
  const sb = m.accounts.find(a => a.productKind === 'SAVINGS' && a.status === 'ACTIVE')
  const canPost = can('txn.post') && m.status === 'ACTIVE'
  const noSb = closurePending ? t('closure.pending') : !sb ? t('member.act.noSavings') : !canPost ? t('member.act.notAllowed') : undefined

  const go = (mode: 'deposit' | 'withdraw') => sb && nav(`/counter?account=${sb.accountNo}&mode=${mode}`)
  // Admitted without savings (or the old one was closed): offer to open one in place of deposit and withdraw
  const canOpenSb = !m.accounts.some(a => a.productKind === 'SAVINGS' && a.status !== 'CLOSED') && canPost && can('account.open') && !closurePending
  const [opening, setOpening] = useState(false)

  return (
    <div className="member-actions no-print" role="toolbar" aria-label={t('member.act.label')}>
      {canOpenSb && <Button type="primary" icon={<PlusCircleOutlined />} onClick={() => setOpening(true)} className="act-open-sb">{t('member.sbOpen.button')}</Button>}
      {opening && <OpenSavingsModal m={m} onClose={() => setOpening(false)} />}
      <Tooltip title={noSb}>
        <span><Button type="primary" icon={<ArrowDownOutlined />} disabled={!!noSb} onClick={() => go('deposit')} className="act-deposit">{t('counter.deposit')}</Button></span>
      </Tooltip>
      <Tooltip title={noSb}>
        <span><Button icon={<ArrowUpOutlined />} disabled={!!noSb} onClick={() => go('withdraw')} className="act-withdraw">{t('counter.withdraw')}</Button></span>
      </Tooltip>
      <span className="act-divider act-later" aria-hidden />
      <Tooltip title={!canPost ? t('member.act.notAllowed') : closurePending ? t('closure.pending') : undefined}>
        <span><Button icon={<BankOutlined />} disabled={!canPost || closurePending} onClick={() => nav(`/members/${m.id}/fd/new`)}>{t('member.act.newFd')}</Button></span>
      </Tooltip>
      <Tooltip title={!canPost ? t('member.act.notAllowed') : closurePending ? t('closure.pending') : undefined}>
        <span><Button icon={<CalendarOutlined />} disabled={!canPost || closurePending} onClick={() => nav(`/rd/new?member=${m.id}`)}>{t('member.act.newRd')}</Button></span>
      </Tooltip>
      <Tooltip title={!can('account.open') ? t('member.act.notAllowed') : closurePending ? t('closure.pending') : undefined}>
        <span><Button icon={<FieldTimeOutlined />} disabled={!can('account.open') || closurePending} onClick={() => nav(`/pigmy/new?member=${m.id}`)}>{t('member.act.newPigmy')}</Button></span>
      </Tooltip>
      <Tooltip title={!canPost ? t('member.act.notAllowed') : undefined}>
        <span><Button icon={<CreditCardOutlined />} disabled={!canPost} onClick={() => nav(`/cheques/new?member=${m.id}`)}>{t('chq.receive')}</Button></span>
      </Tooltip>
      <Tooltip title={!canPost ? t('member.act.notAllowed') : closurePending ? t('closure.pending') : undefined}>
        <span><Button icon={<GoldOutlined />} disabled={!canPost || closurePending} onClick={() => nav(`/gold/new?member=${m.id}`)}>{t('gold.newLoan')}</Button></span>
      </Tooltip>
      <Tooltip title={!canPost ? t('member.act.notAllowed') : closurePending ? t('closure.pending') : undefined}>
        <span><Button icon={<SolutionOutlined />} disabled={!canPost || closurePending} onClick={() => nav(`/loans/new?member=${m.id}`)}>{t('ln.newShort')}</Button></span>
      </Tooltip>
      <span className="act-divider" aria-hidden />
      <Button icon={<FileTextOutlined />} onClick={onPassbook}>{t('member.tabs.passbook')}</Button>
      <Button icon={<ReconciliationOutlined />} onClick={() => nav(`/members/${m.id}/statement`)}>{t('member.act.statement')}</Button>
      <Button icon={<ProfileOutlined />} onClick={() => nav(`/members/${m.id}/form`)}>{t('member.act.form')}</Button>
      {m.status === 'ACTIVE' && !closurePending && can('txn.post') && <Button danger icon={<StopOutlined />} onClick={onClose}>{t('member.act.close')}</Button>}
      {m.status === 'CLOSED' && <Button icon={<StopOutlined />} onClick={() => nav(`/members/${m.id}/closure-form`)}>{t('member.act.closureForm')}</Button>}
    </div>
  )
}

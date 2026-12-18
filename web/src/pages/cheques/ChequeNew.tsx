import { ArrowLeftOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Input, InputNumber, Select, Skeleton } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberDetail } from '../../api/types'
import { useBranchSession } from '../../api/queries'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey } from '../../lib/money'
import { CHEQUE_PURPOSES, type Cheque } from './types'

/**
 * Taking a cheque in at the counter. Nothing is posted: the member gets an acknowledgement, and the
 * money reaches their savings only when the bank has credited the cheque.
 */
export default function ChequeNew() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const memberId = Number(params.get('member')) || null
  if (!memberId) return <MemberPicker title={t('chq.receive')} intro={t('chq.pickIntro')} onPick={id => setParams({ member: String(id) })} />
  return <ChequeForm memberId={memberId} />
}

function ChequeForm({ memberId }: { memberId: number }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { message } = App.useApp()
  const [params] = useSearchParams()
  const session = useBranchSession()
  const today = session.data?.day ? dayjs(session.data.day.businessDate) : dayjs()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const [purpose, setPurpose] = useState<string>(params.get('purpose') ?? 'SAVINGS')
  const [forAccount, setForAccount] = useState<string | null>(params.get('for'))
  const [chequeNo, setChequeNo] = useState('')
  const [chequeDate, setChequeDate] = useState<Dayjs | null>(null)
  const [bank, setBank] = useState('')
  const [drawer, setDrawer] = useState('')
  const [amount, setAmount] = useState<number | null>(params.get('amount') ? Number(params.get('amount')) : null)
  const [notes, setNotes] = useState('')
  const [key] = useState(() => newKey('chq'))
  const save = useMutation({
    mutationFn: () => api<Cheque>('/cheques', {
      body: {
        memberId, purpose, forAccountNo: forAccount, chequeNo, chequeDate: (chequeDate ?? today).format('YYYY-MM-DD'), draweeBank: bank,
        drawerName: drawer || null, amount, notes: notes || null, idempotencyKey: key,
      },
    }),
    onSuccess: c => { message.success(t('chq.receivedOk')); nav(`/cheques/${c.id}/print`, { replace: true }) },
    onError: e => message.error(errorText(e)),
  })
  const m = member.data
  if (member.isLoading || !m) return <div className="page"><Skeleton active /></div>
  const savings = m.accounts.find(a => a.productKind === 'SAVINGS' && a.status === 'ACTIVE')
  const loanish = purpose === 'LOAN_CLOSE' || purpose === 'LOAN_PAYMENT'
  const accounts = m.accounts.filter(a => a.status === 'ACTIVE' && (loanish ? a.productKind === 'LOAN' : a.productKind !== 'SHARE' && a.productKind !== 'SAVINGS'))
  const d = chequeDate ?? today
  const stale = !d.isAfter(today.subtract(3, 'month'))
  const ok = savings && chequeNo.length === 6 && bank.trim() && (amount ?? 0) > 0 && !stale
  return (
    <div className="page" style={{ maxWidth: 760 }}>
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
      </div>
      <h1 className="page-title">{t('chq.receive')}</h1>
      <Card size="small" style={{ marginBottom: 12 }}>
        <strong>{name(m.nameEn, m.nameKn)}</strong> <span className="num muted">{m.memberNo}</span>
        {savings ? <div className="muted small">{t('chq.willCredit', { sb: savings.accountNo })}</div> : null}
      </Card>
      {!savings && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('chq.noSavings')}
        action={<Link to={`/members/${memberId}`}>{t('chq.openMember')}</Link>} />}
      <Card size="small">
        <div className="form-row">
          <label className="field"><span>{t('chq.for')}</span>
            <Select value={purpose} onChange={v => { setPurpose(v); setForAccount(null) }} options={CHEQUE_PURPOSES.map(p => ({ value: p, label: t(`chq.purpose.${p}`) }))} /></label>
          {purpose !== 'SAVINGS' && purpose !== 'OTHER' && (
            <label className="field"><span>{t('chq.forAccount')}</span>
              <Select allowClear value={forAccount ?? undefined} onChange={v => setForAccount(v ?? null)} placeholder={t('chq.forAccountPh')}
                options={accounts.map(a => ({ value: a.accountNo, label: `${a.accountNo} · ${name(a.productNameEn, a.productNameKn)}` }))} /></label>
          )}
        </div>
        <div className="form-row three">
          <label className="field"><span>{t('chq.chequeNo')}</span>
            <Input value={chequeNo} inputMode="numeric" maxLength={6} placeholder="000123" onChange={e => setChequeNo(e.target.value.replace(/\D/g, ''))} /></label>
          <label className="field"><span>{t('chq.chequeDate')}</span>
            <DatePicker value={d} format="DD-MM-YYYY" allowClear={false} onChange={v => setChequeDate(v)} style={{ width: '100%' }} /></label>
          <label className="field"><span>{t('chq.amount')}</span>
            <InputNumber min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%' }} /></label>
        </div>
        {amount ? <p className="muted small" style={{ marginTop: -4 }}>{amountInWords(Math.round(amount * 100))}</p> : null}
        {stale && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('chq.staleWarn')} />}
        {d.isAfter(today) && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('chq.postDatedWarn', { date: d.format('DD-MM-YYYY') })} />}
        <div className="form-row">
          <label className="field"><span>{t('chq.bank')}</span>
            <Input value={bank} maxLength={80} placeholder={t('chq.bankPh')} onChange={e => setBank(e.target.value)} /></label>
          <label className="field"><span>{t('chq.drawer')}</span>
            <Input value={drawer} maxLength={120} placeholder={t('chq.drawerPh')} onChange={e => setDrawer(e.target.value)} /></label>
        </div>
        <label className="field"><span>{t('chq.notes')}</span><Input value={notes} maxLength={300} onChange={e => setNotes(e.target.value)} /></label>
        {loanish && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('chq.loanHint')} />}
        <Button type="primary" size="large" disabled={!ok} loading={save.isPending} onClick={() => save.mutate()}>
          {t('chq.receiveOk', { amount: formatMoney(String(amount ?? 0)) })}
        </Button>
      </Card>
    </div>
  )
}

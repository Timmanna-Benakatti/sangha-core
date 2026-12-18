import { CheckCircleOutlined, CloseCircleOutlined, PlusOutlined, PrinterOutlined, RollbackOutlined, BankOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Empty, Grid, Input, InputNumber, Modal, Radio, Segmented, Select, Skeleton, Space, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { CHEQUE_COLOR, type Cheque, type ChequeBank, type ChequeList, type ChequeStatus } from './types'

const VIEWS = ['OPEN', 'RECEIVED', 'DEPOSITED', 'CLEARED', 'BOUNCED', 'RETURNED', 'ALL'] as const
const rs = (v: string | number) => `₹ ${formatMoney(typeof v === 'number' ? v.toFixed(2) : v)}`
const date = (d: string | null) => d ? dayjs(d).format('DD-MM-YYYY') : ''

/**
 * Cheques brought in by members, from the office to the bank and back. Only when the bank has credited a cheque
 * is the member's savings credited; from there it pays the loan or deposit it was meant for.
 */
export default function ChequesPage() {
  const { t } = useTranslation()
  const nav = useNavigate()
  const { can } = useSession()
  const [view, setView] = useState<'OPEN' | ChequeStatus | 'ALL'>('OPEN')
  const [q, setQ] = useState('')
  const phone = !Grid.useBreakpoint().md
  const list = useQuery({
    queryKey: ['cheques', view, q],
    queryFn: () => api<ChequeList>(`/cheques?${view === 'ALL' ? '' : `status=${view}&`}q=${encodeURIComponent(q)}`),
  })
  const [act, setAct] = useState<{ c: Cheque; kind: 'deposit' | 'clear' | 'bounce' | 'return' } | null>(null)
  const d = list.data
  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('chq.title')}</h1>
        {can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/cheques/new')}>{t('chq.receive')}</Button>}
      </div>
      <p className="muted" style={{ marginTop: 0 }}>{t('chq.intro')}</p>
      {d && (
        <div className="report-kpis">
          <div className={d.inHand > 0 ? 'warn' : ''}><span>{t('chq.inHand')}</span><strong className="num">{d.inHand} · {rs(d.inHandAmount)}</strong></div>
          <div className={d.atBank > 0 ? 'warn' : ''}><span>{t('chq.atBank')}</span><strong className="num">{d.atBank} · {rs(d.atBankAmount)}</strong></div>
          <div className="good"><span>{t('chq.st.CLEARED')}</span><strong className="num">{d.cleared}</strong></div>
          <div><span>{t('chq.st.BOUNCED')}</span><strong className="num">{d.bounced}</strong></div>
        </div>
      )}
      <div className="fd-filters">
        {phone
          ? <Select value={view} onChange={setView} style={{ minWidth: 200 }} options={VIEWS.map(s => ({ value: s, label: t(`chq.view.${s}`) }))} />
          : <Segmented value={view} onChange={v => setView(v as typeof view)} options={VIEWS.map(s => ({ value: s, label: t(`chq.view.${s}`) }))} />}
        <Input.Search allowClear placeholder={t('chq.find')} onSearch={setQ} style={{ maxWidth: 280 }} />
      </div>
      {list.isLoading ? <Skeleton active /> : !d || d.items.length === 0 ? <Empty description={t('chq.none')} /> : (
        <div className="cheque-list">
          {d.items.map(c => <ChequeRow key={c.id} c={c} onAct={kind => setAct({ c, kind })} />)}
        </div>
      )}
      {act?.kind === 'deposit' && <DepositModal c={act.c} onDone={() => setAct(null)} />}
      {act?.kind === 'clear' && <ClearModal c={act.c} onDone={() => setAct(null)} />}
      {act?.kind === 'bounce' && <BounceModal c={act.c} onDone={() => setAct(null)} />}
      {act?.kind === 'return' && <ReturnModal c={act.c} onDone={() => setAct(null)} />}
    </div>
  )
}

function ChequeRow({ c, onAct }: { c: Cheque; onAct: (k: 'deposit' | 'clear' | 'bounce' | 'return') => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const nav = useNavigate()
  const { can } = useSession()
  const forLoan = c.purpose === 'LOAN_CLOSE' || c.purpose === 'LOAN_PAYMENT'
  return (
    <div className={`cheque-row st-${c.status}`}>
      <div className="cheque-main">
        <div className="cheque-amount num">{rs(c.amount)}</div>
        <div>
          <strong>{t('chq.chequeNo')} <span className="num">{c.chequeNo}</span></strong> · {c.draweeBank} · <span className="num">{date(c.chequeDate)}</span>
          {c.postDated && <Tag color="purple" style={{ marginLeft: 8 }}>{t('chq.postDated')}</Tag>}
          {c.stale && <Tag color="red" style={{ marginLeft: 8 }}>{t('chq.stale')}</Tag>}
        </div>
        <div className="muted small">
          <Link to={`/members/${c.memberId}`}>{name(c.memberName, c.memberNameKn)}</Link> <span className="num">{c.memberNo}</span>
          {c.drawerName && <> · {t('chq.drawnBy', { name: c.drawerName })}</>}
          {' · '}{t(`chq.purpose.${c.purpose}`)}{c.forAccountNo && <> <span className="num">{c.forAccountNo}</span></>}
        </div>
        <div className="muted small cheque-trail">
          {t('chq.trail.received', { date: date(c.receivedOn), by: c.receivedBy })}
          {c.depositedOn && <> · {t('chq.trail.deposited', { date: date(c.depositedOn), bank: c.bankName })}</>}
          {c.clearedOn && <> · {t('chq.trail.cleared', { date: date(c.clearedOn), sb: c.sbAccountNo })} {c.voucherId && <Link className="num" to={`/books/vouchers/${c.voucherId}`}>{c.voucherNo}</Link>}</>}
          {c.bouncedOn && <> · {t('chq.trail.bounced', { date: date(c.bouncedOn), reason: c.bounceReason })}{Number(c.bounceCharge) > 0 && <> ({t('chq.chargeTaken', { amount: formatMoney(c.bounceCharge) })})</>}</>}
          {c.status === 'RETURNED' && <> · {t('chq.trail.returned', { reason: c.bounceReason })}</>}
        </div>
        {c.status === 'CLEARED' && forLoan && c.forLink && c.forStatus === 'ACTIVE' && (
          <Alert type="success" showIcon style={{ marginTop: 8 }} title={t('chq.nextLoan', { sb: c.sbAccountNo, account: c.forAccountNo })}
            action={<Button size="small" type="primary" onClick={() => nav(c.forLink!)}>{t(c.purpose === 'LOAN_CLOSE' ? 'chq.goClose' : 'chq.goPay')}</Button>} />
        )}
      </div>
      <div className="cheque-side">
        <Tag color={CHEQUE_COLOR[c.status]}>{t(`chq.st.${c.status}`)}</Tag>
        <Space wrap size={6} className="no-print">
          <Button size="small" icon={<PrinterOutlined />} onClick={() => nav(`/cheques/${c.id}/print`)}>{t('chq.ack')}</Button>
          {c.status === 'RECEIVED' && can('txn.post') && !c.postDated && !c.stale && <Button size="small" type="primary" icon={<BankOutlined />} onClick={() => onAct('deposit')}>{t('chq.sendToBank')}</Button>}
          {c.status === 'RECEIVED' && can('txn.post') && <Button size="small" icon={<RollbackOutlined />} onClick={() => onAct('return')}>{t('chq.handBack')}</Button>}
          {c.status === 'DEPOSITED' && can('txn.approve') && <Button size="small" type="primary" icon={<CheckCircleOutlined />} onClick={() => onAct('clear')}>{t('chq.cleared')}</Button>}
          {c.status === 'DEPOSITED' && can('txn.approve') && <Button size="small" danger icon={<CloseCircleOutlined />} onClick={() => onAct('bounce')}>{t('chq.bounced')}</Button>}
        </Space>
      </div>
    </div>
  )
}

function useAct(onDone: () => void) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  return (fn: () => Promise<unknown>, ok: string) => ({
    mutationFn: fn,
    onSuccess: () => { message.success(t(ok)); void qc.invalidateQueries({ queryKey: ['cheques'] }); void qc.invalidateQueries({ queryKey: ['member'] }); onDone() },
    onError: (e: unknown) => message.error(errorText(e)),
  })
}

function Facts({ c }: { c: Cheque }) {
  const { t } = useTranslation()
  const name = useLocalName()
  return (
    <dl className="fd-quote">
      <div><dt>{t('chq.member')}</dt><dd>{name(c.memberName, c.memberNameKn)} <span className="num">{c.memberNo}</span></dd></div>
      <div><dt>{t('chq.cheque')}</dt><dd className="num">{c.chequeNo} · {c.draweeBank} · {date(c.chequeDate)}</dd></div>
      <div className="big"><dt>{t('chq.amount')}</dt><dd className="num">{rs(c.amount)}</dd></div>
    </dl>
  )
}

function DepositModal({ c, onDone }: { c: Cheque; onDone: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const banks = useQuery({ queryKey: ['cheques', 'banks'], queryFn: () => api<ChequeBank[]>('/cheques/banks') })
  const [gl, setGl] = useState<string | null>(null)
  const bank = gl ?? banks.data?.[0]?.code ?? null
  const go = useMutation(useAct(onDone)(() => api(`/cheques/${c.id}/deposit`, { body: { bankGl: bank } }), 'chq.depositedOk'))
  return (
    <Modal open onCancel={onDone} title={t('chq.depositTitle')} okText={t('chq.sendToBank')} okButtonProps={{ disabled: !bank, loading: go.isPending }} onOk={() => go.mutate()}>
      <Facts c={c} />
      <label className="field" style={{ marginTop: 12 }}><span>{t('chq.intoBank')}</span>
        <Select value={bank ?? undefined} onChange={setGl} loading={banks.isLoading} options={(banks.data ?? []).map(b => ({ value: b.code, label: `${b.code} · ${name(b.nameEn, b.nameKn)}` }))} /></label>
      <p className="muted small">{t('chq.depositHint')}</p>
    </Modal>
  )
}

function ClearModal({ c, onDone }: { c: Cheque; onDone: () => void }) {
  const { t } = useTranslation()
  const [key] = useState(() => newKey('chqclear'))
  const go = useMutation(useAct(onDone)(() => api(`/cheques/${c.id}/clear`, { body: { idempotencyKey: key } }), 'chq.clearedOk'))
  return (
    <Modal open onCancel={onDone} title={t('chq.clearTitle')} okText={t('chq.clearOk', { amount: formatMoney(c.amount) })} okButtonProps={{ loading: go.isPending }} onOk={() => go.mutate()}>
      <Facts c={c} />
      <Alert type="info" showIcon style={{ marginTop: 12 }} title={t('chq.clearHint', { bank: c.bankName, sb: c.sbAccountNo })} />
    </Modal>
  )
}

function BounceModal({ c, onDone }: { c: Cheque; onDone: () => void }) {
  const { t } = useTranslation()
  const drawer = useDrawer()
  const [reason, setReason] = useState('')
  const [charge, setCharge] = useState<number | null>(0)
  const [from, setFrom] = useState<'CASH' | 'SB'>('SB')
  const [key] = useState(() => newKey('chqbounce'))
  const go = useMutation(useAct(onDone)(() => api(`/cheques/${c.id}/bounce`, { body: { reason, charge: charge ?? 0, chargeFrom: (charge ?? 0) > 0 ? from : null, idempotencyKey: key } }), 'chq.bouncedOk'))
  return (
    <Modal open onCancel={onDone} title={t('chq.bounceTitle')} okText={t('chq.bounced')} okButtonProps={{ danger: true, disabled: !reason.trim(), loading: go.isPending }} onOk={() => go.mutate()}>
      <Facts c={c} />
      <label className="field" style={{ marginTop: 12 }}><span>{t('chq.bankReason')}</span>
        <Select showSearch value={reason || undefined} onChange={setReason} onSearch={v => v && setReason(v)} placeholder={t('chq.bankReasonPh')}
          options={['FUNDS_INSUFFICIENT', 'SIGNATURE', 'AMOUNT_MISMATCH', 'STOPPED', 'ACCOUNT_CLOSED', 'STALE', 'OTHER'].map(r => ({ value: t(`chq.reason.${r}`), label: t(`chq.reason.${r}`) }))} /></label>
      <label className="field"><span>{t('chq.charge')}</span>
        <InputNumber min={0} precision={2} prefix="₹" value={charge} onChange={setCharge} style={{ width: 180 }} /></label>
      {(charge ?? 0) > 0 && (
        <Radio.Group value={from} onChange={e => setFrom(e.target.value)} optionType="button"
          options={[{ value: 'SB', label: t('chq.fromSavings', { amount: formatMoney(c.sbBalance) }) }, { value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }]} />
      )}
      <p className="muted small" style={{ marginTop: 10 }}>{t('chq.bounceHint')}</p>
    </Modal>
  )
}

function ReturnModal({ c, onDone }: { c: Cheque; onDone: () => void }) {
  const { t } = useTranslation()
  const [reason, setReason] = useState('')
  const go = useMutation(useAct(onDone)(() => api(`/cheques/${c.id}/return`, { body: { reason } }), 'chq.returnedOk'))
  return (
    <Modal open onCancel={onDone} title={t('chq.returnTitle')} okText={t('chq.handBack')} okButtonProps={{ disabled: !reason.trim(), loading: go.isPending }} onOk={() => go.mutate()}>
      <Facts c={c} />
      <label className="field" style={{ marginTop: 12 }}><span>{t('chq.returnWhy')}</span>
        <Input value={reason} onChange={e => setReason(e.target.value)} placeholder={t('chq.returnPh')} maxLength={200} /></label>
    </Modal>
  )
}

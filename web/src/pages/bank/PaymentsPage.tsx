import { CheckOutlined, CloseOutlined, PlusOutlined, StopOutlined, SyncOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Empty, Grid, Input, Modal, Segmented, Select, Skeleton, Space, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { BankModeBanner } from './common'
import { rs } from './money'
import { BankSectionTabs } from './sections'
import { PAY_COLOR, type BankPayment, type PaymentList } from './types'

const VIEWS = ['OPEN', 'PREPARED', 'SENT', 'PAID', 'PROBLEM', 'ALL'] as const

/**
 * Payments from members' savings to their own bank accounts. The clerk prepares, someone else approves; the money leaves
 * savings when the bank takes it and comes back on its own if the bank cannot pay.
 */
export default function PaymentsPage() {
  const { t } = useTranslation()
  const nav = useNavigate()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { can } = useSession()
  const qc = useQueryClient()
  const phone = !Grid.useBreakpoint().md
  const [view, setView] = useState<(typeof VIEWS)[number]>('OPEN')
  const list = useQuery({
    queryKey: ['bank', 'payments', view],
    queryFn: () => api<PaymentList>(`/bank/payments?${view === 'ALL' ? '' : `status=${view}`}`),
    refetchInterval: q => (q.state.data?.atBank ?? 0) > 0 ? 4000 : false,
  })
  const refresh = useMutation({
    mutationFn: () => api<{ paid: number; failed: number; posted: number }>('/bank/refresh', { method: 'POST' }),
    onSuccess: r => { void qc.invalidateQueries({ queryKey: ['bank'] }); message.info(t('bank.pay.checked', r)) },
    onError: e => message.error(errorText(e)),
  })
  const d = list.data
  return (
    <div className="page page-wide">
      <BankSectionTabs />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('bank.pay.title')}</h1>
        {can('txn.post') && <Button icon={<SyncOutlined />} loading={refresh.isPending} onClick={() => refresh.mutate()}>{t('bank.pay.check')}</Button>}
        {can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/bank/pay/new')}>{t('bank.pay.new')}</Button>}
      </div>
      <BankModeBanner />
      <p className="muted" style={{ marginTop: 0 }}>{t('bank.pay.intro')}</p>
      {d && (
        <div className="report-kpis">
          <div className={d.toApprove > 0 ? 'warn' : ''}><span>{t('bank.pay.toApprove')}</span><strong className="num">{d.toApprove}</strong></div>
          <div><span>{t('bank.pay.atBank')}</span><strong className="num">{d.atBank}</strong></div>
          <div className="good"><span>{t('bank.pay.paidToday')}</span><strong className="num">{d.paidToday}</strong></div>
          <div><span>{t('bank.pay.sentToday')}</span><strong className="num">{rs(d.sentToday)} <span className="muted small">/ {rs(d.dailyLimit)}</span></strong></div>
          {d.failed > 0 && <div className="warn"><span>{t('bank.pay.failedWeek')}</span><strong className="num">{d.failed}</strong></div>}
        </div>
      )}
      <div className="fd-filters">
        {phone
          ? <Select value={view} onChange={setView} style={{ minWidth: 200 }} options={VIEWS.map(v => ({ value: v, label: t(`bank.pay.view.${v}`) }))} />
          : <Segmented value={view} onChange={v => setView(v as typeof view)} options={VIEWS.map(v => ({ value: v, label: t(`bank.pay.view.${v}`) }))} />}
      </div>
      {list.isLoading ? <Skeleton active /> : !d || d.items.length === 0 ? <Empty description={t('bank.pay.none')} /> : (
        <div className="cheque-list">{d.items.map(p => <PaymentRow key={p.id} p={p} />)}</div>
      )}
    </div>
  )
}

function PaymentRow({ p }: { p: BankPayment }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const { can, auth } = useSession()
  const qc = useQueryClient()
  const [rejecting, setRejecting] = useState(false)
  const done = () => void qc.invalidateQueries({ queryKey: ['bank'] })
  const act = useMutation({
    mutationFn: (what: 'approve' | 'cancel') => api<BankPayment>(`/bank/payments/${p.id}/${what}`, { method: 'POST' }),
    onSuccess: (r, what) => {
      done()
      if (what !== 'approve') return
      if (r.status === 'FAILED') message.error(t('bank.pay.refused', { reason: r.failureReason }))
      else message.success(t('bank.pay.sentOk', { mode: r.mode }))
    },
    onError: e => message.error(errorText(e)),
  })
  const mine = auth?.user.id === p.preparedById
  const approve = () => modal.confirm({
    title: t('bank.pay.approveTitle'),
    content: <>
      <p>{t('bank.pay.approveText', { amount: rs(p.amount), name: p.toName, account: p.toAccount, ifsc: p.toIfsc, sb: p.sbAccountNo })}</p>
      <p className="muted small">{t('bank.pay.approveHint')}</p>
    </>,
    okText: t('bank.pay.approveOk', { amount: rs(p.amount) }),
    onOk: () => act.mutateAsync('approve'),
  })
  return (
    <div className={`cheque-row st-${p.status === 'PREPARED' ? 'RECEIVED' : p.status === 'SENT' ? 'DEPOSITED' : p.status === 'PAID' ? 'CLEARED' : p.status === 'FAILED' || p.status === 'RETURNED' ? 'BOUNCED' : 'RETURNED'}`}>
      <div className="cheque-main">
        <div className="cheque-amount num">{rs(p.amount)}</div>
        <div>
          <Link to={`/members/${p.memberId}`}>{name(p.memberName, p.memberNameKn)}</Link> <span className="num muted">{p.memberNo}</span>
          {' → '}<strong>{p.toName}</strong> <span className="num">xxxx{p.toAccount.slice(-4)}</span> · <span className="num">{p.toIfsc}</span>{p.toBank && <> · {p.toBank}</>}
        </div>
        <div className="muted small">
          {t(`bank.purpose.${p.purpose}`)}{p.narration && <> · {p.narration}</>} · {t('bank.pay.from', { sb: p.sbAccountNo })}
        </div>
        <div className="muted small cheque-trail">
          {t('bank.pay.preparedBy', { who: p.preparedBy, at: dayjs(p.preparedAt).format('DD-MM hh:mm A') })}
          {p.approvedBy && p.sentAt && <> · {t('bank.pay.approvedBy', { who: p.approvedBy, at: dayjs(p.sentAt).format('DD-MM hh:mm A') })}</>}
          {p.voucherNo && <> · <Link className="num" to={`/books/vouchers/${p.voucherId}`}>{p.voucherNo}</Link></>}
          {p.mode && <> · {p.mode}</>}
          {p.utr && <> · UTR <span className="num">{p.utr}</span></>}
          {p.reversalVoucherNo && <> · {t('bank.pay.putBack')} <Link className="num" to={`/books/vouchers/${p.reversalVoucherId}`}>{p.reversalVoucherNo}</Link></>}
        </div>
        {p.failureReason && <div className="small" style={{ color: 'var(--ant-color-error, #C8574B)', marginTop: 4 }}>{p.failureReason}{p.reversalPending && <> · {t('bank.pay.backWhenOpen')}</>}</div>}
        {p.rejectedReason && <div className="small muted" style={{ marginTop: 4 }}>{t('bank.pay.rejectedWhy', { reason: p.rejectedReason })}</div>}
      </div>
      <div className="cheque-side">
        <Tag color={PAY_COLOR[p.status]}>{t(`bank.pay.st.${p.status}`)}</Tag>
        {p.status === 'PREPARED' && (
          <Space wrap size={6}>
            {can('txn.approve') && !mine && <Button size="small" type="primary" icon={<CheckOutlined />} loading={act.isPending} onClick={approve}>{t('bank.pay.approve')}</Button>}
            {can('txn.approve') && mine && <span className="muted small">{t('bank.pay.needOther')}</span>}
            {can('txn.approve') && !mine && <Button size="small" danger icon={<CloseOutlined />} onClick={() => setRejecting(true)}>{t('bank.pay.reject')}</Button>}
            {(mine || can('txn.approve')) && <Button size="small" icon={<StopOutlined />} onClick={() => act.mutate('cancel')}>{t('bank.pay.cancel')}</Button>}
          </Space>
        )}
      </div>
      {rejecting && <RejectModal id={p.id} onDone={() => { setRejecting(false); done() }} />}
    </div>
  )
}

function RejectModal({ id, onDone }: { id: number; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const [reason, setReason] = useState('')
  const go = useMutation({
    mutationFn: () => api(`/bank/payments/${id}/reject`, { body: { reason } }),
    onSuccess: () => { message.success(t('bank.pay.rejectedOk')); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('bank.pay.rejectTitle')} okText={t('bank.pay.reject')} okButtonProps={{ danger: true, disabled: !reason.trim(), loading: go.isPending }} onOk={() => go.mutate()}>
      <label className="field"><span>{t('bank.pay.rejectWhy')}</span><Input value={reason} maxLength={200} onChange={e => setReason(e.target.value)} /></label>
    </Modal>
  )
}

import { ArrowLeftOutlined, CheckOutlined, DollarOutlined, StopOutlined, UnlockOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Checkbox, InputNumber, Modal, Radio, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { RdInstalmentStatus, RdPayResult, RdView } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberSideCard } from '../../components/MemberSideCard'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey, toPaise } from '../../lib/money'
import { DepositLienPanel, LienDeduction } from '../dl/DepositLienPanel'

const rs = (v: string | number | null | undefined) => `₹ ${formatMoney(String(v ?? 0))}`
const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'
const late = (due: string, on: string) => { let m = 0; while (dayjs(due).add(m, 'month').isBefore(dayjs(on), 'day')) m++; return m }
const STATUS_COLOR: Record<RdInstalmentStatus, string> = { PAID: 'green', PAID_LATE: 'gold', DUE: 'blue', OVERDUE: 'red', UPCOMING: 'default', NOT_PAID: 'default' }

/** Collect one or more instalments: overdue ones first with their fines, then ahead if the member wishes. */
function PayModal({ r, open, onClose }: { r: RdView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const { can } = useSession()
  const drawer = useDrawer()
  const [count, setCount] = useState<number | null>(null)
  const [picked, setVia] = useState<'CASH' | 'SB' | null>(null)
  const via = picked ?? (drawer.data ? 'CASH' : 'SB')
  const [waive, setWaive] = useState(false)
  const [key, setKey] = useState(() => newKey('rdpay'))
  const n = count ?? Math.max(1, r.dues.missed)
  // Fines as the server works them out: each overdue instalment, per ₹100, per month or part late
  const fine = Array.from({ length: n }, (_, i) => r.instalmentsPaid + 1 + i)
    .map(seq => late(dayjs(r.openedOn).add(seq - 1, 'month').format('YYYY-MM-DD'), r.businessDate))
    .reduce((s, m) => s + Math.round(Number(r.instalment) * Number(r.lateFeePer100) * m) / 100, 0)
  const amount = Number(r.instalment) * n
  const total = amount + (waive ? 0 : fine)
  const pay = useMutation({
    mutationFn: () => api<RdPayResult>(`/rd/${r.accountNo}/pay`, { body: { count: n, via, waiveFine: waive, idempotencyKey: key } }),
    onSuccess: p => {
      message.success(t('rd.paidOk', { count: p.instalments, no: p.voucherNo }))
      setKey(newKey('rdpay')); setCount(null); setWaive(false); onClose()
      void qc.invalidateQueries({ queryKey: ['rd'] }); void qc.invalidateQueries({ queryKey: ['member'] }); void qc.invalidateQueries({ queryKey: ['drawer'] })
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open={open} onCancel={onClose} title={t('rd.payTitle', { no: r.accountNo })} destroyOnHidden
      okText={t('rd.collect', { amount: formatMoney(String(total)) })} okButtonProps={{ loading: pay.isPending }} onOk={() => pay.mutate()}>
      <label className="field">
        <span>{t('rd.howMany')}</span>
        <InputNumber min={1} max={r.dues.remaining} precision={0} value={n} onChange={setCount} style={{ width: 120 }} />
      </label>
      <p className="muted small" style={{ marginTop: 4 }}>
        {r.dues.missed > 0 ? t('rd.missedHint', { count: r.dues.missed }) : t('rd.nextHint', { date: date(r.dues.nextDueOn) })}
      </p>
      <dl className="fd-quote">
        <div><dt>{t('rd.instalments', { count: n })}</dt><dd className="num">{rs(amount)}</dd></div>
        {fine > 0 && <div><dt>{t('rd.lateFine')}</dt><dd className={`num${waive ? ' muted strike' : ''}`}>{rs(fine)}</dd></div>}
        <div className="big"><dt>{t('rd.toCollect')}</dt><dd className="num">{rs(total)}</dd></div>
      </dl>
      <p className="muted small" style={{ fontStyle: 'italic' }}>{amountInWords(toPaise(String(total)) ?? 0)}</p>
      {fine > 0 && can('txn.approve') && <Checkbox checked={waive} onChange={e => setWaive(e.target.checked)}>{t('rd.waive')}</Checkbox>}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.takenAs')}</div>
      <Radio.Group value={via} onChange={e => setVia(e.target.value)} optionType="button"
        options={[{ value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }, { value: 'SB', label: t('gold.d.fromSavings') }]} />
    </Modal>
  )
}

function CloseModal({ r, open, onClose }: { r: RdView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const [to, setTo] = useState<'CASH' | 'SB'>('SB')
  const [key, setKey] = useState(() => newKey('rdclose'))
  const c = r.closure!
  const close = useMutation({
    mutationFn: () => api<{ voucherNo: string; payable: string }>(`/rd/${r.accountNo}/close`, { body: { to, idempotencyKey: key } }),
    onSuccess: p => {
      message.success(t('rd.closedOk', { amount: formatMoney(p.payable), no: p.voucherNo })); setKey(newKey('rdclose')); onClose()
      void qc.invalidateQueries({ queryKey: ['rd'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open={open} onCancel={onClose} title={t(c.type === 'MATURITY' ? 'rd.closeMaturedTitle' : 'rd.closeEarlyTitle', { no: r.accountNo })} destroyOnHidden
      okText={t('rd.pay', { amount: formatMoney(c.payable) })} okButtonProps={{ loading: close.isPending, disabled: !!c.blocker, danger: c.type !== 'MATURITY' }} onOk={() => close.mutate()}>
      {c.type === 'PREMATURE' && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t(c.basis === 'TOO_EARLY' ? 'rd.tooEarly' : 'rd.earlyRule', { rate: Number(c.rateApplied).toFixed(2) })} />}
      <dl className="fd-quote">
        <div><dt>{t('rd.deposited', { count: r.instalmentsPaid })}</dt><dd className="num">{rs(c.deposited)}</dd></div>
        <div><dt>{t('rd.interestAt', { rate: Number(c.rateApplied).toFixed(2) })}</dt><dd className="num credit">+ {rs(c.interest)}</dd></div>
        <div className="big"><dt>{t('rd.payable')}</dt><dd className="num">{rs(c.payable)}</dd></div>
        <LienDeduction deposit={r.accountNo} payable={Number(c.payable)} />
      </dl>
      {c.blocker && <Alert type="error" showIcon title={t('rd.managerOnly')} />}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('rd.payTo')}</div>
      <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
        options={[{ value: 'SB', label: t('fd.toSb') }, { value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }]} />
    </Modal>
  )
}

/** One recurring deposit: the member, where it stands today, every instalment month by month, and collecting or closing it. */
export default function RdPage() {
  const { accountNo = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message } = App.useApp()
  const { can } = useSession()
  const q = useQuery({ queryKey: ['rd', accountNo], queryFn: () => api<RdView>(`/rd/${accountNo}`) })
  const [paying, setPaying] = useState(false)
  const [closing, setClosing] = useState(false)
  const allow = useMutation({
    mutationFn: () => api<RdView>(`/rd/${accountNo}/allow`, { method: 'POST' }),
    onSuccess: () => { message.success(t('rd.allowedOk')); void qc.invalidateQueries({ queryKey: ['rd'] }) },
    onError: e => message.error(errorText(e)),
  })
  const r = q.data
  if (q.isLoading) return <div className="page"><Skeleton active /></div>
  if (q.isError || !r) return <div className="page"><Alert type="error" showIcon title={errorText(q.error)} /></div>

  const d = r.dues
  const active = r.status === 'ACTIVE'
  const state = !active ? <Tag>{t('rd.st.CLOSED')}</Tag> : d.matured ? <Tag color="blue">{t('rd.st.MATURED')}</Tag>
    : d.blocked ? <Tag color="red">{t('rd.st.STOPPED')}</Tag> : d.missed > 0 ? <Tag color="gold">{t('rd.st.DUE', { count: d.missed })}</Tag> : <Tag color="green">{t('rd.st.ON_TIME')}</Tag>
  const progress = Math.round((r.instalmentsPaid / r.months) * 100)

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('rd.pageTitle')}</h1>
        {active && !d.matured && can('txn.post') && (
          <Button type="primary" icon={<DollarOutlined />} disabled={d.blocked || d.remaining === 0} onClick={() => setPaying(true)}>{t('rd.collectInstalment')}</Button>
        )}
        {active && d.blocked && can('txn.approve') && <Button icon={<UnlockOutlined />} loading={allow.isPending} onClick={() => allow.mutate()}>{t('rd.allow')}</Button>}
        {active && r.closure && can('txn.post') && (d.matured || can('rd.close_early')) && (
          <Button icon={d.matured ? <CheckOutlined /> : <StopOutlined />} danger={!d.matured} type={d.matured ? 'primary' : 'default'} onClick={() => setClosing(true)}>
            {d.matured ? t('rd.closeMatured') : t('rd.closeEarly')}
          </Button>
        )}
      </div>
      {active && d.blocked && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('rd.stoppedTitle', { count: d.missed })}
        description={can('txn.approve') ? t('rd.stoppedManager') : t('rd.stoppedClerk')} />}
      {active && d.matured && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('rd.maturedTitle', { date: date(r.maturityDate) })} />}
      {!active && <Alert type="info" showIcon style={{ marginBottom: 12 }}
        title={<>{t('rd.closedOn', { date: date(r.closedOn), type: t(`rd.ct.${r.closureType}`) })} · {t('rd.interestPaid', { amount: formatMoney(r.interestPaid) })}
          {r.closeVoucherId && <> · <Link to={`/books/vouchers/${r.closeVoucherId}`}>{r.closeVoucherNo}</Link></>}</>} />}

      <DepositLienPanel deposit={r.accountNo} active={active} matured={d.matured} />
      <div className="fd-detail">
        <MemberSideCard memberId={r.memberId} memberNo={r.memberNo} nameEn={r.memberName} nameKn={r.memberNameKn} today={r.businessDate}
          otherLabel={t('rd.otherRds')} countOther={a => a.filter(x => x.productKind === 'RECURRING' && x.accountNo !== r.accountNo && x.status === 'ACTIVE').length} />
        <main className="fd-main">
          <section className="fd-summary">
            <div className="fd-summary-band">
              <div>
                <div className="fd-summary-title">{t('rd.summary', { name: name(r.memberName, r.memberNameKn) })} {state}</div>
                <div className="fd-summary-sub"><span className="num">{r.accountNo}</span> · {name(r.schemeNameEn, r.schemeNameKn)}</div>
              </div>
            </div>
            <div className="fd-tiles">
              <div className="fd-tile"><span>{t('rd.everyMonth')}</span><strong className="num">{rs(r.instalment)}</strong>
                <small>{Number(r.rate).toFixed(2)}% · {t('fd.months', { count: r.months })}</small></div>
              <div className="fd-tile"><span>{t('rd.paidSoFar')}</span><strong className="num">{r.instalmentsPaid} / {r.months}</strong>
                <small><span className="rd-bar"><span style={{ width: `${progress}%` }} /></span></small></div>
              <div className="fd-tile"><span>{t('rd.balance')}</span><strong className="num">{rs(r.balance)}</strong>
                <small>{Number(r.finesPaid) > 0 ? t('rd.finesPaid', { amount: formatMoney(r.finesPaid) }) : t('rd.noFines')}</small></div>
              <div className={`fd-tile${d.missed > 0 && active && !d.matured ? ' is-warn' : ''}`}>
                <span>{active && !d.matured ? (d.missed > 0 ? t('rd.dueNow') : t('rd.nextDue')) : t('rd.openedOn')}</span>
                <strong className="num">{active && !d.matured ? (d.missed > 0 ? rs(d.amountToClearDues) : date(d.nextDueOn)) : date(r.openedOn)}</strong>
                <small>{active && !d.matured && d.missed > 0 ? t('rd.dueBreak', { count: d.missed, fine: formatMoney(d.fineNow) }) : active ? t('rd.byOn', { name: r.openedBy, date: date(r.openedOn) }) : ''}</small>
              </div>
              <div className="fd-tile"><span>{t('rd.maturityDate')}</span><strong className="num">{date(r.maturityDate)}</strong>
                <small>{active && !d.matured ? t('fd.d.daysLeft', { count: dayjs(r.maturityDate).diff(dayjs(r.businessDate), 'day') }) : ''}</small></div>
              <div className="fd-tile"><span>{t('rd.maturityAmount')}</span><strong className="num">{rs(r.maturityAmount)}</strong>
                <small>{t('rd.ifOnTime')}</small></div>
            </div>
          </section>

          <Card size="small" title={t('rd.schedule')} styles={{ body: { padding: 0 } }}>
            <Table rowKey="seq" size="small" dataSource={r.schedule} pagination={r.months > 24 ? { pageSize: 24 } : false} scroll={{ x: 560 }}
              rowClassName={x => x.status === 'OVERDUE' ? 'rd-row-overdue' : x.status === 'DUE' ? 'rd-row-due' : ''}
              columns={[
                { title: '#', dataIndex: 'seq', width: 50, render: v => <span className="num">{v}</span> },
                { title: t('rd.dueOn'), dataIndex: 'dueOn', render: v => <span className="num">{date(v)}</span> },
                { title: t('rd.paidOn'), dataIndex: 'paidOn', render: v => <span className="num">{date(v)}</span> },
                { title: t('rd.amount'), align: 'right', render: (_, x) => x.paidOn ? <span className="num">{rs(r.instalment)}</span> : <span className="muted num">{rs(r.instalment)}</span> },
                {
                  title: t('rd.lateFine'), align: 'right', render: (_, x) => Number(x.fine ?? 0) > 0 ? <span className="num">{rs(x.fine)}</span>
                    : Number(x.fineWaived ?? 0) > 0 ? <span className="muted small">{t('rd.waived', { amount: formatMoney(x.fineWaived) })}</span> : '—',
                },
                { title: t('rd.status'), dataIndex: 'status', render: (s: RdInstalmentStatus) => <Tag color={STATUS_COLOR[s]}>{t(`rd.is.${s}`)}</Tag> },
                { title: t('rd.voucher'), render: (_, x) => x.voucherId ? <Link to={`/books/vouchers/${x.voucherId}`} className="num small">{x.voucherNo}</Link> : '' },
              ]} />
          </Card>
        </main>
      </div>
      {active && <PayModal r={r} open={paying} onClose={() => setPaying(false)} />}
      {active && r.closure && <CloseModal r={r} open={closing} onClose={() => setClosing(false)} />}
    </div>
  )
}

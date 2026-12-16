import { ArrowLeftOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Descriptions, InputNumber, Modal, Radio, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { DepositLienPanel, LienDeduction } from '../dl/DepositLienPanel'
import type { PgView } from './types'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`
const d = (v: string | null) => v ? dayjs(v).format('DD-MM-YYYY') : '—'

/** One pigmy account: balance, terms, every collection, and closing it. */
export default function PigmyPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { accountNo = '' } = useParams()
  const { can } = useSession()
  const view = useQuery({ queryKey: ['pigmy', accountNo], queryFn: () => api<PgView>(`/pigmy/${accountNo}`) })
  const [closing, setClosing] = useState(false)
  const [collecting, setCollecting] = useState(false)
  const v = view.data
  if (view.isLoading) return <div className="page"><Skeleton active /></div>
  if (view.isError || !v) return <div className="page"><Alert type="error" showIcon title={errorText(view.error)} /></div>
  const matured = !dayjs(v.maturityDate).isAfter(dayjs(v.businessDate))
  const c = v.closure

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav('/pigmy')}>{t('pg.title')}</Button>
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('pg.account')} <span className="num">{v.accountNo}</span></h1>
        {v.status === 'ACTIVE' && !matured && can('txn.post') && <Button icon={<PlusOutlined />} onClick={() => setCollecting(true)}>{t('pg.collectHere')}</Button>}
        {v.status === 'ACTIVE' && can('txn.post') && <Button type={matured ? 'primary' : 'default'} danger={!matured} onClick={() => setClosing(true)}>{matured ? t('pg.closeMatured') : t('pg.closeEarly')}</Button>}
      </div>
      <p className="muted" style={{ marginTop: 0 }}>
        <Link to={`/members/${v.memberId}`}>{name(v.memberName, v.memberNameKn)}</Link> · <span className="num">{v.memberNo}</span>{v.phone ? ` · ${v.phone}` : ''}
        {' · '}{v.status === 'CLOSED' ? <Tag>{t('pg.st.CLOSED')}</Tag> : matured ? <Tag color="blue">{t('pg.st.MATURED')}</Tag> : <Tag color="green">{t('pg.st.ACTIVE')}</Tag>}
      </p>
      <div className="report-kpis">
        <div><span>{t('pg.balance')}</span><strong className="num">{rs(v.balance)}</strong></div>
        <div><span>{t('pg.daysCollected')}</span><strong className="num">{v.daysCollected}</strong></div>
        <div><span>{t('pg.lastCollected')}</span><strong className="num">{v.lastCollectedOn ? d(v.lastCollectedOn) : t('pg.never')}</strong></div>
        {v.status === 'ACTIVE' && <div className="good"><span>{t('pg.interestSoFar')}</span><strong className="num">{rs(v.interestSoFar)}</strong></div>}
      </div>
      <DepositLienPanel deposit={v.accountNo} active={v.status === 'ACTIVE'} matured={matured} />
      <Card size="small" style={{ marginBottom: 12 }}>
        <Descriptions size="small" column={{ xs: 1, sm: 2, lg: 3 }} items={[
          { key: 's', label: t('pg.scheme'), children: `${name(v.schemeNameEn, v.schemeNameKn)} · ${Number(v.rate).toFixed(2)}%` },
          { key: 'd', label: t('pg.daily'), children: rs(v.dailyAmount) },
          { key: 'a', label: t('pg.agent'), children: v.agentName },
          { key: 'o', label: t('pg.openedOn'), children: d(v.openedOn) },
          { key: 'm', label: t('rd.maturityDate'), children: d(v.maturityDate) },
          ...(v.status === 'CLOSED' ? [
            { key: 'c', label: t('pg.closedOn'), children: <>{d(v.closedOn)} · {t(`pg.closure.${v.closureType}`)}{v.closeVoucherId && <> · <Link className="num" to={`/books/vouchers/${v.closeVoucherId}`}>{v.closeVoucherNo}</Link></>}</> },
            { key: 'i', label: t('rd.interest'), children: <>{rs(v.interestPaid)}{Number(v.deduction) > 0 && <span className="debit"> · {t('pg.deducted', { amount: formatMoney(v.deduction) })}</span>}</> },
          ] : []),
        ]} />
      </Card>
      <Card size="small" title={t('pg.passbook')}>
        <Table rowKey="id" size="small" dataSource={v.collections} pagination={{ pageSize: 31, hideOnSinglePage: true }} scroll={{ x: 'max-content' }}
          locale={{ emptyText: t('pg.noCollections') }}
          columns={[
            { title: t('rep.date'), render: (_, r) => <span className="num">{d(r.collectedOn)}</span> },
            { title: t('rd.amount'), align: 'right', render: (_, r) => <span className={`num${r.reversed ? ' muted' : ''}`} style={r.reversed ? { textDecoration: 'line-through' } : undefined}>{rs(r.amount)}</span> },
            { title: t('pg.how'), responsive: ['sm'], render: (_, r) => <>{t(`pg.mode.${r.mode}`)}<div className="muted small">{r.mode === 'SHEET' ? r.enteredBy : r.agentName}</div></> },
            { title: t('reports.voucher'), responsive: ['md'], render: (_, r) => <Link className="num" to={`/books/vouchers/${r.voucherId}`}>{r.voucherNo}</Link> },
          ]} />
      </Card>
      {closing && c && <CloseModal v={v} onDone={() => setClosing(false)} />}
      {collecting && <CounterCollect v={v} onDone={() => setCollecting(false)} />}
    </div>
  )
}

function CloseModal({ v, onDone }: { v: PgView; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [to, setTo] = useState<'CASH' | 'SB'>('SB')
  const [key] = useState(() => newKey('pgclose'))
  const c = v.closure!
  const close = useMutation({
    mutationFn: () => api<{ payable: string }>(`/pigmy/${v.accountNo}/close`, { body: { to, idempotencyKey: key } }),
    onSuccess: r => { message.success(t('pg.closedOk', { amount: formatMoney(r.payable) })); void qc.invalidateQueries({ queryKey: ['pigmy'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={c.type === 'MATURITY' ? t('pg.closeMatured') : t('pg.closeEarly')}
      okText={t('pg.closeAndPay', { amount: formatMoney(c.payable) })} okButtonProps={{ loading: close.isPending, disabled: !!c.blocker, danger: c.type !== 'MATURITY' }}
      onOk={() => close.mutate()}>
      <dl className="fd-quote">
        <div><dt>{t('pg.deposited')}</dt><dd className="num">{rs(c.deposited)}</dd></div>
        <div><dt>{t('pg.held')}</dt><dd className="num">{t('fd.months', { count: c.monthsHeld })}</dd></div>
        <div><dt>{t('rd.interest')}</dt><dd className="num credit">+ {rs(c.interest)}{Number(c.rateApplied) > 0 && <span className="muted small"> ({Number(c.rateApplied).toFixed(2)}%)</span>}</dd></div>
        {Number(c.deduction) > 0 && <div><dt>{t('pg.deduction')}</dt><dd className="num debit">− {rs(c.deduction)}</dd></div>}
        <div className="big"><dt>{t('pg.payable')}</dt><dd className="num">{rs(c.payable)}</dd></div>
        <LienDeduction deposit={v.accountNo} payable={Number(c.payable)} />
      </dl>
      <p className="muted small">{t(`pg.basis.${c.basis}`)}</p>
      {c.blocker && <Alert type="warning" showIcon title={t('pg.needsManager')} style={{ marginBottom: 12 }} />}
      <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
        options={[{ value: 'SB', label: t('pg.toSb') }, { value: 'CASH', label: t('pg.toCash') }]} />
    </Modal>
  )
}

/** Staff take an amount at the counter for the agent's member (credited to the agent's list like a field collection). */
function CounterCollect({ v, onDone }: { v: PgView; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [amount, setAmount] = useState<number | null>(Number(v.dailyAmount))
  const [key] = useState(() => newKey('pgcol'))
  const go = useMutation({
    mutationFn: () => api<{ balance: string }>('/pigmy/collect', { body: { accountNo: v.accountNo, amount: String(amount), idempotencyKey: key } }),
    onSuccess: r => { message.success(t('pg.collectedOk', { balance: formatMoney(r.balance) })); void qc.invalidateQueries({ queryKey: ['pigmy'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('pg.collectHere')} okText={t('pg.collect')} okButtonProps={{ loading: go.isPending, disabled: !amount }} onOk={() => go.mutate()}>
      <p className="muted">{t('pg.collectHereHint', { agent: v.agentName })}</p>
      <InputNumber size="large" min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: 220 }} autoFocus />
    </Modal>
  )
}

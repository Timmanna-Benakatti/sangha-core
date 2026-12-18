import { ArrowLeftOutlined, CheckOutlined, DollarOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Modal, Radio, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { LnRowStatus, LnView } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberSideCard } from '../../components/MemberSideCard'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { ChequeHint } from '../../components/ChequeHint'

const rs = (v: string | number | null | undefined) => `₹ ${formatMoney(String(v ?? 0))}`
const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'
const ROW_COLOR: Record<LnRowStatus, string> = { PLANNED: 'default', PAID: 'green', PART_PAID: 'cyan', DUE: 'blue', OVERDUE: 'red', PART_OVERDUE: 'volcano', UPCOMING: 'default' }

function CollectModal({ l, closing, open, onClose }: { l: LnView; closing: boolean; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const d = l.dues!
  const suggested = Number(d.dueNow) > 0 ? Number(d.dueNow) : Number(d.nextEmi)
  const [amount, setAmount] = useState<number | null>(null)
  const amt = amount ?? suggested
  const [picked, setVia] = useState<'CASH' | 'SB' | null>(null)
  const via = picked ?? (drawer.data ? 'CASH' : 'SB')
  const [key, setKey] = useState(() => newKey(closing ? 'lnclose' : 'lnpay'))
  const pay = useMutation({
    mutationFn: () => api<{ voucherNo: string }>(`/loans/${l.id}/${closing ? 'close' : 'pay'}`, { body: closing ? { via, idempotencyKey: key } : { amount: amt, via, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t(closing ? 'ln.closedOk' : 'ln.paidOk', { no: r.voucherNo })); setKey(newKey('ln')); setAmount(null); onClose()
      void qc.invalidateQueries({ queryKey: ['loans'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  const toInterest = Math.min(amt, Number(d.penal) + Number(d.interest))
  return (
    <Modal open={open} onCancel={onClose} destroyOnHidden title={t(closing ? 'ln.closeTitle' : 'ln.payTitle', { no: l.accountNo })}
      okText={t('ln.collect', { amount: formatMoney(String(closing ? d.toClose : amt)) })}
      okButtonProps={{ loading: pay.isPending, disabled: !closing && (!amt || amt >= Number(d.toClose)) }} onOk={() => pay.mutate()}>
      <dl className="fd-quote">
        {Number(d.overduePrincipal) > 0 && <div><dt>{t('ln.overdueEmis', { count: d.emisOverdue })}</dt><dd className="num debit">{rs(d.overduePrincipal)}</dd></div>}
        <div><dt>{t('ln.interestToDate')}</dt><dd className="num">{rs(d.interest)}</dd></div>
        {Number(d.penal) > 0 && <div><dt>{t('ln.penal')}</dt><dd className="num debit">{rs(d.penal)}</dd></div>}
        {!closing && <div className="big"><dt>{t('ln.dueNow')}</dt><dd className="num">{rs(d.dueNow)}</dd></div>}
        {closing && <><div><dt>{t('ln.outstanding')}</dt><dd className="num">{rs(d.outstanding)}</dd></div><div className="big"><dt>{t('ln.toClose')}</dt><dd className="num">{rs(d.toClose)}</dd></div></>}
      </dl>
      {!closing && (
        <>
          <label className="field" style={{ marginTop: 12 }}><span>{t('ln.amountPaid')}</span>
            <InputNumber size="large" min={1} precision={2} prefix="₹" value={amt} onChange={setAmount} style={{ width: 220 }} /></label>
          <p className="muted small">{Number(d.dueNow) > 0 ? t('ln.suggestDue') : t('ln.suggestEmi', { date: date(d.nextDueOn) })}
            {' '}{t('ln.split', { interest: formatMoney(String(toInterest)), loan: formatMoney(String(Math.max(0, amt - toInterest))) })}</p>
          {amt >= Number(d.toClose) && <Alert type="info" showIcon title={t('ln.useClose')} />}
        </>
      )}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.takenAs')}</div>
      <Radio.Group value={via} onChange={e => setVia(e.target.value)} optionType="button"
        options={[{ value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }, { value: 'SB', label: t('gold.d.fromSavings') }]} />
      <ChequeHint memberId={l.memberId} accountNo={l.accountNo} closing={closing} amount={closing ? d.toClose : amt} />
    </Modal>
  )
}

/** One member loan: where it stands, the sureties, every instalment, the vouchers, and collecting or closing it. */
export default function LoanPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const q = useQuery({ queryKey: ['loans', id], queryFn: () => api<LnView>(`/loans/${id}`) })
  const [collect, setCollect] = useState<'pay' | 'close' | null>(null)
  const l = q.data
  if (q.isLoading) return <div className="page"><Skeleton active /></div>
  if (q.isError || !l) return <div className="page"><Alert type="error" showIcon title={errorText(q.error)} /></div>
  const d = l.dues
  const active = l.status === 'ACTIVE'
  const paidEmis = l.schedule.filter(r => r.status === 'PAID').length
  const state = l.status === 'PENDING' ? <Tag color="gold">{t('ln.st.PENDING')}</Tag> : l.status === 'REJECTED' ? <Tag>{t('ln.st.REJECTED')}</Tag>
    : l.status === 'CLOSED' ? <Tag>{t('ln.st.CLOSED')}</Tag> : d && d.daysOverdue > 90 ? <Tag color="red">{t('ln.st.NPA')}</Tag>
      : d && d.emisOverdue > 0 ? <Tag color="volcano">{t('ln.st.OVERDUE', { count: d.emisOverdue })}</Tag> : <Tag color="green">{t('ln.st.REGULAR')}</Tag>

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('ln.pageTitle')}</h1>
        {active && can('txn.post') && <Button type="primary" icon={<DollarOutlined />} onClick={() => setCollect('pay')}>{t('ln.collectEmi')}</Button>}
        {active && can('txn.post') && <Button icon={<CheckOutlined />} onClick={() => setCollect('close')}>{t('ln.closeLoan')}</Button>}
      </div>
      {l.status === 'PENDING' && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('ln.pendingTitle')} description={t('ln.pendingText')}
        action={can('loan.sanction') ? <Link to="/approvals"><Button size="small" type="primary">{t('gold.d.goApprove')}</Button></Link> : undefined} />}
      {l.status === 'REJECTED' && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('ln.rejected')} />}
      {active && d && d.emisOverdue > 0 && <Alert type="error" showIcon style={{ marginBottom: 12 }}
        title={t('ln.overdueTitle', { count: d.emisOverdue, days: d.daysOverdue })} description={t('ln.overdueText', { amount: formatMoney(d.dueNow) })} />}
      {l.status === 'CLOSED' && <Alert type="info" showIcon style={{ marginBottom: 12 }}
        title={<>{t('ln.closedOn', { date: date(l.closedOn) })}{l.closeVoucherId && <> · <Link to={`/books/vouchers/${l.closeVoucherId}`}>{l.closeVoucherNo}</Link></>}</>} />}

      <div className="fd-detail">
        <MemberSideCard memberId={l.memberId} memberNo={l.memberNo} nameEn={l.memberName} nameKn={l.memberNameKn} today={l.businessDate}
          otherLabel={t('gold.d.otherLoans')} countOther={a => a.filter(x => x.productKind === 'LOAN' && x.accountNo !== l.accountNo && x.status === 'ACTIVE').length} />
        <main className="fd-main">
          <section className="fd-summary">
            <div className="fd-summary-band">
              <div>
                <div className="fd-summary-title">{t('ln.summary', { name: name(l.memberName, l.memberNameKn) })} {state}</div>
                <div className="fd-summary-sub"><span className="num">{l.accountNo ?? t('gold.d.application', { id: l.id })}</span> · {name(l.schemeNameEn, l.schemeNameKn)} · {l.purpose}</div>
              </div>
            </div>
            <div className="fd-tiles">
              <div className="fd-tile"><span>{t('ln.amount')}</span><strong className="num">{rs(l.amount)}</strong><small>{Number(l.rate).toFixed(2)}% · {t('fd.months', { count: l.months })}</small></div>
              <div className="fd-tile"><span>{t('ln.emi')}</span><strong className="num">{rs(l.emi)}</strong><small>{active ? t('ln.emisPaid', { paid: paidEmis, total: l.months }) : ''}</small></div>
              <div className="fd-tile"><span>{t('ln.outstanding')}</span><strong className="num">{rs(l.outstanding)}</strong><small>{t('ln.interestPaidSoFar', { amount: formatMoney(l.interestPaid) })}</small></div>
              {active && d && <div className={`fd-tile${d.emisOverdue > 0 ? ' is-warn' : ''}`}><span>{d.emisOverdue > 0 ? t('ln.dueNow') : t('ln.nextEmi')}</span>
                <strong className="num">{d.emisOverdue > 0 ? rs(d.dueNow) : date(d.nextDueOn)}</strong>
                <small>{d.emisOverdue > 0 ? t('ln.overdueEmis', { count: d.emisOverdue }) : rs(d.nextEmi)}</small></div>}
              {active && d && <div className="fd-tile"><span>{t('ln.toCloseToday')}</span><strong className="num">{rs(d.toClose)}</strong><small>{t('ln.lastEmi', { date: date(l.lastDue) })}</small></div>}
              <div className="fd-tile"><span>{l.sanctionedOn ? t('ln.sanctioned') : t('ln.applied')}</span><strong className="num">{date(l.sanctionedOn ?? l.appliedOn)}</strong>
                <small>{l.sanctionedBy ? t('fd.d.by', { name: l.sanctionedBy }) : t('fd.d.by', { name: l.createdBy })}</small></div>
            </div>
          </section>

          <Card size="small" title={t('ln.sureties')} style={{ marginBottom: 12 }}>
            <div className="ln-sureties">
              {l.sureties.map(s => (
                <div key={s.memberId} className="ln-surety">
                  <div><Link to={`/members/${s.memberId}`}><strong>{name(s.name, s.nameKn)}</strong></Link> <span className="muted small num">{s.memberNo}</span>
                    <div className="small">{s.phone ? <a href={`tel:${s.phone}`} className="num">{s.phone}</a> : '—'} · <span className="muted">{t('ln.guarantees', { count: s.guarantees })}</span></div></div>
                </div>
              ))}
              {l.sureties.length === 0 && <p className="muted">{t('ln.noSuretiesOnLoan')}</p>}
            </div>
          </Card>

          <Card size="small" title={t('ln.schedule')} styles={{ body: { padding: 0 } }} style={{ marginBottom: 12 }}>
            <Table rowKey="seq" size="small" dataSource={l.schedule} pagination={l.months > 24 ? { pageSize: 24 } : false} scroll={{ x: 640 }}
              rowClassName={r => r.status === 'OVERDUE' || r.status === 'PART_OVERDUE' ? 'rd-row-overdue' : r.status === 'DUE' ? 'rd-row-due' : ''}
              columns={[
                { title: '#', dataIndex: 'seq', width: 46 },
                { title: t('ln.dueOn'), dataIndex: 'dueOn', render: v => <span className="num">{date(v)}</span> },
                { title: t('ln.emi'), dataIndex: 'emi', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                { title: t('ln.principal'), dataIndex: 'principal', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                { title: t('ln.interest'), dataIndex: 'interest', align: 'right', render: v => <span className="num muted">{formatMoney(v)}</span> },
                { title: t('ln.balance'), dataIndex: 'balance', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                { title: t('ln.status'), dataIndex: 'status', render: (s: LnRowStatus) => <Tag color={ROW_COLOR[s]}>{t(`ln.rs.${s}`)}</Tag> },
              ]} />
            <p className="muted small" style={{ margin: 8 }}>{t('ln.scheduleNote')}</p>
          </Card>

          {l.transactions.length > 0 && (
            <Card size="small" title={t('dl.history')} styles={{ body: { padding: 0 } }}>
              <Table rowKey="voucherId" size="small" pagination={false} dataSource={l.transactions} scroll={{ x: 640 }}
                columns={[
                  { title: t('dl.date'), render: (_, x) => <span className="num">{date(x.businessDate)}</span> },
                  { title: t('dl.voucher'), render: (_, x) => <Link to={`/books/vouchers/${x.voucherId}`} className="num">{x.voucherNo}</Link> },
                  { title: t('dl.kind'), render: (_, x) => <Tag>{t(`ln.k.${x.kind}`, { defaultValue: x.kind })}</Tag> },
                  { title: t('ln.principal'), align: 'right', render: (_, x) => <span className={`num ${Number(x.principal) > 0 ? 'debit' : 'credit'}`}>{rs(Math.abs(Number(x.principal)))}</span> },
                  { title: t('ln.interest'), align: 'right', render: (_, x) => Number(x.interest) + Number(x.penal) ? <span className="num">{rs(Number(x.interest) + Number(x.penal))}</span> : '—' },
                  { title: t('dl.by'), dataIndex: 'by' },
                ]} />
            </Card>
          )}
        </main>
      </div>
      {active && d && <CollectModal l={l} closing={false} open={collect === 'pay'} onClose={() => setCollect(null)} />}
      {active && d && <CollectModal l={l} closing open={collect === 'close'} onClose={() => setCollect(null)} />}
    </div>
  )
}

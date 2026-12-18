import { ArrowLeftOutlined, CheckOutlined, DollarOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Modal, Radio, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { DlView } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberSideCard } from '../../components/MemberSideCard'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { ChequeHint } from '../../components/ChequeHint'

const rs = (v: string | number | null | undefined) => `₹ ${formatMoney(String(v ?? 0))}`
const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'

/** Collect a part payment, or close the loan with everything due. */
function CollectModal({ l, closing, open, onClose }: { l: DlView; closing: boolean; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const [amount, setAmount] = useState<number | null>(null)
  const [picked, setVia] = useState<'CASH' | 'SB' | null>(null)
  const via = picked ?? (drawer.data ? 'CASH' : 'SB')
  const [key, setKey] = useState(() => newKey(closing ? 'dlclose' : 'dlpay'))
  const d = closing ? l.closingDues! : l.dues!
  const pay = useMutation({
    mutationFn: () => api<{ voucherNo: string }>(`/dl/${l.id}/${closing ? 'close' : 'pay'}`, { body: closing ? { via, idempotencyKey: key } : { amount, via, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t(closing ? 'dl.closedOk' : 'dl.paidOk', { no: r.voucherNo })); setKey(newKey('dl')); setAmount(null); onClose()
      void qc.invalidateQueries({ queryKey: ['dl'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  const interestDue = Number(d.interest) + Number(d.penal)
  const toLoan = amount ? Math.max(0, amount - interestDue) : 0
  return (
    <Modal open={open} onCancel={onClose} destroyOnHidden title={t(closing ? 'dl.closeTitle' : 'dl.payTitle', { no: l.accountNo })}
      okText={closing ? t('dl.collectClose', { amount: formatMoney(d.total) }) : t('dl.collect', { amount: formatMoney(String(amount ?? 0)) })}
      okButtonProps={{ loading: pay.isPending, disabled: !closing && (!amount || amount >= Number(d.total)) }} onOk={() => pay.mutate()}>
      <dl className="fd-quote">
        <div><dt>{t('dl.outstanding')}</dt><dd className="num">{rs(d.principal)}</dd></div>
        <div><dt>{t('dl.interestDays', { count: d.days })}</dt><dd className="num">{rs(d.interest)}</dd></div>
        {Number(d.penal) > 0 && <div><dt>{t('dl.penalDays', { count: d.overdueDays })}</dt><dd className="num">{rs(d.penal)}</dd></div>}
        {closing && <div className="big"><dt>{t('dl.toClose')}</dt><dd className="num">{rs(d.total)}</dd></div>}
      </dl>
      {!closing && (
        <>
          <label className="field" style={{ marginTop: 12 }}><span>{t('dl.amountPaid')}</span>
            <InputNumber size="large" min={1} max={Number(d.total) - 0.01} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: 220 }} /></label>
          {amount !== null && amount >= Number(d.total) && <Alert type="info" showIcon title={t('dl.useClose')} />}
          {amount !== null && amount > 0 && <p className="muted small">{t('dl.split', { interest: formatMoney(String(Math.min(amount, interestDue))), loan: formatMoney(String(toLoan)) })}</p>}
        </>
      )}
      {closing && <Alert type="success" showIcon style={{ marginTop: 8 }} title={t('dl.releases', { no: l.depositAccountNo })} />}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.takenAs')}</div>
      <Radio.Group value={via} onChange={e => setVia(e.target.value)} optionType="button"
        options={[{ value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }, { value: 'SB', label: t('gold.d.fromSavings') }]} />
      <ChequeHint memberId={l.memberId} accountNo={l.accountNo} closing={closing} amount={closing ? d.total : amount ?? 0} />
    </Modal>
  )
}

/** One loan against a deposit: the security, what is owed today, every voucher, and collecting or closing it. */
export default function DlPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const q = useQuery({ queryKey: ['dl', id], queryFn: () => api<DlView>(`/dl/${id}`) })
  const [collect, setCollect] = useState<'pay' | 'close' | null>(null)
  const l = q.data
  if (q.isLoading) return <div className="page"><Skeleton active /></div>
  if (q.isError || !l) return <div className="page"><Alert type="error" showIcon title={errorText(q.error)} /></div>
  const active = l.status === 'ACTIVE'
  const daysLeft = dayjs(l.dueDate).diff(dayjs(l.businessDate), 'day')
  const depositLink = `/${l.depositKind === 'FIXED' ? 'fd' : l.depositKind === 'PIGMY' ? 'pigmy' : 'rd'}/${l.depositAccountNo}`
  const state = !active ? <Tag>{t('dl.st.CLOSED')}</Tag> : daysLeft < 0 ? <Tag color="red">{t('dl.st.OVERDUE')}</Tag> : <Tag color="green">{t('dl.st.ACTIVE')}</Tag>

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('dl.pageTitle')}</h1>
        {active && can('txn.post') && <Button icon={<DollarOutlined />} onClick={() => setCollect('pay')}>{t('dl.collectPayment')}</Button>}
        {active && can('txn.post') && <Button type="primary" icon={<CheckOutlined />} onClick={() => setCollect('close')}>{t('dl.closeLoan')}</Button>}
      </div>
      {active && daysLeft < 0 && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('dl.overdueTitle', { date: date(l.dueDate) })} description={t('dl.overdueText')} />}
      {!active && <Alert type="info" showIcon style={{ marginBottom: 12 }}
        title={<>{t(l.closedBy === 'DEPOSIT' ? 'dl.closedFromDeposit' : 'dl.closedRepaid', { date: date(l.closedOn), no: l.depositAccountNo })}
          {l.closeVoucherId && <> · <Link to={`/books/vouchers/${l.closeVoucherId}`}>{l.closeVoucherNo}</Link></>}</>} />}
      <div className="fd-detail">
        <MemberSideCard memberId={l.memberId} memberNo={l.memberNo} nameEn={l.memberName} nameKn={l.memberNameKn} today={l.businessDate}
          otherLabel={t('gold.d.otherLoans')} countOther={a => a.filter(x => x.productKind === 'LOAN' && x.accountNo !== l.accountNo && x.status === 'ACTIVE').length} />
        <main className="fd-main">
          <section className="fd-summary">
            <div className="fd-summary-band">
              <div>
                <div className="fd-summary-title">{t('dl.summary', { name: name(l.memberName, l.memberNameKn) })} {state}</div>
                <div className="fd-summary-sub"><span className="num">{l.accountNo}</span> · {t('dl.against')} <Link to={depositLink} className="num dl-deposit-link">{l.depositAccountNo}</Link></div>
              </div>
            </div>
            <div className="fd-tiles">
              <div className="fd-tile"><span>{t('dl.loanAmount')}</span><strong className="num">{rs(l.principal)}</strong><small>{Number(l.rate).toFixed(2)}% · {t('dl.sanctioned', { date: date(l.sanctionedOn), name: l.createdBy })}</small></div>
              <div className="fd-tile"><span>{t('dl.outstanding')}</span><strong className="num">{rs(l.outstanding)}</strong><small>{t('dl.interestSoFar', { amount: formatMoney(l.interestPaid) })}</small></div>
              <div className={`fd-tile${active && daysLeft < 0 ? ' is-warn' : ''}`}><span>{t('dl.dueOn')}</span><strong className="num">{date(l.dueDate)}</strong>
                <small>{active ? daysLeft >= 0 ? t('fd.d.daysLeft', { count: daysLeft }) : t('gold.overdueBy', { count: -daysLeft }) : ''}</small></div>
              {active && l.closingDues && <div className="fd-tile"><span>{t('dl.toCloseToday')}</span><strong className="num">{rs(l.closingDues.total)}</strong>
                <small>{t('dl.interestDue', { amount: formatMoney(String(Number(l.closingDues.interest) + Number(l.closingDues.penal))) })}</small></div>}
              <div className="fd-tile"><span>{t('dl.security')}</span><strong className="num">{rs(l.depositBalance)}</strong>
                <small>{t(l.depositKind === 'FIXED' ? 'dl.fd' : l.depositKind === 'PIGMY' ? 'dl.pg' : 'dl.rd')} · {Number(l.depositRate).toFixed(2)}% · {t('dl.ltvOf', { ltv: Number(l.ltv).toFixed(0) })}</small></div>
            </div>
          </section>
          <Card size="small" title={t('dl.history')} styles={{ body: { padding: 0 } }}>
            <Table rowKey="voucherId" size="small" pagination={false} dataSource={l.transactions} scroll={{ x: 640 }}
              columns={[
                { title: t('dl.date'), render: (_, x) => <span className="num">{date(x.businessDate)}<div className="muted small">{dayjs(x.postedAt).format('h:mm a')}</div></span> },
                { title: t('dl.voucher'), render: (_, x) => <Link to={`/books/vouchers/${x.voucherId}`} className="num">{x.voucherNo}</Link> },
                { title: t('dl.kind'), render: (_, x) => <Tag>{t(`dl.k.${x.kind}`, { defaultValue: x.kind })}</Tag> },
                { title: t('dl.loanCol'), align: 'right', render: (_, x) => <span className={`num ${Number(x.principal) > 0 ? 'debit' : 'credit'}`}>{rs(Math.abs(Number(x.principal)))}</span> },
                { title: t('dl.interestCol'), align: 'right', render: (_, x) => Number(x.interest) + Number(x.penal) ? <span className="num">{rs(Number(x.interest) + Number(x.penal))}</span> : '—' },
                { title: t('dl.by'), dataIndex: 'by' },
              ]} />
          </Card>
        </main>
      </div>
      {active && l.dues && <CollectModal l={l} closing={false} open={collect === 'pay'} onClose={() => setCollect(null)} />}
      {active && l.closingDues && <CollectModal l={l} closing open={collect === 'close'} onClose={() => setCollect(null)} />}
    </div>
  )
}

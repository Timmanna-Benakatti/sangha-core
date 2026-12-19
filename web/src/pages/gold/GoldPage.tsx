import { ArrowLeftOutlined, DollarOutlined, EyeOutlined, FileProtectOutlined, GiftOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Modal, Radio, Skeleton, Space, Table, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { GoldDues, GoldLoanView, GoldPayResult, GoldTxn } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberSideCard } from '../../components/MemberSideCard'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey, toPaise } from '../../lib/money'
import { GoldPhotoGallery, GoldPhotoPicker } from './GoldPhotos'
import type { PreparedImage } from '../../lib/image'
import { ChequeHint } from '../../components/ChequeHint'

const KIND_COLOR: Record<string, string> = { DISBURSE: 'blue', PAYMENT: 'green', CLOSURE: 'orange', REVERSAL: 'red' }

/** One gold loan: the borrower, what is owed today, the ornaments held, every voucher, and collecting or closing it. */
export default function GoldPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const loan = useQuery({ queryKey: ['gold', id], queryFn: () => api<GoldLoanView>(`/gold/${id}`) })
  const [paying, setPaying] = useState(false)
  const [closing, setClosing] = useState(false)

  if (loan.isLoading) return <div className="page"><Skeleton active /></div>
  const l = loan.data
  if (!l) return <div className="page"><Alert type="error" showIcon title={errorText(loan.error)} /></div>

  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'
  const money = (v: string | number | null | undefined) => v === null || v === undefined ? '—' : `₹ ${formatMoney(typeof v === 'number' ? v.toFixed(2) : v)}`
  const daysTo = l.dueDate ? dayjs(l.dueDate).diff(dayjs(l.businessDate), 'day') : null
  const stateTag = l.status === 'ACTIVE'
    ? daysTo !== null && daysTo < 0 ? <Tag color="red">{t('gold.overdueBy', { count: -daysTo })}</Tag> : <Tag color="green">{t('gold.st.ACTIVE')}</Tag>
    : <Tag color={l.status === 'PENDING' ? 'gold' : l.status === 'REJECTED' ? 'red' : 'default'}>{t(`gold.st.${l.status}`)}</Tag>
  const d = l.dues
  const ltvColor = l.ltvNow === null ? undefined : Number(l.ltvNow) >= 90 ? '#B3261E' : Number(l.ltvNow) >= 80 ? '#B26A00' : undefined
  const net = Number(l.principal) - Number(l.processingFee) - Number(l.appraisalFee)

  return (
    <div className="page page-wide fd-detail-page">
      <div className="voucher-actions no-print">
        <Space wrap>
          <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
          <h1 className="page-title" style={{ margin: 0 }}>{t('gold.d.title')}</h1>
        </Space>
        <Space wrap>
          {l.status !== 'REJECTED' && <Button icon={<FileProtectOutlined />} onClick={() => nav(`/gold/${l.id}/receipt`)}>{t('gold.d.printPledge')}</Button>}
          {l.status === 'CLOSED' && <Button type="primary" icon={<FileProtectOutlined />} onClick={() => nav(`/gold/${l.id}/return-note`)}>{t('gold.rn.print')}</Button>}
          {l.status === 'ACTIVE' && can('txn.post') && <Button icon={<DollarOutlined />} onClick={() => setPaying(true)}>{t('gold.d.collect')}</Button>}
          {l.status === 'ACTIVE' && can('txn.post') && <Button type="primary" icon={<GiftOutlined />} onClick={() => setClosing(true)}>{t('gold.d.closeReturn')}</Button>}
        </Space>
      </div>

      {l.status === 'PENDING' && (
        <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('gold.d.pendingTitle')} description={t('gold.d.pendingText')}
          action={can('loan.sanction') ? <Link to="/approvals"><Button size="small" type="primary">{t('gold.d.goApprove')}</Button></Link> : undefined} />
      )}
      {l.status === 'REJECTED' && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('gold.d.rejected')} />}
      {l.status === 'CLOSED' && (
        <Alert type="info" showIcon style={{ marginBottom: 12 }}
          title={<>{t('gold.d.closedOn', { date: date(l.closedOn) })} · {t('gold.returnedTo', { name: l.releasedTo })}
            {l.releasedAt && <span className="muted small"> ({dayjs(l.releasedAt).format('DD-MM-YYYY h:mm a')})</span>}
            {l.closeVoucherId && <> · <Link to={`/books/vouchers/${l.closeVoucherId}`}>{l.closeVoucherNo}</Link></>}</>} />
      )}
      {l.status === 'ACTIVE' && daysTo !== null && daysTo < 0 && (
        <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('gold.d.overdueTitle', { count: -daysTo, date: date(l.dueDate) })} description={t('gold.d.overdueText')} />
      )}

      <div className="fd-detail">
        <MemberSideCard memberId={l.memberId} memberNo={l.memberNo} nameEn={l.memberName} nameKn={l.memberNameKn} today={l.businessDate}
          otherLabel={t('gold.d.otherLoans')}
          countOther={accounts => accounts.filter(a => a.productKind === 'LOAN' && a.accountNo !== l.accountNo && a.status === 'ACTIVE').length} />

        <main className="fd-main">
          <section className="fd-summary">
            <div className="fd-summary-band">
              <div>
                <div className="fd-summary-title">{t('gold.d.summary', { name: name(l.memberName, l.memberNameKn) })} {stateTag}</div>
                <div className="fd-summary-sub"><span className="num">{l.accountNo ?? t('gold.d.application', { id: l.id })}</span> · {name(l.schemeNameEn, l.schemeNameKn)}</div>
              </div>
              <div className="gold-packet-badge" title={t('gold.packetNo')}>
                <span>{t('gold.packetNo')}</span><strong className="num">{l.packetNo}</strong>
              </div>
            </div>
            <div className="fd-tiles">
              <div className="fd-tile">
                <span>{t('gold.loanAmount')}</span><strong className="num">{money(l.principal)}</strong>
                <small>{Number(l.rate).toFixed(2)}% · {t('fd.months', { count: l.months })}</small>
              </div>
              <div className="fd-tile">
                <span>{l.sanctionedOn ? t('gold.sanctionedOn') : t('gold.appliedOn')}</span><strong className="num">{date(l.sanctionedOn ?? l.appliedOn)}</strong>
                <small>{l.sanctionedBy ? t('fd.d.by', { name: l.sanctionedBy }) : t('fd.d.by', { name: l.createdBy })}</small>
              </div>
              <div className="fd-tile">
                <span>{t('gold.dueOn')}</span><strong className="num">{date(l.dueDate)}</strong>
                <small>{l.status === 'ACTIVE' && daysTo !== null ? daysTo >= 0 ? t('fd.d.daysLeft', { count: daysTo }) : t('gold.overdueBy', { count: -daysTo }) : ''}</small>
              </div>
              <div className="fd-tile">
                <span>{t('gold.outstanding')}</span><strong className="num">{l.status === 'ACTIVE' ? money(l.outstanding) : money(0)}</strong>
                <small>{t('gold.interestPaidSoFar', { amount: formatMoney(l.interestPaid) })}</small>
              </div>
              <div className={`fd-tile${d && Number(d.penal) > 0 ? ' is-alert' : ' is-today'}`}>
                <span>{t('gold.d.toClose')}</span>
                <strong className="num">{l.closingDues ? money(l.closingDues.total) : '—'}</strong>
                <small>{l.closingDues?.minimumApplied ? t('gold.d.minimumNote', { days: l.minInterestDays })
                  : d ? t('gold.d.interestToday', { amount: formatMoney(d.interest), days: d.days }) + (Number(d.penal) > 0 ? ` · ${t('gold.d.penalToday', { amount: formatMoney(d.penal) })}` : '') : ''}</small>
              </div>
              <div className="fd-tile is-target">
                <span>{t('gold.gold')}</span><strong className="num">{Number(l.netWeight).toFixed(3)} g</strong>
                <small>{l.todayValue ? <>{t('gold.d.worthToday', { amount: formatMoney(l.todayValue) })}{l.ltvNow && <> · <span style={{ color: ltvColor, fontWeight: ltvColor ? 600 : undefined }}>{t('gold.d.ltvNow', { ltv: Number(l.ltvNow).toFixed(1) })}</span></>}</> : ''}</small>
              </div>
            </div>
          </section>

          <Card size="small" title={t('gold.p.title')} className="gold-photos-section" style={{ marginBottom: 12 }}
            extra={<span className="muted small">{t('gold.p.count', { count: l.photos.length })}</span>}>
            {l.photos.some(p => p.stage === 'RELEASE') ? (
              <div className="gold-photo-sets">
                <section><h4>{t('gold.p.atPledge', { date: date(l.sanctionedOn ?? l.appliedOn) })}</h4>
                  <GoldPhotoGallery loanId={l.id} photos={l.photos.filter(p => p.stage === 'PLEDGE')} canAdd={false} /></section>
                <section><h4>{t('gold.p.atRelease', { date: date(l.closedOn), name: l.releasedTo ?? '' })}</h4>
                  <GoldPhotoGallery loanId={l.id} photos={l.photos.filter(p => p.stage === 'RELEASE')} canAdd={false} /></section>
              </div>
            ) : <GoldPhotoGallery loanId={l.id} photos={l.photos} canAdd={(l.status === 'ACTIVE' || l.status === 'PENDING') && can('txn.post')} />}
          </Card>

          <Card size="small" title={t('gold.ornaments')} styles={{ body: { padding: 0 } }}>
            <Table size="small" rowKey="seq" pagination={false} dataSource={l.items} scroll={{ x: 700 }}
              summary={() => (
                <Table.Summary.Row>
                  <Table.Summary.Cell index={0} colSpan={3}><strong>{t('gold.total')}</strong></Table.Summary.Cell>
                  <Table.Summary.Cell index={3} align="right"><span className="num">{Number(l.grossWeight).toFixed(3)}</span></Table.Summary.Cell>
                  <Table.Summary.Cell index={4} />
                  <Table.Summary.Cell index={5} align="right"><strong className="num">{Number(l.netWeight).toFixed(3)}</strong></Table.Summary.Cell>
                  <Table.Summary.Cell index={6} />
                  <Table.Summary.Cell index={7} align="right"><span className="num">{Number(l.fineWeight).toFixed(3)}</span></Table.Summary.Cell>
                  <Table.Summary.Cell index={8} align="right"><strong className="num">{money(l.goldValue)}</strong></Table.Summary.Cell>
                </Table.Summary.Row>
              )}
              columns={[
                { title: '#', dataIndex: 'seq', width: 40 },
                { title: t('gold.kind'), render: (_, i) => <div>{t(`gold.kinds.${i.kind}`)}{i.description && <div className="small muted">{i.description}</div>}</div> },
                { title: t('gold.pieces'), dataIndex: 'pieces', align: 'right' },
                { title: t('gold.gross'), align: 'right', render: (_, i) => <span className="num">{Number(i.grossWeight).toFixed(3)}</span> },
                { title: t('gold.deduction'), align: 'right', render: (_, i) => <span className="num">{Number(i.deduction).toFixed(3)}</span> },
                { title: t('gold.net'), align: 'right', render: (_, i) => <strong className="num">{Number(i.netWeight).toFixed(3)}</strong> },
                { title: t('gold.carat'), align: 'right', render: (_, i) => <span className="num">{Number(i.carat)} ct</span> },
                { title: t('gold.fine22'), align: 'right', render: (_, i) => <span className="num">{Number(i.fineWeight).toFixed(3)}</span> },
                { title: t('gold.valueAt', { rate: formatMoney(l.goldRate) }), align: 'right', render: (_, i) => <span className="num">{money(i.value)}</span> },
              ]} />
          </Card>

          <div className="fd-cards-2">
            <Card title={t('gold.d.loanDetails')} size="small">
              <dl className="fd-rows">
                <div><dt>{t('gold.loanNo')}</dt><dd className="num">{l.accountNo ?? '—'}</dd></div>
                <div><dt>{t('gold.scheme')}</dt><dd>{name(l.schemeNameEn, l.schemeNameKn)}</dd></div>
                <div><dt>{t('gold.loanAmount')}</dt><dd className="num">{money(l.principal)}</dd></div>
                <div className="stack"><dt /><dd className="small muted">{amountInWords(toPaise(l.principal) ?? 0)}</dd></div>
                <div><dt>{t('gold.rate')}</dt><dd className="num">{Number(l.rate).toFixed(2)}% {t('fd.perYear')}</dd></div>
                <div><dt>{t('gold.penalRate')}</dt><dd className="num">+{Number(l.penalRate).toFixed(2)}% {t('gold.afterDue')}</dd></div>
                <div><dt>{t('gold.minInterest')}</dt><dd>{t('fd.days', { count: l.minInterestDays })}</dd></div>
                <div><dt>{t('gold.goldRateUsed')}</dt><dd className="num">{money(l.goldRate)} / g</dd></div>
                <div><dt>{t('gold.eligible')}</dt><dd className="num">{money(l.eligible)}</dd></div>
                <div><dt>{t('gold.appraiser')}</dt><dd>{l.appraiser ?? '—'}</dd></div>
                <div><dt>{t('gold.enteredBy')}</dt><dd>{l.createdBy}</dd></div>
                {l.remarks && <div className="stack"><dt>{t('gold.remarks')}</dt><dd>{l.remarks}</dd></div>}
              </dl>
            </Card>
            <Card title={t('gold.d.moneyDetails')} size="small">
              <dl className="fd-rows">
                <div><dt>{t('gold.processingFee')}</dt><dd className="num">{money(l.processingFee)}</dd></div>
                <div><dt>{t('gold.appraisalFee')}</dt><dd className="num">{money(l.appraisalFee)}</dd></div>
                <div><dt>{t('gold.netPayout')}</dt><dd className="num"><strong>{money(net)}</strong></dd></div>
                <div><dt>{t('gold.paidBy')}</dt><dd className="num">{l.disburseTo === 'CASH' ? t('fd.viaCash') : t('fd.d.fromSb', { no: l.disburseAccountNo })}</dd></div>
                {l.openVoucherNo && <div><dt>{t('gold.payVoucher')}</dt><dd><Link className="num" to={`/books/vouchers/${l.openVoucherId}`}>{l.openVoucherNo}</Link></dd></div>}
                <div><dt>{t('gold.interestPaid')}</dt><dd className="num">{money(l.interestPaid)}</dd></div>
                {Number(l.penalPaid) > 0 && <div><dt>{t('gold.penalPaid')}</dt><dd className="num">{money(l.penalPaid)}</dd></div>}
                {d && <DuesRows d={d} money={money} />}
              </dl>
            </Card>
          </div>

          <Card size="small" title={t('fd.d.history')} styles={{ body: { padding: 0 } }}>
            <Table<GoldTxn> className="fd-history" size="small" rowKey="voucherId" pagination={false} dataSource={l.transactions} scroll={{ x: 640 }}
              rowClassName={r => r.reversed ? 'row-reversed' : ''}
              locale={{ emptyText: t('gold.d.noTxns') }}
              columns={[
                // Date with time and voucher under it, so the table fits a laptop screen without sideways scrolling
                {
                  title: t('fd.d.when'), render: (_, r) => (
                    <div className="num">{date(r.businessDate)} <span className="small muted">{dayjs(r.postedAt).format('hh:mm A')}</span>
                      <div className="small"><Link to={`/books/vouchers/${r.voucherId}`}>{r.voucherNo}</Link></div></div>
                  ),
                },
                { title: t('fd.kind'), render: (_, r) => <Tag color={KIND_COLOR[r.kind] ?? 'default'}>{t(`gold.d.kinds.${r.kind}`, { defaultValue: r.kind })}</Tag> },
                { title: t('gold.d.loanCol'), align: 'right', render: (_, r) => <span className="num">{Number(r.principal) === 0 ? '' : `${Number(r.principal) > 0 ? '+' : '−'} ₹ ${formatMoney(Math.abs(Number(r.principal)).toFixed(2))}`}</span> },
                { title: t('fd.interest'), align: 'right', render: (_, r) => <span className="num">{Number(r.interest) ? money(r.interest) : ''}</span> },
                // Penal interest and fees only when this loan has any, so the table fits a laptop screen
                { title: t('gold.penal'), align: 'right', hidden: !l.transactions.some(r => Number(r.penal)), render: (_, r) => <span className="num">{Number(r.penal) ? money(r.penal) : ''}</span> },
                { title: t('gold.fees'), align: 'right', hidden: !l.transactions.some(r => Number(r.fees)), render: (_, r) => <span className="num">{Number(r.fees) ? money(r.fees) : ''}</span> },
                { title: t('fd.d.via'), render: (_, r) => <span className="num">{r.via === 'CASH' ? t('fd.viaCash') : r.viaAccountNo ?? ''}</span> },
                { title: t('fd.d.byCol'), dataIndex: 'by', responsive: ['xxl'] },
                {
                  title: t('fd.d.receipt'), align: 'center', className: 'no-print', render: (_, r) => (
                    <Tooltip title={t('fd.d.printReceipt')}><Button size="small" shape="circle" icon={<EyeOutlined />} aria-label={t('fd.d.printReceipt')} onClick={() => nav(`/vouchers/${r.voucherId}`)} /></Tooltip>
                  ),
                },
              ]} />
          </Card>
        </main>
      </div>

      {l.status === 'ACTIVE' && <PayModal l={l} open={paying} onClose={() => setPaying(false)} />}
      {l.status === 'ACTIVE' && <CloseModal l={l} open={closing} onClose={() => setClosing(false)} />}
    </div>
  )
}

function DuesRows({ d, money }: { d: GoldDues; money: (v: string) => string }) {
  const { t } = useTranslation()
  return (
    <>
      <div className="fd-rows-subtitle">{t('gold.d.duesToday', { date: dayjs(d.asOf).format('DD-MM-YYYY') })}</div>
      <div><dt>{t('gold.outstanding')}</dt><dd className="num">{money(d.principal)}</dd></div>
      <div><dt>{t('gold.d.interestDays', { count: d.days })}</dt><dd className="num">{money(d.interest)}</dd></div>
      {Number(d.penal) > 0 && <div><dt>{t('gold.d.penalDays', { count: d.overdueDays })}</dt><dd className="num">{money(d.penal)}</dd></div>}
    </>
  )
}

function PayModal({ l, open, onClose }: { l: GoldLoanView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const d = l.dues!
  const [amount, setAmount] = useState<number | null>(null)
  // Cash once the drawer is known to be open; until the clerk picks, the choice follows it
  const [picked, setVia] = useState<'CASH' | 'SB' | null>(null)
  const via = picked ?? (drawer.data ? 'CASH' : 'SB')
  const [key, setKey] = useState(() => newKey('goldpay'))
  const interestOnly = Number(d.interest) + Number(d.penal)
  const amt = amount ?? interestOnly
  const shown = amount ?? (interestOnly > 0 ? interestOnly : null)
  // The same split the server makes: penal first, then interest, then principal
  const penal = Math.min(amt, Number(d.penal))
  const interest = Math.min(amt - penal, Number(d.interest))
  const principal = Math.max(0, amt - penal - interest)
  const pay = useMutation({
    mutationFn: () => api<GoldPayResult>(`/gold/${l.id}/pay`, { body: { amount: amt.toFixed(2), via, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('gold.d.paidOk', { amount: formatMoney(amt.toFixed(2)), outstanding: formatMoney(r.outstanding) }))
      setKey(newKey('goldpay')); setAmount(null); onClose()
      void qc.invalidateQueries({ queryKey: ['gold'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open={open} onCancel={onClose} title={t('gold.d.collectTitle', { no: l.accountNo })} okText={t('gold.d.collectOk', { amount: formatMoney(amt.toFixed(2)) })}
      okButtonProps={{ disabled: amt <= 0 || amt >= Number(d.total), loading: pay.isPending }} onOk={() => pay.mutate()} width={520}>
      <dl className="fd-quote">
        <div><dt>{t('gold.outstanding')}</dt><dd className="num">₹ {formatMoney(d.principal)}</dd></div>
        <div><dt>{t('gold.d.interestDays', { count: d.days })}</dt><dd className="num">₹ {formatMoney(d.interest)}</dd></div>
        {Number(d.penal) > 0 && <div><dt>{t('gold.d.penalDays', { count: d.overdueDays })}</dt><dd className="num">₹ {formatMoney(d.penal)}</dd></div>}
      </dl>
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.amountPaid')}</div>
      <Space wrap>
        <InputNumber size="large" min={1} max={Number(d.total) - 0.01} precision={2} prefix="₹" value={shown} placeholder="0.00" onChange={v => setAmount(v)} style={{ width: 200 }} aria-label={t('gold.d.amountPaid')} />
        {interestOnly > 0 && <Button onClick={() => setAmount(interestOnly)}>{t('gold.d.interestOnly')}</Button>}
      </Space>
      <dl className="fd-quote" style={{ marginTop: 12 }}>
        {penal > 0 && <div><dt>{t('gold.penal')}</dt><dd className="num">₹ {formatMoney(penal.toFixed(2))}</dd></div>}
        <div><dt>{t('fd.interest')}</dt><dd className="num">₹ {formatMoney(interest.toFixed(2))}</dd></div>
        <div><dt>{t('gold.d.towardsLoan')}</dt><dd className="num">₹ {formatMoney(principal.toFixed(2))}</dd></div>
        <div className="big"><dt>{t('gold.d.leftAfter')}</dt><dd className="num">₹ {formatMoney((Number(d.principal) - principal).toFixed(2))}</dd></div>
      </dl>
      {amt >= Number(d.total) && <Alert type="info" showIcon style={{ marginTop: 8 }} title={t('gold.d.useClose')} />}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.takenAs')}</div>
      <Radio.Group value={via} onChange={e => setVia(e.target.value)} optionType="button"
        options={[{ value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }, { value: 'SB', label: t('gold.d.fromSavings') }]} />
      <ChequeHint memberId={l.memberId} accountNo={l.accountNo} closing={false} amount={amt.toFixed(2)} />
    </Modal>
  )
}

function CloseModal({ l, open, onClose }: { l: GoldLoanView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const d = l.closingDues!
  // Cash once the drawer is known to be open; until the clerk picks, the choice follows it
  const [picked, setVia] = useState<'CASH' | 'SB' | null>(null)
  const via = picked ?? (drawer.data ? 'CASH' : 'SB')
  const [releasedTo, setReleasedTo] = useState('')
  const [checked, setChecked] = useState(false)
  const [photos, setPhotos] = useState<PreparedImage[]>([])
  const [key, setKey] = useState(() => newKey('goldclose'))
  const close = useMutation({
    mutationFn: () => api<GoldPayResult>(`/gold/${l.id}/close`, {
      body: { via, releasedTo: releasedTo || null, idempotencyKey: key, photos: photos.map(p => ({ contentType: p.contentType, base64: p.base64, caption: null })) },
    }),
    onSuccess: () => {
      message.success(t('gold.d.closedOk'))
      setKey(newKey('goldclose')); setPhotos([]); onClose()
      void qc.invalidateQueries({ queryKey: ['gold'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open={open} onCancel={onClose} title={t('gold.d.closeTitle', { no: l.accountNo })} width={640}
      okText={t('gold.d.closeOk', { amount: formatMoney(d.total) })} okButtonProps={{ disabled: !checked || photos.length === 0, loading: close.isPending }} onOk={() => close.mutate()}>
      <dl className="fd-quote">
        <div><dt>{t('gold.outstanding')}</dt><dd className="num">₹ {formatMoney(d.principal)}</dd></div>
        <div><dt>{d.minimumApplied ? t('gold.d.interestMinimum', { count: l.minInterestDays }) : t('gold.d.interestDays', { count: d.days })}</dt><dd className="num">₹ {formatMoney(d.interest)}</dd></div>
        {Number(d.penal) > 0 && <div><dt>{t('gold.d.penalDays', { count: d.overdueDays })}</dt><dd className="num">₹ {formatMoney(d.penal)}</dd></div>}
        <div className="big"><dt>{t('gold.d.payToClose')}</dt><dd className="num">₹ {formatMoney(d.total)}</dd></div>
      </dl>
      {d.minimumApplied && <Alert type="info" showIcon style={{ marginTop: 8 }} title={t('gold.d.minimumApplied', { days: l.minInterestDays })} />}
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.takenAs')}</div>
      <Radio.Group value={via} onChange={e => setVia(e.target.value)} optionType="button"
        options={[{ value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }, { value: 'SB', label: t('gold.d.fromSavings') }]} />
      <ChequeHint memberId={l.memberId} accountNo={l.accountNo} closing amount={d.total} />
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.d.handedTo')}</div>
      <Input value={releasedTo} onChange={e => setReleasedTo(e.target.value)} placeholder={l.memberName} maxLength={120} />
      <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.p.releaseTitle')} <span className="req-mark">*</span></div>
      <GoldPhotoPicker value={photos} onChange={setPhotos} empty={t('gold.p.releaseNone')} hint={t('gold.p.releaseHint')} />
      <label className="gold-check">
        <input type="checkbox" checked={checked} onChange={e => setChecked(e.target.checked)} />
        <span>{t('gold.d.verifyReturn', { count: l.items.length, grams: Number(l.netWeight).toFixed(3), packet: l.packetNo ?? '—' })}</span>
      </label>
    </Modal>
  )
}

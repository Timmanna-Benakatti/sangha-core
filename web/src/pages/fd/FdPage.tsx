import { ArrowLeftOutlined, EyeOutlined, FileProtectOutlined, PrinterOutlined, StopOutlined, UserOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Avatar, Button, Card, Skeleton, Space, Table, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { FdClosureQuote, FdTxn, FdView, MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'
import { addressText, useDocUrl } from '../member/shared'
import { FdCloseModal } from './FdCloseModal'
import { periodText } from './fdText'

const KIND_COLOR: Record<string, string> = { DEPOSIT: 'green', INTEREST: 'blue', CLOSURE: 'orange', RENEWAL: 'cyan', REVERSAL: 'red' }

/** One FD at a glance: the depositor, what the deposit earns, what closing today would pay, and every voucher in its life. */
export default function FdPage() {
  const { accountNo = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const session = useBranchSession()
  const today = session.data?.day?.businessDate
  const [params, setParams] = useSearchParams()
  const [closing, setClosing] = useState(params.get('close') === '1')
  const fd = useQuery({ queryKey: ['fd', accountNo], queryFn: () => api<FdView>(`/fd/${accountNo}`) })
  const f = fd.data
  const member = useQuery({ queryKey: ['member', String(f?.memberId)], queryFn: () => api<MemberDetail>(`/members/${f!.memberId}`), enabled: !!f })
  const m = member.data
  const photo = useDocUrl(f?.memberId, 'PHOTO', !!m?.documents.includes('PHOTO'))
  const quote = useQuery({
    queryKey: ['fd-closure', accountNo], queryFn: () => api<FdClosureQuote>(`/fd/${accountNo}/closure`),
    enabled: f?.status === 'ACTIVE',
  })

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A4 portrait; margin: 10mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  if (fd.isLoading) return <div className="page"><Skeleton active /></div>
  if (!f) return <div className="page"><Alert type="error" showIcon title={errorText(fd.error)} /></div>
  const q = quote.data
  const matured = !!today && f.maturityDate <= today
  const payout = f.interestMode !== 'CUMULATIVE'
  const contractInterest = payout ? f.schedule.reduce((s, p) => s + Number(p.interest), 0) : Number(f.maturityAmount) - Number(f.principal)
  const daysLeft = today ? dayjs(f.maturityDate).diff(dayjs(today), 'day') : null
  const closeTxn = f.transactions.find(x => x.voucherId === f.closeVoucherId)
  const nominees = (m?.family ?? []).filter(x => x.isNominee)
  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'
  const money = (v: string | number) => `₹ ${formatMoney(typeof v === 'number' ? v.toFixed(2) : v)}`
  const signed = (v: string) => Number(v) === 0 ? '' : `${Number(v) > 0 ? '+' : '−'} ₹ ${formatMoney(Math.abs(Number(v)).toFixed(2))}`
  const via = (v: FdView['paidVia'], no: string | null) =>
    v === 'CASH' ? t('fd.viaCash') : v === 'FD' ? t('fd.d.fromFd', { no }) : v === 'SB' ? t('fd.d.fromSb', { no }) : '—'
  const stateTag = f.status === 'CLOSED'
    ? <Tag color="default">{f.closureType === 'PREMATURE' ? t('fd.st.closedEarly') : t('fd.st.closedMaturity')}</Tag>
    : matured ? <Tag color="gold">{t('fd.st.matured')}</Tag> : <Tag color="green">{t('fd.st.running')}</Tag>
  const closeModal = () => { setClosing(false); if (params.has('close')) setParams({}, { replace: true }) }
  // Simple interest under six months, quarterly compounding from six months (see FdMath)
  const interestType = payout ? t('fd.d.simple') : f.tenureDays < 182 ? t('fd.d.simple') : t('fd.d.compoundQuarterly')

  return (
    <div className="page page-wide fd-detail-page">
      <div className="voucher-actions no-print">
        <Space wrap>
          <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
          <h1 className="page-title" style={{ margin: 0 }}>{t('fd.d.title')}</h1>
        </Space>
        <Space wrap>
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('fd.d.printPage')}</Button>
          {f.openVoucherId && <Button icon={<PrinterOutlined />} onClick={() => nav(`/vouchers/${f.openVoucherId}`)}>{t('fd.d.printReceipt')}</Button>}
          <Button type="primary" icon={<FileProtectOutlined />} onClick={() => nav(`/fd/${f.accountNo}/bond`)}>{t('fd.d.printBond')}</Button>
        </Space>
      </div>

      {f.status === 'CLOSED' && (
        <Alert type="info" showIcon style={{ marginBottom: 12 }}
          title={<>{t(f.closureType === 'PREMATURE' ? 'fd.closedEarly' : 'fd.closedMaturity', { date: date(f.closedOn) })}
            {f.closeVoucherId && <> · <Link to={`/books/vouchers/${f.closeVoucherId}`}>{f.closeVoucherNo}</Link></>}
            {f.renewedTo && <> · {t('fd.renewedAs')} <Link to={`/fd/${f.renewedTo}`}>{f.renewedTo}</Link></>}</>} />
      )}

      <div className="fd-detail">
        <aside className="fd-member">
          <Card>
            <div className="fd-member-head">
              {photo.data
                ? <img src={photo.data} alt="" className="fd-member-photo" />
                : <Avatar size={88} icon={<UserOutlined />} style={{ background: '#E3EBE6', color: '#1E5B4F' }} />}
              <div className="fd-member-name">{name(f.memberName, f.memberNameKn)}</div>
              <div className="num muted">{f.memberNo}</div>
              <Link to={`/members/${f.memberId}`}><Button size="small" style={{ marginTop: 8 }}>{t('fd.d.viewProfile')}</Button></Link>
            </div>
            {member.isLoading ? <Skeleton active paragraph={{ rows: 6 }} /> : m && (
              <>
                <div className="fd-member-part">
                <div className="fd-rows-title">{t('fd.d.personal')}</div>
                <dl className="fd-rows">
                  <div><dt>{t('fd.d.gender')}</dt><dd>{m.gender ? t(`fd.d.genders.${m.gender}`) : '—'}</dd></div>
                  <div><dt>{t('fd.d.dob')}</dt><dd className="num">{m.dateOfBirth ? `${date(m.dateOfBirth)} (${dayjs(today).diff(dayjs(m.dateOfBirth), 'year')})` : '—'}</dd></div>
                  <div><dt>{t('fd.d.fatherOrSpouse')}</dt><dd>{m.fatherOrSpouse || '—'}</dd></div>
                  <div><dt>{t('fd.d.mother')}</dt><dd>{m.motherName || '—'}</dd></div>
                </dl>
                </div><div className="fd-member-part">
                <div className="fd-rows-title">{t('fd.d.contact')}</div>
                <dl className="fd-rows">
                  <div><dt>{t('fd.d.mobile')}</dt><dd className="num">{m.phone ? <a href={`tel:${m.phone}`}>{m.phone}</a> : '—'}</dd></div>
                  <div><dt>{t('fd.d.email')}</dt><dd>{m.email || '—'}</dd></div>
                  <div className="stack"><dt>{t('fd.d.address')}</dt><dd>{addressText(m.addresses[0]) || name(m.addressEn ?? '', m.addressKn ?? '') || '—'}</dd></div>
                </dl>
                </div><div className="fd-member-part">
                <div className="fd-rows-title">{t('fd.d.office')}</div>
                <dl className="fd-rows">
                  <div><dt>{t('fd.d.memberSince')}</dt><dd className="num">{date(m.joinedOn)}</dd></div>
                  <div><dt>{t('fd.d.otherFds')}</dt><dd className="num">{m.accounts.filter(a => a.productKind === 'FIXED' && a.accountNo !== f.accountNo && a.status === 'ACTIVE').length}</dd></div>
                </dl>
                </div>
              </>
            )}
          </Card>
        </aside>

        <main className="fd-main">
          <section className="fd-summary">
            <div className="fd-summary-band">
              <div>
                <div className="fd-summary-title">{t('fd.d.summary', { name: name(f.memberName, f.memberNameKn) })} {stateTag}</div>
                <div className="fd-summary-sub"><span className="num">{f.accountNo}</span> · {name(f.schemeNameEn, f.schemeNameKn)}</div>
              </div>
              {f.status === 'ACTIVE' && can('txn.post') && (matured || can('fd.close_early')) && (
                <Button className="no-print" icon={<StopOutlined />} onClick={() => setClosing(true)}>{matured ? t('fd.payOrRenew') : t('fd.closeEarly')}</Button>
              )}
            </div>
            <div className="fd-tiles">
              <div className="fd-tile">
                <span>{t('fd.d.deposit')}</span><strong className="num">{money(f.principal)}</strong>
                <small>{Number(f.rate).toFixed(2)}% · {periodText(f.tenureDays, t)}</small>
              </div>
              <div className="fd-tile">
                <span>{t('fd.opens')}</span><strong className="num">{date(f.openedOn)}</strong>
                <small>{f.openedBy ? t('fd.d.by', { name: f.openedBy }) : ''}</small>
              </div>
              <div className="fd-tile">
                <span>{t('fd.matures')}</span><strong className="num">{date(f.maturityDate)}</strong>
                <small>{f.status === 'CLOSED' ? t('fd.d.closedOn', { date: date(f.closedOn) }) : daysLeft === null ? '' : daysLeft > 0 ? t('fd.d.daysLeft', { count: daysLeft }) : t('fd.st.matured')}</small>
              </div>
              <div className="fd-tile">
                <span>{t('fd.d.interestTotal')}</span><strong className="num">{money(contractInterest)}</strong>
                <small>{t(`fd.modesShort.${f.interestMode}`)}</small>
              </div>
              <div className="fd-tile is-today">
                {f.status === 'ACTIVE' ? (
                  <>
                    <span>{t('fd.d.ifClosedToday')}</span>
                    <strong className="num">{q ? money(q.payable) : '…'}</strong>
                    <small>{q ? t('fd.d.todayInterest', { amount: formatMoney(q.interestEarned), rate: Number(q.rateApplied).toFixed(2) }) : ''}</small>
                  </>
                ) : (
                  <>
                    <span>{t('fd.d.paidAtClosure')}</span>
                    <strong className="num">{closeTxn ? money(-Number(closeTxn.principal) + Number(closeTxn.interest)) : '—'}</strong>
                    <small>{closeTxn ? t('fd.d.withInterest', { amount: formatMoney(closeTxn.interest) }) : ''}</small>
                  </>
                )}
              </div>
              <div className="fd-tile is-target">
                <span>{t('fd.maturityAmount')}</span><strong className="num">{money(f.maturityAmount)}</strong>
                <small>{payout ? t('fd.d.principalBack') : t('fd.d.principalPlusInterest')}</small>
              </div>
            </div>
          </section>

          <div className="fd-cards-2">
            <Card title={t('fd.d.basic')} size="small">
              <dl className="fd-rows">
                <div><dt>{t('fd.fdNo')}</dt><dd className="num">{f.accountNo}</dd></div>
                <div><dt>{t('fd.principal')}</dt><dd className="num">{money(f.principal)}</dd></div>
                <div className="stack"><dt /><dd className="small muted">{amountInWords(toPaise(f.principal) ?? 0)}</dd></div>
                <div><dt>{t('fd.rate')}</dt><dd className="num">{Number(f.rate).toFixed(2)}% {t('fd.perYear')}
                  {f.premiumKind && <div className="small muted">{t(`fd.premium.${f.premiumKind}`, { rate: Number(f.premium).toFixed(2) })}</div>}</dd></div>
                <div><dt>{t('fd.scheme')}</dt><dd>{name(f.schemeNameEn, f.schemeNameKn)}</dd></div>
                <div><dt>{t('fd.period')}</dt><dd>{periodText(f.tenureDays, t)}{periodText(f.tenureDays, t) !== t('fd.days', { count: f.tenureDays }) && <span className="muted small num"> ({t('fd.days', { count: f.tenureDays })})</span>}</dd></div>
                <div><dt>{t('fd.opens')}</dt><dd className="num">{date(f.openedOn)}{f.openedAt && <span className="muted small"> {dayjs(f.openedAt).format('hh:mm A')}</span>}</dd></div>
                <div><dt>{t('fd.matures')}</dt><dd className="num">{date(f.maturityDate)}</dd></div>
                <div><dt>{t('fd.openedBy')}</dt><dd>{f.openedBy ?? '—'}</dd></div>
                {f.renewedFrom && <div><dt>{t('fd.d.renewalOf')}</dt><dd><Link className="num" to={`/fd/${f.renewedFrom}`}>{f.renewedFrom}</Link></dd></div>}
              </dl>
            </Card>
            <Card title={t('fd.d.financial')} size="small">
              <dl className="fd-rows">
                <div><dt>{t('fd.status')}</dt><dd>{stateTag}</dd></div>
                <div><dt>{t('fd.d.interestType')}</dt><dd>{interestType}</dd></div>
                <div><dt>{t('fd.d.payoutFrequency')}</dt><dd>{t(`fd.modesShort.${f.interestMode}`)}</dd></div>
                {payout && f.schedule[0] && <div><dt>{t(`fd.every.${f.interestMode}`)}</dt><dd className="num">{money(f.schedule[0].interest)}</dd></div>}
                <div><dt>{t('fd.d.interestTotal')}</dt><dd className="num">{money(contractInterest)}</dd></div>
                <div><dt>{t('fd.maturityAmount')}</dt><dd className="num"><strong>{money(f.maturityAmount)}</strong></dd></div>
                <div><dt>{t('fd.d.paymentMode')}</dt><dd className="num">{via(f.paidVia, f.paidFromAccountNo)}</dd></div>
                {f.openVoucherNo && <div><dt>{t('fd.d.receiptNo')}</dt><dd><Link className="num" to={`/books/vouchers/${f.openVoucherId}`}>{f.openVoucherNo}</Link></dd></div>}
                {payout && <div><dt>{t('fd.paidInto')}</dt><dd className="num">{f.payoutAccountNo}</dd></div>}
                {(payout || Number(f.interestPaid) !== 0) && <div><dt>{t('fd.d.interestPaidSoFar')}</dt><dd className="num">{money(f.interestPaid)}</dd></div>}
                <div><dt>{t('fd.d.balance')}</dt><dd className="num">{money(f.balance)}</dd></div>
              </dl>
            </Card>
          </div>

          <Card size="small" title={t('fd.d.nominees')} className="fd-nominees"
            extra={<Link to={`/members/${f.memberId}`} className="no-print">{t('fd.d.editInProfile')}</Link>}>
            {nominees.length === 0
              ? <Alert type="warning" showIcon title={t('fd.d.noNominee')} />
              : (
                <div className="fd-nominee-list">
                  {nominees.map(n => (
                    <div key={n.seq}>
                      <strong>{n.name}</strong>
                      <span>{t('fd.d.relation')}: {n.relationship}</span>
                      {n.age !== null && <span>{t('fd.d.age')}: <span className="num">{n.age}</span></span>}
                      <span>{t('fd.d.share')}: <span className="num">{Number(n.nomineePercent).toFixed(0)}%</span></span>
                    </div>
                  ))}
                </div>
              )}
            <p className="muted small" style={{ margin: '8px 0 0' }}>{t('fd.d.nomineeNote')}</p>
          </Card>

          {payout && (
            <Card size="small" title={t('fd.schedule')}>
              <div className="fd-schedule-wrap"><Table className="fd-schedule" size="small" rowKey="no" pagination={false} dataSource={f.schedule}
                columns={[
                  { title: '#', dataIndex: 'no', width: 50 },
                  { title: t('fd.periodCol'), render: (_, p) => <span className="num">{date(p.from)} – {date(p.to)}</span> },
                  { title: t('fd.interest'), align: 'right', render: (_, p) => <span className="num">{money(p.interest)}</span> },
                  {
                    title: '', width: 110, render: (_, p) => !dayjs(p.to).isAfter(dayjs(f.paidTill)) ? <Tag color="green">{t('fd.paid')}</Tag>
                      : today && !dayjs(p.to).isAfter(dayjs(today)) ? <Tag color="orange">{t('fd.due')}</Tag> : <span className="muted small">{t('fd.upcoming')}</span>,
                  },
                ]} /></div>
            </Card>
          )}

          <Card size="small" title={t('fd.d.history')} styles={{ body: { padding: 0 } }}>
            <Table<FdTxn> className="fd-history" size="small" rowKey="voucherId" pagination={false} dataSource={f.transactions} scroll={{ x: 1100 }}
              rowClassName={r => r.reversed ? 'row-reversed' : ''}
              columns={[
                { title: t('fd.d.when'), render: (_, r) => <div className="num">{date(r.businessDate)}<div className="small muted">{dayjs(r.postedAt).format('hh:mm A')}</div></div> },
                { title: t('vouchers.no'), render: (_, r) => <Link className="num" to={`/books/vouchers/${r.voucherId}`}>{r.voucherNo}</Link> },
                { title: t('fd.kind'), render: (_, r) => <Tag color={KIND_COLOR[r.kind] ?? 'default'}>{t(`fd.d.kinds.${r.kind}`, { defaultValue: r.kind })}</Tag> },
                { title: t('fd.principal'), align: 'right', render: (_, r) => <span className="num">{signed(r.principal)}</span> },
                { title: t('fd.interest'), align: 'right', render: (_, r) => <span className="num">{Number(r.interest) === 0 ? '' : money(r.interest)}</span> },
                { title: t('fd.d.via'), render: (_, r) => <span className="num">{r.via === 'CASH' ? t('fd.viaCash') : r.viaAccountNo ?? ''}</span> },
                { title: t('fd.d.details'), width: 260, className: 'fd-col-details', render: (_, r) => <span className="small">{r.narration}</span> },
                { title: t('fd.d.byCol'), dataIndex: 'by' },
                {
                  title: t('fd.d.receipt'), align: 'center', className: 'no-print', render: (_, r) => (
                    <Tooltip title={t('fd.d.printReceipt')}>
                      <Button size="small" shape="circle" icon={<EyeOutlined />} aria-label={t('fd.d.printReceipt')} onClick={() => nav(`/vouchers/${r.voucherId}`)} />
                    </Tooltip>
                  ),
                },
              ]} />
          </Card>

          {f.status === 'ACTIVE' && can('txn.post') && (
            <Card size="small" className="fd-close-bar no-print">
              <div>
                <strong>{matured ? t('fd.d.maturedBarTitle') : t('fd.d.earlyBarTitle')}</strong>
                <div className="muted small">{matured ? t('fd.d.maturedBarText') : t('fd.d.earlyBarText')}</div>
              </div>
              {matured
                ? <Button type="primary" onClick={() => setClosing(true)}>{t('fd.payOrRenew')}</Button>
                : can('fd.close_early')
                  ? <Button danger icon={<StopOutlined />} onClick={() => setClosing(true)}>{t('fd.closeEarly')}</Button>
                  : <span className="muted small">{t('fd.d.managerCloses')}</span>}
            </Card>
          )}
        </main>
      </div>

      <FdCloseModal f={f} open={closing} onClose={closeModal} />
    </div>
  )
}

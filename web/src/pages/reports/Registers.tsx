import { BankOutlined, BookOutlined, FileTextOutlined, FundOutlined, ReconciliationOutlined, SolutionOutlined, SwapOutlined, TableOutlined, TeamOutlined, UnorderedListOutlined, UserOutlined, WalletOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Empty, Select, Tag } from 'antd'
import dayjs from 'dayjs'
import { Fragment, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { CashBook, DcbRegister, DcbRow, DcbTotals, MemberStatement } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'
import { useReportParams } from './period'
import { Amt, ReportFrame, Signed } from './ReportFrame'

const d = (v: string) => dayjs(v).format('DD-MM-YYYY')
const ds = (v: string) => dayjs(v).format('DD-MM-YY')

const money = (v: string | number) => `₹ ${Number(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`

// ---------------------------------------------------------------------------
// Cash book
// ---------------------------------------------------------------------------

export function CashBookPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('today')
  const q = useQuery({
    queryKey: ['rep-cash', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<CashBook>(`/reports/cash-book?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const b = q.data
  const event = (c: string) => t(`events.${c}`, { defaultValue: c })
  return (
    <ReportFrame title={t('rep.cash')} params={params} mode="period" loading={q.isLoading} error={q.error}>
      {b && (
        <>
          <div className="report-kpis">
            <div><span>{t('rep.openingCash')}</span><strong className="num">{money(b.opening)}</strong></div>
            <div className="good"><span>{t('rep.cashIn')}</span><strong className="num">{money(b.receipts)}</strong></div>
            <div className="bad"><span>{t('rep.cashOut')}</span><strong className="num">{money(b.payments)}</strong></div>
            <div><span>{t('rep.closingCash')}</span><strong className="num">{money(b.closing)}</strong></div>
          </div>
          {b.days.length === 0 && <Empty description={t('rep.noCash')} />}
          <div className="table-scroll">
            <table className="report-table cash-book">
              <thead><tr><th>{t('reports.voucher')}</th><th>{t('rep.particulars')}</th><th className="r">{t('rep.receipt')}</th><th className="r">{t('rep.payment')}</th></tr></thead>
              <tbody>
                {b.days.map(day => (
                  <Fragment key={day.date}>
                    <tr className="rt-section"><td colSpan={4}>{dayjs(day.date).format('dddd, DD-MM-YYYY')}</td></tr>
                    <tr className="rt-head"><td /><td>{t('rep.openingCash')}</td><td className="r"><Amt v={day.opening} /></td><td /></tr>
                    {day.lines.map(l => (
                      <tr key={l.voucherId}>
                        <td><Link className="num" to={`/books/vouchers/${l.voucherId}`}>{l.voucherNo.split('/').pop()}</Link></td>
                        <td>
                          <div>{name(l.particularsEn, l.particularsKn) || event(l.eventCode)}</div>
                          <div className="muted small">{[l.memberName, l.narration && !l.memberName ? l.narration : null].filter(Boolean).join(' · ')}</div>
                        </td>
                        <td className="r">{Number(l.receipt) ? <Amt v={l.receipt} /> : ''}</td>
                        <td className="r">{Number(l.payment) ? <Amt v={l.payment} /> : ''}</td>
                      </tr>
                    ))}
                    <tr className="rt-total"><td /><td>{t('rep.dayTotal')}</td><td className="r"><Amt v={day.receipts} strong /></td><td className="r"><Amt v={day.payments} strong /></td></tr>
                    <tr className="rt-head"><td /><td>{t('rep.closingCash')}</td><td /><td className="r"><Amt v={day.closing} strong /></td></tr>
                  </Fragment>
                ))}
              </tbody>
            </table>
          </div>
          <p className="muted small">{t('rep.cashNote')}</p>
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------
// Loan demand, collection and balance
// ---------------------------------------------------------------------------

const DCB_STATUS: Record<DcbRow['status'], string> = { REGULAR: 'green', OVERDUE: 'orange', NPA: 'red', CLOSED: 'default' }

function DcbCells({ r }: { r: DcbRow | DcbTotals }) {
  return (
    <>
      <td className="r"><Amt v={r.outstandingStart} /></td>
      <td className="r"><Amt v={r.arrearsStart} /></td>
      <td className="r"><Amt v={r.currentDemand} /></td>
      <td className="r"><Amt v={r.totalDemand} /></td>
      <td className="r"><Amt v={r.againstDemand} /></td>
      <td className="r"><Amt v={r.advance} /></td>
      <td className="r"><Amt v={r.interestCollected} /></td>
      <td className="r"><Amt v={r.penalCollected} /></td>
      <td className="r"><Amt v={r.overdueEnd} /></td>
      <td className="r"><Amt v={r.outstandingEnd} /></td>
      <td className="r num">{r.recoveryPct === null ? '—' : `${Number(r.recoveryPct).toFixed(1)}%`}</td>
    </>
  )
}

export function LoanDcbPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('thisMonth')
  const q = useQuery({
    queryKey: ['rep-dcb', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<DcbRegister>(`/reports/loan-dcb?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const r = q.data
  const tt = r?.totals
  return (
    <ReportFrame title={t('rep.dcb')} params={params} mode="period" landscape loading={q.isLoading} error={q.error}>
      {r && tt && (
        <>
          <div className="report-kpis">
            <div><span>{t('rep.dcbDemand')}</span><strong className="num">{money(tt.totalDemand)}</strong></div>
            <div className="good"><span>{t('rep.dcbCollected')}</span><strong className="num">{money(tt.againstDemand)}</strong></div>
            <div><span>{t('rep.recovery')}</span><strong className="num">{tt.recoveryPct === null ? '—' : `${Number(tt.recoveryPct).toFixed(1)}%`}</strong></div>
            <div className={tt.overdueLoans ? 'bad' : ''}><span>{t('rep.overdueLoans')}</span>
              <strong className="num">{tt.overdueLoans} / {tt.loans}{tt.npaLoans ? ` · NPA ${tt.npaLoans}` : ''}</strong></div>
          </div>
          {r.groups.length === 0 ? <Empty description={t('rep.noLoans')} /> : (
            <div className="table-scroll">
              <table className="report-table dcb">
                <thead>
                  <tr>
                    <th rowSpan={2}>{t('rep.loanMember')}</th>
                    <th rowSpan={2} className="r">{t('rep.outStart')}</th>
                    <th colSpan={3} className="c">{t('rep.demand')}</th>
                    <th colSpan={4} className="c">{t('rep.collection')}</th>
                    <th rowSpan={2} className="r">{t('rep.overdueEnd')}</th>
                    <th rowSpan={2} className="r">{t('rep.outEnd')}</th>
                    <th rowSpan={2} className="r">{t('rep.recovery')}</th>
                  </tr>
                  <tr>
                    <th className="r">{t('rep.arrears')}</th><th className="r">{t('rep.current')}</th><th className="r">{t('common.total')}</th>
                    <th className="r">{t('rep.againstDemand')}</th><th className="r">{t('rep.advance')}</th><th className="r">{t('rep.interest')}</th><th className="r">{t('rep.penal')}</th>
                  </tr>
                </thead>
                <tbody>
                  {r.groups.map(g => (
                    <Fragment key={g.schemeCode}>
                      <tr className="rt-section"><td colSpan={12}>{name(g.schemeNameEn, g.schemeNameKn)}</td></tr>
                      {g.rows.map(x => (
                        <tr key={x.loanId}>
                          <td>
                            <Link className="num" to={`/loans/${x.loanId}`}>{x.accountNo}</Link>{' '}
                            <Tag color={DCB_STATUS[x.status]}>{t(`rep.dcbStatus.${x.status}`)}{x.daysOverdue > 0 ? ` · ${t('rep.days', { count: x.daysOverdue })}` : ''}</Tag>
                            <div className="small"><Link to={`/members/${x.memberId}`}>{name(x.memberName, x.memberNameKn)}</Link>
                              {x.phone && <> · <a className="num" href={`tel:${x.phone}`}>{x.phone}</a></>}</div>
                          </td>
                          <DcbCells r={x} />
                        </tr>
                      ))}
                      {r.groups.length > 1 && <tr className="rt-total"><td>{t('rep.subtotal')}</td><DcbCells r={g.totals} /></tr>}
                    </Fragment>
                  ))}
                  <tr className="rt-grand"><td>{t('common.total')}</td><DcbCells r={tt} /></tr>
                </tbody>
              </table>
            </div>
          )}
          <p className="muted small">{t('rep.dcbNote')}</p>
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------
// Member statement
// ---------------------------------------------------------------------------

export function MemberStatementPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { id } = useParams()
  const params = useReportParams('thisYear')
  const q = useQuery({
    queryKey: ['rep-statement', id, params.fromIso, params.toIso],
    queryFn: () => api<MemberStatement>(`/members/${id}/statement?from=${params.fromIso}&to=${params.toIso}`),
    enabled: !!params.fromIso && !!id,
  })
  const s = q.data
  const event = (c: string) => t(`events.${c}`, { defaultValue: c })
  return (
    <ReportFrame title={t('rep.statement')} params={params} mode="period" noScope loading={q.isLoading} error={q.error}
      subtitle={s && <><Link to={`/members/${s.memberId}`}>{name(s.nameEn, s.nameKn)}</Link> · <span className="num">{s.memberNo}</span>{s.phone ? ` · ${s.phone}` : ''}</>}>
      {s && (
        <>
          <div className="report-kpis">
            <div className="good"><span>{t('rep.held')}</span><strong className="num">{money(s.totalHeld)}</strong></div>
            <div className={Number(s.totalOwed) ? 'bad' : ''}><span>{t('rep.owed')}</span><strong className="num">{money(s.totalOwed)}</strong></div>
            <div><span>{t('rep.accounts')}</span><strong className="num">{s.accounts.length}</strong></div>
          </div>
          {s.accounts.map(a => (
            <section key={a.accountNo} className="stmt-account">
              <div className="stmt-head">
                <strong>{name(a.productNameEn, a.productNameKn)}</strong> <span className="num">{a.accountNo}</span>
                {a.status !== 'ACTIVE' && <Tag>{t(`rep.acctStatus.${a.status}`, { defaultValue: a.status })}</Tag>}
                <span className="muted small"> · {t('rep.openedOn', { date: d(a.openedOn) })}</span>
              </div>
              <div className="table-scroll">
                <table className="report-table">
                  <thead><tr>
                    <th>{t('rep.date')}</th><th>{t('rep.particulars')}</th>
                    <th className="r wide-only">{a.isLoan ? t('rep.loanGiven') : t('rep.paidOut')}</th>
                    <th className="r wide-only">{a.isLoan ? t('rep.repaid') : t('rep.paidIn')}</th>
                    <th className="r narrow-only">{t('rep.amount')}</th>
                    <th className="r">{t('rep.balance')}</th>
                  </tr></thead>
                  <tbody>
                    <tr className="rt-head"><td className="num">{ds(s.from)}</td><td>{t('rep.openingBalance')}</td><td className="wide-only" /><td className="wide-only" /><td className="narrow-only" /><td className="r"><Amt v={a.opening} /></td></tr>
                    {a.entries.map(e => (
                      <tr key={`${e.voucherId}`}>
                        <td className="num">{ds(e.date)}</td>
                        <td>{event(e.eventCode)} <Link className="muted small num" to={`/books/vouchers/${e.voucherId}`}>{e.voucherNo.split('/').pop()}</Link></td>
                        <td className="r wide-only">{Number(e.debit) ? <Amt v={e.debit} /> : ''}</td>
                        <td className="r wide-only">{Number(e.credit) ? <Amt v={e.credit} /> : ''}</td>
                        <td className="r narrow-only"><Signed v={a.isLoan ? Number(e.debit) - Number(e.credit) : Number(e.credit) - Number(e.debit)} /></td>
                        <td className="r"><Amt v={e.balance} /></td>
                      </tr>
                    ))}
                    <tr className="rt-total"><td className="num">{ds(s.to)}</td><td>{t('rep.closingBalance')}</td><td className="wide-only" /><td className="wide-only" /><td className="narrow-only" /><td className="r"><Amt v={a.closing} strong /></td></tr>
                  </tbody>
                </table>
              </div>
            </section>
          ))}
          {s.guarantees.length > 0 && (
            <section className="stmt-account">
              <div className="stmt-head"><strong>{t('rep.guarantees')}</strong></div>
              <table className="report-table">
                <thead><tr><th>{t('rep.loanMember')}</th><th className="r">{t('rep.outEnd')}</th></tr></thead>
                <tbody>
                  {s.guarantees.map(g => (
                    <tr key={g.loanId}><td><Link className="num" to={`/loans/${g.loanId}`}>{g.accountNo ?? `#${g.loanId}`}</Link> · {name(g.borrowerName, g.borrowerNameKn)} <span className="muted num">{g.borrowerNo}</span></td>
                      <td className="r"><Amt v={g.outstanding} /></td></tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------
// All reports
// ---------------------------------------------------------------------------

interface MemberHit { id: number; memberNo: string; nameEn: string; nameKn: string | null }

export function ReportsHome() {
  const { t } = useTranslation()
  const name = useLocalName()
  const nav = useNavigate()
  const [q, setQ] = useState('')
  const hits = useQuery({
    queryKey: ['rep-member-search', q],
    queryFn: () => api<{ items: MemberHit[] }>(`/members?q=${encodeURIComponent(q)}&pageSize=10`),
    enabled: q.trim().length >= 2,
  })
  const groups: { title: string; items: { to: string; icon: React.ReactNode; title: string; text: string }[] }[] = [
    { title: t('rep.daily'), items: [
      { to: '/reports/cash-book', icon: <BankOutlined />, title: t('rep.cash'), text: t('rep.cashText') },
      { to: '/reports/day-book', icon: <BookOutlined />, title: t('reports.dayBook'), text: t('rep.dayBookText') },
      { to: '/reports/cash-bank', icon: <WalletOutlined />, title: t('rep.cashBank'), text: t('rep.cashBankText') },
      { to: '/reports/pigmy?p=today', icon: <TeamOutlined />, title: t('rep.pigmy'), text: t('rep.pigmyText') },
    ] },
    { title: t('rep.monthly'), items: [
      { to: '/reports/receipts-payments', icon: <SwapOutlined />, title: t('rep.rp'), text: t('rep.rpText') },
      { to: '/reports/loan-dcb', icon: <SolutionOutlined />, title: t('rep.dcb'), text: t('rep.dcbText') },
      { to: '/reports/cash-book?p=thisMonth', icon: <BankOutlined />, title: t('rep.cashMonth'), text: t('rep.cashMonthText') },
      { to: '/reports/bank-book', icon: <BankOutlined />, title: t('rep.bankBook'), text: t('rep.bankBookText') },
      { to: '/reports/accounts', icon: <UnorderedListOutlined />, title: t('rep.accountsRep'), text: t('rep.accountsText') },
    ] },
    { title: t('rep.annual'), items: [
      { to: '/reports/balance-sheet', icon: <ReconciliationOutlined />, title: t('rep.bs'), text: t('rep.bsText') },
      { to: '/reports/profit-loss', icon: <FundOutlined />, title: t('rep.pl'), text: t('rep.plText') },
      { to: '/reports/receipts-payments?p=thisYear', icon: <SwapOutlined />, title: t('rep.rpYear'), text: t('rep.rpYearText') },
      { to: '/reports/trial-balance', icon: <TableOutlined />, title: t('reports.trialBalance'), text: t('rep.tbText') },
    ] },
  ]
  return (
    <div className="page page-wide">
      <h1 className="page-title">{t('rep.title')}</h1>
      {groups.map(g => (
        <section key={g.title} className="frame-home-group">
          <h2>{g.title}</h2>
          <div className="frame-cards">
            {g.items.map(i => (
              <Link key={i.to} to={i.to} className="frame-card">
                <span className="frame-card-icon">{i.icon}</span>
                <span><strong>{i.title}</strong><span className="muted">{i.text}</span></span>
              </Link>
            ))}
          </div>
        </section>
      ))}
      <section className="frame-home-group">
        <h2>{t('rep.memberGroup')}</h2>
        <div className="frame-cards">
          <div className="frame-card rep-card-form">
            <span className="frame-card-icon"><UserOutlined /></span>
            <span><strong>{t('rep.statement')}</strong><span className="muted small">{t('rep.statementText')}</span>
              <Select showSearch filterOption={false} placeholder={t('rep.findMember')} style={{ width: '100%', marginTop: 8 }}
                onSearch={setQ} notFoundContent={q.trim().length >= 2 ? undefined : null} loading={hits.isFetching}
                onChange={(v: number) => nav(`/members/${v}/statement`)}
                options={(hits.data?.items ?? []).map(m => ({ value: m.id, label: `${name(m.nameEn, m.nameKn)} · ${m.memberNo}` }))}
                suffixIcon={<FileTextOutlined />} />
            </span>
          </div>
        </div>
      </section>
    </div>
  )
}

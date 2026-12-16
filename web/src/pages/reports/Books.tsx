import { useQuery } from '@tanstack/react-query'
import { Empty, Segmented, Select } from 'antd'
import dayjs from 'dayjs'
import { Fragment, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { AccountsReport, AccountsRow, CashBankPosition, Ledger, MoneyRow } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'
import { useReportParams } from './period'
import { Amt, ReportFrame, Signed } from './ReportFrame'

const money = (v: string | number) => `₹ ${Number(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`

/** A balance with Dr or Cr after it, the way ledgers are read. */
function DrCr({ v, strong }: { v: string | number; strong?: boolean }) {
  const { t } = useTranslation()
  const x = Number(v)
  if (!x) return <span className="num muted">—</span>
  return <span className="num" style={strong ? { fontWeight: 600 } : undefined}>
    {Math.abs(x).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} {x > 0 ? t('rep.dr') : t('rep.cr')}
  </span>
}

// ---------------------------------------------------------------------------
// Accounts report
// ---------------------------------------------------------------------------

export function AccountsReportPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('thisMonth')
  const [which, setWhich] = useState<'ALL' | 'BS' | 'PL'>('ALL')
  const q = useQuery({
    queryKey: ['rep-accounts', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<AccountsReport>(`/reports/accounts?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const r = q.data
  const rows = (r?.rows ?? []).filter(x => which === 'ALL' || x.statement === which)
  const groups = [...new Set(rows.map(x => x.groupCode))]
  const total = (xs: AccountsRow[], k: 'debit' | 'credit') => xs.reduce((s, x) => s + Number(x[k]), 0)
  return (
    <ReportFrame title={t('rep.accountsRep')} params={params} mode="period" loading={q.isLoading} error={q.error}>
      {r && (
        <>
          <Segmented className="no-print wrap-segmented" style={{ marginBottom: 12 }} value={which} onChange={v => setWhich(v as typeof which)}
            options={[{ value: 'ALL', label: t('rep.allHeads') }, { value: 'BS', label: t('rep.bsHeads') }, { value: 'PL', label: t('rep.plHeads') }]} />
          {rows.length === 0 ? <Empty description={t('rep.noEntries')} /> : (
            <div className="table-scroll">
              <table className="report-table">
                <thead><tr>
                  <th>{t('rep.head')}</th><th className="r wide-only">{t('rep.opening')}</th><th className="r">{t('common.debit')}</th>
                  <th className="r">{t('common.credit')}</th><th className="r">{t('rep.closing')}</th>
                </tr></thead>
                <tbody>
                  {groups.map(g => {
                    const xs = rows.filter(x => x.groupCode === g)
                    return (
                      <Fragment key={g}>
                        <tr className="rt-section"><td colSpan={5}>{name(xs[0].groupNameEn, xs[0].groupNameKn)}</td></tr>
                        {xs.map(x => (
                          <tr key={x.glCode}>
                            <td><Link to={`/books/ledger/${x.glCode}`}>{name(x.nameEn, x.nameKn)}</Link> <span className="muted small num">{x.glCode}</span></td>
                            <td className="r wide-only"><DrCr v={x.opening} /></td>
                            <td className="r"><Amt v={x.debit} /></td>
                            <td className="r"><Amt v={x.credit} /></td>
                            <td className="r"><DrCr v={x.closing} /></td>
                          </tr>
                        ))}
                      </Fragment>
                    )
                  })}
                  <tr className="rt-grand"><td>{t('common.total')}</td><td className="wide-only" /><td className="r"><Amt v={total(rows, 'debit')} strong /></td>
                    <td className="r"><Amt v={total(rows, 'credit')} strong /></td><td /></tr>
                </tbody>
              </table>
            </div>
          )}
          <p className="muted small">{t('rep.accountsNote')}</p>
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------
// Cash and bank position
// ---------------------------------------------------------------------------

export function CashBankPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('today')
  const q = useQuery({
    queryKey: ['rep-cashbank', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<CashBankPosition>(`/reports/cash-bank?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const r = q.data
  const qs = `p=custom&from=${params.fromIso}&to=${params.toIso}${params.all ? '&all=1' : ''}`
  const block = (title: string, rows: MoneyRow[], bank: boolean) => {
    const sum = (k: 'opening' | 'in' | 'out' | 'closing') => rows.reduce((s, x) => s + Number(x[k]), 0)
    return (
      <Fragment key={title}>
        <tr className="rt-section"><td colSpan={5}>{title}</td></tr>
        {rows.map(x => (
          <tr key={x.glCode}>
            <td>{bank ? <Link to={`/reports/bank-book?bank=${x.glCode}&${qs}`}>{name(x.nameEn, x.nameKn)}</Link>
              : <Link to={`/reports/cash-book?${qs}`}>{name(x.nameEn, x.nameKn)}</Link>}</td>
            <td className="r wide-only"><Amt v={x.opening} /></td><td className="r"><Amt v={x.in} /></td><td className="r"><Amt v={x.out} /></td>
            <td className="r"><Amt v={x.closing} strong /></td>
          </tr>
        ))}
        <tr className="rt-total"><td>{t('rep.subtotal')}</td><td className="r wide-only"><Amt v={sum('opening')} /></td><td className="r"><Amt v={sum('in')} /></td>
          <td className="r"><Amt v={sum('out')} /></td><td className="r"><Amt v={sum('closing')} strong /></td></tr>
      </Fragment>
    )
  }
  return (
    <ReportFrame title={t('rep.cashBank')} params={params} mode="period" loading={q.isLoading} error={q.error}>
      {r && (
        <>
          <div className="report-kpis">
            <div><span>{t('rep.cashHeld')}</span><strong className="num">{money(r.cashClosing)}</strong></div>
            <div><span>{t('rep.bankHeld')}</span><strong className="num">{money(r.bankClosing)}</strong></div>
            <div className="good"><span>{t('rep.totalHeld')}</span><strong className="num">{money(r.totalClosing)}</strong></div>
          </div>
          <div className="table-scroll">
            <table className="report-table">
              <thead><tr><th>{t('rep.particulars')}</th><th className="r wide-only">{t('rep.opening')}</th><th className="r">{t('rep.moneyIn')}</th>
                <th className="r">{t('rep.moneyOut')}</th><th className="r">{t('rep.closing')}</th></tr></thead>
              <tbody>
                {block(t('rep.cashGroup'), r.rows.filter(x => x.isCash), false)}
                {block(t('rep.bankGroup'), r.rows.filter(x => !x.isCash), true)}
                <tr className="rt-grand"><td>{t('common.total')}</td><td className="wide-only" /><td /><td /><td className="r"><Amt v={r.totalClosing} strong /></td></tr>
              </tbody>
            </table>
          </div>
          <p className="muted small">{t('rep.cashBankNote')}</p>
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------
// Bank book
// ---------------------------------------------------------------------------

export function BankBookPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('thisMonth')
  const [search, setSearch] = useSearchParams()
  const banks = useQuery({
    queryKey: ['rep-cashbank', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<CashBankPosition>(`/reports/cash-bank?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const list = (banks.data?.rows ?? []).filter(x => !x.isCash)
  const code = search.get('bank') ?? list[0]?.glCode
  const bank = list.find(x => x.glCode === code)
  const ledger = useQuery({
    queryKey: ['rep-bankbook', branch?.id, code, params.fromIso, params.toIso, params.all],
    queryFn: () => api<Ledger>(`/heads/${code}/ledger?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso && !!code,
  })
  const l = ledger.data
  const event = (c: string) => t(`events.${c}`, { defaultValue: c })
  const pick = (v: string) => { const next = new URLSearchParams(search); next.set('bank', v); setSearch(next, { replace: true }) }
  return (
    <ReportFrame title={t('rep.bankBook')} params={params} mode="period" loading={banks.isLoading || ledger.isLoading} error={banks.error ?? ledger.error}
      subtitle={bank ? name(bank.nameEn, bank.nameKn) : undefined}>
      {list.length === 0 ? <Empty description={t('rep.noBanks')} /> : (
        <>
          <Select className="no-print" style={{ minWidth: 260, marginBottom: 12 }} value={code} onChange={pick} aria-label={t('rep.bank')}
            options={list.map(x => ({ value: x.glCode, label: name(x.nameEn, x.nameKn) }))} />
          {l && (
            <>
              <div className="report-kpis">
                <div><span>{t('rep.opening')}</span><strong className="num">{money(l.opening)}</strong></div>
                <div className="good"><span>{t('rep.paidIntoBank')}</span><strong className="num">{money(l.totalDebit)}</strong></div>
                <div className="bad"><span>{t('rep.drawnFromBank')}</span><strong className="num">{money(l.totalCredit)}</strong></div>
                <div><span>{t('rep.closing')}</span><strong className="num">{money(l.closing)}</strong></div>
              </div>
              <div className="table-scroll">
                <table className="report-table">
                  <thead><tr><th>{t('rep.date')}</th><th>{t('rep.particulars')}</th><th className="r wide-only">{t('rep.paidIntoBank')}</th>
                    <th className="r wide-only">{t('rep.drawnFromBank')}</th><th className="r narrow-only">{t('rep.amount')}</th><th className="r">{t('rep.balance')}</th></tr></thead>
                  <tbody>
                    <tr className="rt-head"><td className="num">{dayjs(l.from).format('DD-MM-YY')}</td><td>{t('rep.openingBalance')}</td><td className="wide-only" /><td className="wide-only" /><td className="narrow-only" /><td className="r"><Amt v={l.opening} /></td></tr>
                    {l.lines.map(x => (
                      <tr key={`${x.voucherId}-${x.balance}`}>
                        <td className="num">{dayjs(x.businessDate).format('DD-MM-YY')}</td>
                        <td>{event(x.eventCode)} <Link className="muted small num" to={`/books/vouchers/${x.voucherId}`}>{x.voucherNo.split('/').pop()}</Link>
                          {(x.narration || x.party) && <div className="muted small">{x.party ?? x.narration}</div>}</td>
                        <td className="r wide-only">{Number(x.debit) ? <Amt v={x.debit} /> : ''}</td>
                        <td className="r wide-only">{Number(x.credit) ? <Amt v={x.credit} /> : ''}</td>
                        <td className="r narrow-only"><Signed v={Number(x.debit) - Number(x.credit)} /></td>
                        <td className="r"><Amt v={x.balance} /></td>
                      </tr>
                    ))}
                    {l.lines.length === 0 && <tr><td /><td className="muted" colSpan={4}>{t('rep.noEntries')}</td></tr>}
                    <tr className="rt-total"><td className="num">{dayjs(l.to).format('DD-MM-YY')}</td><td>{t('rep.closingBalance')}</td>
                      <td className="r wide-only"><Amt v={l.totalDebit} /></td><td className="r wide-only"><Amt v={l.totalCredit} /></td><td className="narrow-only" /><td className="r"><Amt v={l.closing} strong /></td></tr>
                  </tbody>
                </table>
              </div>
              {l.truncated && <p className="muted small">{t('rep.truncated')}</p>}
            </>
          )}
        </>
      )}
    </ReportFrame>
  )
}

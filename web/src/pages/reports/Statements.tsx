import { useQuery } from '@tanstack/react-query'
import { Alert, Switch } from 'antd'
import dayjs from 'dayjs'
import { Fragment, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { BalanceSheet, HeadAmount, ProfitLoss, ReceiptsPayments, StatementLine } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'
import { fyLabel, useReportParams } from './period'
import { Amt, ReportFrame } from './ReportFrame'

interface Section { title: string; lines: StatementLine[]; total: string; prevTotal: string; totalLabel: string }

/** Particulars with this period and the one to compare; each statement line with its ledger heads under it. */
function StatementTable({ sections, cur, prev, heads, footer }: { sections: Section[]; cur: string; prev: string; heads: boolean; footer?: React.ReactNode }) {
  const name = useLocalName()
  const { t } = useTranslation()
  const head = (h: HeadAmount) => h.glCode.startsWith('PL-') ? name(h.nameEn, h.nameKn)
    : <Link to={`/books/ledger/${h.glCode}`}>{name(h.nameEn, h.nameKn)}</Link>
  return (
    <div className="table-scroll">
      <table className="report-table">
        <thead><tr><th>{t('rep.particulars')}</th><th className="r">{cur}</th><th className="r">{prev}</th></tr></thead>
        <tbody>
          {sections.map(s => (
            <Fragment key={s.title}>
              <tr className="rt-section"><td colSpan={3}>{s.title}</td></tr>
              {s.lines.filter(l => Number(l.amount) !== 0 || Number(l.previous) !== 0).map(l => (
                <Fragment key={l.code}>
                  <tr className="rt-line"><td>{name(l.nameEn, l.nameKn)}</td><td className="r"><Amt v={l.amount} /></td><td className="r"><Amt v={l.previous} /></td></tr>
                  {heads && l.heads.map(h => (
                    <tr key={h.glCode} className="rt-head"><td>{head(h)}</td><td className="r"><Amt v={h.amount} /></td><td className="r"><Amt v={h.previous} /></td></tr>
                  ))}
                </Fragment>
              ))}
              <tr className="rt-total"><td>{s.totalLabel}</td><td className="r"><Amt v={s.total} strong /></td><td className="r"><Amt v={s.prevTotal} strong /></td></tr>
            </Fragment>
          ))}
          {footer}
        </tbody>
      </table>
    </div>
  )
}

function HeadsSwitch({ value, onChange }: { value: boolean; onChange: (v: boolean) => void }) {
  const { t } = useTranslation()
  return <label className="report-switch no-print"><Switch size="small" checked={value} onChange={onChange} /> {t('rep.showHeads')}</label>
}

// ---------------------------------------------------------------------------

export function ProfitLossPage() {
  const { t } = useTranslation()
  const { branch } = useSession()
  const params = useReportParams('thisYear')
  const [heads, setHeads] = useState(true)
  const q = useQuery({
    queryKey: ['rep-pl', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<ProfitLoss>(`/reports/profit-loss?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const d = q.data
  const range = (a: string, b: string) => `${dayjs(a).format('DD-MM-YY')} – ${dayjs(b).format('DD-MM-YY')}`
  const profit = d && Number(d.netProfit) >= 0
  return (
    <ReportFrame title={t('rep.pl')} params={params} mode="period" loading={q.isLoading} error={q.error}>
      {d && (
        <>
          <div className="report-kpis">
            <div><span>{t('rep.income')}</span><strong className="num">₹ {Number(d.totalIncome).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
            <div><span>{t('rep.expenses')}</span><strong className="num">₹ {Number(d.totalExpenses).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
            <div className={profit ? 'good' : 'bad'}><span>{profit ? t('rep.netProfit') : t('rep.netLoss')}</span>
              <strong className="num">₹ {Math.abs(Number(d.netProfit)).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
          </div>
          <HeadsSwitch value={heads} onChange={setHeads} />
          <StatementTable heads={heads} cur={range(d.from, d.to)} prev={range(d.prevFrom, d.prevTo)}
            sections={[
              { title: t('rep.income'), lines: d.income, total: d.totalIncome, prevTotal: d.prevIncome, totalLabel: t('rep.totalIncome') },
              { title: t('rep.expenses'), lines: d.expenses, total: d.totalExpenses, prevTotal: d.prevExpenses, totalLabel: t('rep.totalExpenses') },
            ]}
            footer={<tr className="rt-grand"><td>{t('rep.netProfitLoss')}</td><td className="r"><Amt v={d.netProfit} strong /></td><td className="r"><Amt v={d.prevNetProfit} strong /></td></tr>} />
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------

export function BalanceSheetPage() {
  const { t } = useTranslation()
  const { branch } = useSession()
  const params = useReportParams('thisYear')
  const [heads, setHeads] = useState(true)
  const q = useQuery({
    queryKey: ['rep-bs', branch?.id, params.asOfIso, params.all],
    queryFn: () => api<BalanceSheet>(`/reports/balance-sheet?asOf=${params.asOfIso}&allBranches=${params.all}`),
    enabled: !!params.asOfIso,
  })
  const d = q.data
  const balanced = d && d.totalLiabilities === d.totalAssets
  return (
    <ReportFrame title={t('rep.bs')} params={params} mode="asOf" loading={q.isLoading} error={q.error}
      subtitle={params.asOf ? t('rep.fy', { fy: fyLabel(params.asOf) }) : undefined}>
      {d && (
        <>
          <Alert className="no-print" style={{ marginBottom: 12 }} type={balanced ? 'success' : 'error'} showIcon
            title={balanced ? t('rep.bsBalanced') : t('rep.bsUnbalanced')} />
          <HeadsSwitch value={heads} onChange={setHeads} />
          <StatementTable heads={heads} cur={dayjs(d.asOf).format('DD-MM-YYYY')} prev={dayjs(d.prevAsOf).format('DD-MM-YYYY')}
            sections={[
              { title: t('rep.capLiab'), lines: d.capitalAndLiabilities, total: d.totalLiabilities, prevTotal: d.prevTotalLiabilities, totalLabel: t('rep.totalCapLiab') },
              { title: t('rep.assets'), lines: d.assets, total: d.totalAssets, prevTotal: d.prevTotalAssets, totalLabel: t('rep.totalAssets') },
            ]} />
          <p className="muted small">{t('rep.bsNote')}</p>
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------

/** Heads under their group, with a sub-total per group. */
function Grouped({ heads }: { heads: HeadAmount[] }) {
  const name = useLocalName()
  const groups = [...new Set(heads.map(h => h.groupCode))]
  return (
    <>
      {groups.map(g => {
        const hs = heads.filter(h => h.groupCode === g)
        return (
          <Fragment key={g}>
            {hs.length > 1 && <tr className="rt-line"><td>{name(hs[0].groupNameEn, hs[0].groupNameKn)}</td><td className="r"><Amt v={hs.reduce((s, h) => s + Number(h.amount), 0)} /></td></tr>}
            {hs.map(h => (
              <tr key={h.glCode} className={hs.length > 1 ? 'rt-head' : 'rt-line'}>
                <td><Link to={`/books/ledger/${h.glCode}`}>{name(h.nameEn, h.nameKn)}</Link></td><td className="r"><Amt v={h.amount} /></td>
              </tr>
            ))}
          </Fragment>
        )
      })}
    </>
  )
}

export function ReceiptsPaymentsPage() {
  const { t } = useTranslation()
  const { branch } = useSession()
  const params = useReportParams('thisMonth')
  const q = useQuery({
    queryKey: ['rep-rp', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<ReceiptsPayments>(`/reports/receipts-payments?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const d = q.data
  const side = Number(d?.openingTotal ?? 0) + Number(d?.receiptTotal ?? 0)
  return (
    <ReportFrame title={t('rep.rp')} params={params} mode="period" loading={q.isLoading} error={q.error}>
      {d && (
        <div className="rp-grid">
          <div className="table-scroll">
            <table className="report-table">
              <thead><tr><th>{t('rep.receiptsSide')}</th><th className="r">₹</th></tr></thead>
              <tbody>
                <tr className="rt-section"><td colSpan={2}>{t('rep.openingBal')}</td></tr>
                <Grouped heads={d.openingBalances} />
                {d.openingBalances.length === 0 && <tr className="rt-head"><td>{t('rep.nil')}</td><td className="r"><Amt v={0} /></td></tr>}
                <tr className="rt-section"><td colSpan={2}>{t('rep.receiptsDuring')}</td></tr>
                <Grouped heads={d.receipts} />
                <tr className="rt-total"><td>{t('rep.receiptsTotal')}</td><td className="r"><Amt v={d.receiptTotal} strong /></td></tr>
                <tr className="rt-grand"><td>{t('common.total')}</td><td className="r"><Amt v={side} strong /></td></tr>
              </tbody>
            </table>
          </div>
          <div className="table-scroll">
            <table className="report-table">
              <thead><tr><th>{t('rep.paymentsSide')}</th><th className="r">₹</th></tr></thead>
              <tbody>
                <tr className="rt-section"><td colSpan={2}>{t('rep.paymentsDuring')}</td></tr>
                <Grouped heads={d.payments} />
                <tr className="rt-total"><td>{t('rep.paymentsTotal')}</td><td className="r"><Amt v={d.paymentTotal} strong /></td></tr>
                <tr className="rt-section"><td colSpan={2}>{t('rep.closingBal')}</td></tr>
                <Grouped heads={d.closingBalances} />
                <tr className="rt-grand"><td>{t('common.total')}</td><td className="r"><Amt v={Number(d.paymentTotal) + Number(d.closingTotal)} strong /></td></tr>
              </tbody>
            </table>
          </div>
        </div>
      )}
    </ReportFrame>
  )
}

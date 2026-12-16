import { useQuery } from '@tanstack/react-query'
import { Alert, Switch } from 'antd'
import dayjs from 'dayjs'
import { Fragment, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { BalanceSheet, HeadAmount, ProfitLoss, ReceiptsPayments, StatementLine } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'
import { fyLabel, useReportParams } from './period'
import { Amt, ReportFrame } from './ReportFrame'

/** One row of one side of a statement. */
interface Row { kind: 'line' | 'head' | 'balance' | 'pad'; label: ReactNode; prev: number; cur: number }

const n = (v: string | number | null | undefined) => Number(v ?? 0)

/** A side's rows: each statement line, then (if wanted) its ledger heads indented under it. sign flips amounts for the other side. */
function sideRows(lines: StatementLine[], heads: boolean, name: (en?: string | null, kn?: string | null) => string, prefix: string, sign = 1): Row[] {
  const out: Row[] = []
  for (const l of lines) {
    const cur = sign * n(l.amount), prev = sign * n(l.previous)
    if (!cur && !prev) continue
    out.push({ kind: 'line', label: `${prefix}${name(l.nameEn, l.nameKn)}`, prev, cur })
    if (heads) for (const h of l.heads) {
      out.push({ kind: 'head', prev: sign * n(h.previous), cur: sign * n(h.amount),
        label: h.glCode.startsWith('PL-') ? name(h.nameEn, h.nameKn) : <Link to={`/books/ledger/${h.glCode}`}>{name(h.nameEn, h.nameKn)}</Link> })
    }
  }
  return out
}

const sum = (rows: Row[], k: 'prev' | 'cur') => rows.filter(r => r.kind !== 'head').reduce((s, r) => s + r[k], 0)

function Cells({ r }: { r: Row }) {
  if (r.kind === 'pad') return <><td /><td /><td /></>
  return <><td className="r"><Amt v={r.prev} /></td><td className={r.kind === 'head' ? 'ts-head' : undefined}>{r.label}</td><td className="r"><Amt v={r.cur} strong={r.kind === 'balance'} /></td></>
}

/**
 * The statement as auditors and general bodies read it in Karnataka: two sides next to each other,
 * each with last year, the particulars and this year, totals on the same line. On a narrow screen the sides stack.
 */
function TwoSided({ left, right, leftTitle, rightTitle, prevLabel, curLabel, totalLabel }: {
  left: Row[]; right: Row[]; leftTitle: string; rightTitle: string; prevLabel: string; curLabel: string; totalLabel: string
}) {
  const height = Math.max(left.length, right.length)
  const pad = (rows: Row[]) => [...rows, ...Array.from({ length: height - rows.length }, () => ({ kind: 'pad' as const, label: '', prev: 0, cur: 0 }))]
  const L = pad(left), R = pad(right)
  const total = (rows: Row[]) => <><td className="r"><Amt v={sum(rows, 'prev')} strong /></td><td>{totalLabel}</td><td className="r"><Amt v={sum(rows, 'cur')} strong /></td></>
  const head = (title: string) => <><th className="r">{prevLabel}</th><th>{title}</th><th className="r">{curLabel}</th></>
  const cls = (r: Row) => r.kind === 'line' ? 'rt-line' : r.kind === 'head' ? 'rt-head' : r.kind === 'balance' ? 'rt-total' : ''
  return (
    <>
      <div className="two-wide table-scroll">
        <table className="report-table two-sided">
          <colgroup><col className="ts-amt" /><col /><col className="ts-amt" /><col className="ts-gap" /><col className="ts-amt" /><col /><col className="ts-amt" /></colgroup>
          <thead><tr>{head(leftTitle)}<th className="ts-gap" />{head(rightTitle)}</tr></thead>
          <tbody>
            {L.map((l, i) => (
              <tr key={i} className="ts-row">
                <Cells r={l} /><td className="ts-gap" /><Cells r={R[i]} />
              </tr>
            ))}
            <tr className="rt-grand">{total(left)}<td className="ts-gap" />{total(right)}</tr>
          </tbody>
        </table>
      </div>
      <div className="two-narrow">
        {([[leftTitle, left], [rightTitle, right]] as const).map(([title, rows]) => (
          <div key={title} className="table-scroll" style={{ marginBottom: 12 }}>
            <table className="report-table">
              <thead><tr>{head(title)}</tr></thead>
              <tbody>
                {rows.map((r, i) => <tr key={i} className={cls(r)}><Cells r={r} /></tr>)}
                <tr className="rt-grand">{total(rows)}</tr>
              </tbody>
            </table>
          </div>
        ))}
      </div>
    </>
  )
}

function HeadsSwitch({ value, onChange }: { value: boolean; onChange: (v: boolean) => void }) {
  const { t } = useTranslation()
  return <label className="report-switch no-print"><Switch size="small" checked={value} onChange={onChange} /> {t('rep.showHeads')}</label>
}

// ---------------------------------------------------------------------------

export function ProfitLossPage() {
  const { t, i18n } = useTranslation()
  // "To" and "By" belong to the English form of the account; the Kannada form has no such words
  const [to, by] = i18n.language === 'kn' ? ['', ''] : [t('rep.to'), t('rep.by')]
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('thisYear')
  const [heads, setHeads] = useState(true)
  const q = useQuery({
    queryKey: ['rep-pl', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<ProfitLoss>(`/reports/profit-loss?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const d = q.data
  const profit = d && n(d.netProfit) >= 0
  let left: Row[] = [], right: Row[] = []
  if (d) {
    left = sideRows(d.expenses, heads, name, to)
    right = sideRows(d.income, heads, name, by)
    // The net profit balances the expenditure side; a net loss balances the income side
    const [cp, pp] = [n(d.netProfit), n(d.prevNetProfit)]
    if (cp > 0 || pp > 0) left.push({ kind: 'balance', label: `${to}${t('rep.netProfit')}`, cur: Math.max(cp, 0), prev: Math.max(pp, 0) })
    if (cp < 0 || pp < 0) right.push({ kind: 'balance', label: `${by}${t('rep.netLoss')}`, cur: Math.max(-cp, 0), prev: Math.max(-pp, 0) })
  }
  return (
    <ReportFrame title={t('rep.pl')} params={params} mode="period" landscape signatures loading={q.isLoading} error={q.error}
      subtitle={d ? t('rep.comparedWith', { from: dayjs(d.prevFrom).format('DD-MM-YYYY'), to: dayjs(d.prevTo).format('DD-MM-YYYY') }) : undefined}>
      {d && (
        <>
          <div className="report-kpis">
            <div><span>{t('rep.income')}</span><strong className="num">₹ {n(d.totalIncome).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
            <div><span>{t('rep.expenses')}</span><strong className="num">₹ {n(d.totalExpenses).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
            <div className={profit ? 'good' : 'bad'}><span>{profit ? t('rep.netProfit') : t('rep.netLoss')}</span>
              <strong className="num">₹ {Math.abs(n(d.netProfit)).toLocaleString('en-IN', { minimumFractionDigits: 2 })}</strong></div>
          </div>
          <HeadsSwitch value={heads} onChange={setHeads} />
          <TwoSided left={left} right={right} leftTitle={t('rep.expenditureSide')} rightTitle={t('rep.incomeSide')}
            prevLabel={t('rep.prevYear')} curLabel={t('rep.curYear')} totalLabel={t('common.total')} />
        </>
      )}
    </ReportFrame>
  )
}

// ---------------------------------------------------------------------------

export function BalanceSheetPage() {
  const { t } = useTranslation()
  const name = useLocalName()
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
  let left: Row[] = [], right: Row[] = []
  if (d) {
    // Profit stays with capital and liabilities; a loss is shown on the assets side, as the auditor expects
    const pl = d.capitalAndLiabilities.find(l => l.code === 'BS_CAP_PL')
    const others = d.capitalAndLiabilities.filter(l => l.code !== 'BS_CAP_PL')
    left = sideRows(others, heads, name, '')
    right = sideRows(d.assets, heads, name, '')
    if (pl) {
      const [c, p] = [n(pl.amount), n(pl.previous)]
      const plHeads = (sign: number): Row[] => heads ? pl.heads.map(h => ({ kind: 'head', label: name(h.nameEn, h.nameKn), cur: sign * n(h.amount), prev: sign * n(h.previous) })) : []
      if (c > 0 || p > 0) left.push({ kind: 'line', label: t('rep.plProfit'), cur: Math.max(c, 0), prev: Math.max(p, 0) }, ...(c > 0 ? plHeads(1) : []))
      if (c < 0 || p < 0) right.push({ kind: 'line', label: t('rep.plLoss'), cur: Math.max(-c, 0), prev: Math.max(-p, 0) }, ...(c < 0 ? plHeads(-1) : []))
    }
  }
  return (
    <ReportFrame title={t('rep.bs')} params={params} mode="asOf" landscape signatures loading={q.isLoading} error={q.error}
      subtitle={params.asOf ? t('rep.fy', { fy: fyLabel(params.asOf) }) : undefined}>
      {d && (
        <>
          <Alert className="no-print" style={{ marginBottom: 12 }} type={balanced ? 'success' : 'error'} showIcon
            title={balanced ? t('rep.bsBalanced') : t('rep.bsUnbalanced')} />
          <HeadsSwitch value={heads} onChange={setHeads} />
          <TwoSided left={left} right={right} leftTitle={t('rep.capLiab')} rightTitle={t('rep.assets')}
            prevLabel={dayjs(d.prevAsOf).format('DD-MM-YYYY')} curLabel={dayjs(d.asOf).format('DD-MM-YYYY')} totalLabel={t('common.total')} />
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
    <ReportFrame title={t('rep.rp')} params={params} mode="period" signatures loading={q.isLoading} error={q.error}>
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

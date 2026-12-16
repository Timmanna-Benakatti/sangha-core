import { useQuery } from '@tanstack/react-query'
import { Empty } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import type { PgSummary } from '../pigmy/types'
import { useReportParams } from './period'
import { Amt, ReportFrame } from './ReportFrame'

/** Agent-wise pigmy collection: what each agent collected and handed over in the period, and what is still with them. */
export function PigmyCollectionsPage() {
  const { t } = useTranslation()
  const { branch } = useSession()
  const params = useReportParams('thisMonth')
  const q = useQuery({
    queryKey: ['rep-pigmy', branch?.id, params.fromIso, params.toIso, params.all],
    queryFn: () => api<PgSummary>(`/reports/pigmy-collections?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}`),
    enabled: !!params.fromIso,
  })
  const r = q.data
  const qs = `p=custom&from=${params.fromIso}&to=${params.toIso}`
  return (
    <ReportFrame title={t('rep.pigmy')} params={params} mode="period" loading={q.isLoading} error={q.error} landscape>
      {r && (
        <>
          <div className="report-kpis">
            <div className="good"><span>{t('rep.pgCollected')}</span><strong className="num"><Amt v={r.collected} /></strong></div>
            <div><span>{t('rep.pgHanded')}</span><strong className="num"><Amt v={r.handedOver} /></strong></div>
            <div className={Number(r.heldNow) > 0 ? 'warn' : ''}><span>{t('rep.pgHeldNow')}</span><strong className="num"><Amt v={r.heldNow} /></strong></div>
          </div>
          {r.agents.length === 0 ? <Empty description={t('rep.pgNone')} /> : (
            <div className="table-scroll">
              <table className="report-table">
                <thead>
                  <tr>
                    <th>{t('pg.agent')}</th>
                    {r.allBranches && <th>{t('rep.branch')}</th>}
                    <th className="r wide-only">{t('rep.pgDays')}</th>
                    <th className="r wide-only">{t('rep.pgMembers')}</th>
                    <th className="r">{t('rep.pgCollected')}</th>
                    <th className="r">{t('rep.pgHanded')}</th>
                    <th className="r wide-only">{t('rep.pgShortExcess')}</th>
                    <th className="r">{t('rep.pgHeldNow')}</th>
                  </tr>
                </thead>
                <tbody>
                  {r.agents.map(a => (
                    <tr key={a.agentId}>
                      <td><Link to={`/pigmy?agent=${a.agentId}`}>{a.agentName}</Link>{a.area && <div className="muted small">{a.area}</div>}</td>
                      {r.allBranches && <td>{a.branchCode}</td>}
                      <td className="r wide-only num">{a.daysWorked}</td>
                      <td className="r wide-only num">{a.accounts}<div className="muted small">{t('pg.collections', { count: a.collections })}</div></td>
                      <td className="r"><Amt v={a.collected} strong /></td>
                      <td className="r"><Amt v={a.handedOver} /></td>
                      <td className="r wide-only">
                        {Number(a.short) > 0 && <div className="debit num">− <Amt v={a.short} /></div>}
                        {Number(a.excess) > 0 && <div className="credit num">+ <Amt v={a.excess} /></div>}
                        {Number(a.short) === 0 && Number(a.excess) === 0 && <span className="muted">—</span>}
                      </td>
                      <td className="r"><Amt v={a.heldNow} /></td>
                    </tr>
                  ))}
                  <tr className="rt-grand">
                    <td colSpan={r.allBranches ? 2 : 1}>{t('common.total')}</td>
                    <td className="wide-only" /><td className="wide-only" />
                    <td className="r"><Amt v={r.collected} strong /></td>
                    <td className="r"><Amt v={r.handedOver} strong /></td>
                    <td className="r wide-only">
                      {Number(r.short) > 0 && <div className="debit num">− <Amt v={r.short} /></div>}
                      {Number(r.excess) > 0 && <div className="credit num">+ <Amt v={r.excess} /></div>}
                    </td>
                    <td className="r"><Amt v={r.heldNow} strong /></td>
                  </tr>
                </tbody>
              </table>
            </div>
          )}
          {r.days.length > 1 && (
            <>
              <h3 className="report-subhead">{t('rep.pgByDay')}</h3>
              <div className="table-scroll">
                <table className="report-table">
                  <thead><tr><th>{t('rep.date')}</th><th className="r">{t('rep.pgCount')}</th><th className="r">{t('rep.pgCollected')}</th></tr></thead>
                  <tbody>
                    {r.days.map(d => (
                      <tr key={d.day}>
                        <td><Link to={`/reports/day-book?date=${d.day}`}>{dayjs(d.day).format('DD-MM-YYYY')}</Link></td>
                        <td className="r num">{d.collections}</td>
                        <td className="r"><Amt v={d.collected} /></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          )}
          <p className="muted small">{t('rep.pgNote')} <Link to={`/reports/cash-book?${qs}`}>{t('rep.cash')}</Link></p>
        </>
      )}
    </ReportFrame>
  )
}

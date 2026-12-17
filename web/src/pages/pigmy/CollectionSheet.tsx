import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, InputNumber, Select, Skeleton } from 'antd'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import type { PgAgent, PgRoute } from './types'
import { PigmySectionTabs } from './sections'

/** A clerk enters an agent's day from the agent's book: one line per member, posted together. */
export default function CollectionSheet() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const nav = useNavigate()
  const [params, setParams] = useSearchParams()
  const agents = useQuery({ queryKey: ['pg-agents'], queryFn: () => api<PgAgent[]>('/pigmy/agents') })
  const active = (agents.data ?? []).filter(a => a.isActive)
  const agentId = params.get('agent') ? Number(params.get('agent')) : active.length === 1 ? active[0].id : null
  const route = useQuery({ queryKey: ['pg-route', agentId], queryFn: () => api<PgRoute>(`/pigmy/route?agentId=${agentId}`), enabled: !!agentId })
  const [amounts, setAmounts] = useState<Record<string, number | null>>({})
  const [key, setKey] = useState(() => newKey('pgsheet'))
  const rows = useMemo(() => (route.data?.items ?? []).filter(i => !i.matured), [route.data])
  const lines = Object.entries(amounts).filter(([, v]) => v && v > 0).map(([accountNo, v]) => ({ accountNo, amount: v }))
  const total = lines.reduce((s, l) => s + (l.amount ?? 0), 0)
  const post = useMutation({
    mutationFn: () => api<{ voucherNo: string; count: number; total: string }>('/pigmy/sheet', { body: { agentId, lines, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('pg.sheetPosted', { count: r.count, total: formatMoney(r.total), no: r.voucherNo }))
      setAmounts({}); setKey(newKey('pgsheet'))
      void qc.invalidateQueries({ queryKey: ['pg-route'] }); void qc.invalidateQueries({ queryKey: ['pg-agents'] })
    },
    onError: e => message.error(errorText(e)),
  })
  if (agents.isLoading) return <div className="page"><Skeleton active /></div>

  return (
    <div className="page page-wide">
      <PigmySectionTabs />
      <h1 className="page-title">{t('pg.sheetTitle')}</h1>
      <p className="muted" style={{ marginTop: -6 }}>{t('pg.sheetIntro')}</p>
      <div className="fd-filters">
        <Select style={{ minWidth: 260 }} placeholder={t('pg.pickAgent')} value={agentId ?? undefined}
          onChange={v => { setAmounts({}); setParams({ agent: String(v) }, { replace: true }) }}
          options={active.map(a => ({ value: a.id, label: `${a.fullName}${a.area ? ` · ${a.area}` : ''}` }))} />
        {agentId && route.data && <Button onClick={() => nav(`/pigmy/agents/${agentId}/day?date=${route.data!.day}`)}>{t('pg.daySheet')}</Button>}
      </div>
      {route.isError && <Alert type="error" showIcon title={errorText(route.error)} />}
      {agentId && route.data && (rows.length === 0 ? <Empty description={t('pg.nobody')} /> : (
        <Card styles={{ body: { padding: 0 } }}>
          <div className="table-scroll">
            <table className="report-table sheet-table">
              <thead><tr><th>{t('rd.member')}</th><th className="r">{t('pg.daily')}</th><th className="r">{t('pg.today')}</th><th className="r">{t('pg.amountNow')}</th></tr></thead>
              <tbody>
                {rows.map(i => (
                  <tr key={i.accountNo}>
                    <td>{name(i.memberName, i.memberNameKn)}<div className="muted small num">{i.accountNo}</div></td>
                    <td className="r num">₹ {formatMoney(i.dailyAmount)}</td>
                    <td className="r num">{Number(i.todayAmount) > 0 ? `₹ ${formatMoney(i.todayAmount)}` : '—'}</td>
                    <td className="r">
                      <InputNumber min={0} precision={2} value={amounts[i.accountNo] ?? null} placeholder={formatMoney(i.dailyAmount)} style={{ width: 120 }}
                        onChange={v => setAmounts(a => ({ ...a, [i.accountNo]: v }))}
                        onKeyDown={e => { if (e.key === 'Enter' && amounts[i.accountNo] == null) setAmounts(a => ({ ...a, [i.accountNo]: Number(i.dailyAmount) })) }} />
                    </td>
                  </tr>
                ))}
                <tr className="rt-grand"><td>{t('pg.sheetTotal', { count: lines.length })}</td><td /><td /><td className="r num">₹ {formatMoney(String(total))}</td></tr>
              </tbody>
            </table>
          </div>
        </Card>
      ))}
      {agentId && rows.length > 0 && (
        <div className="sheet-actions">
          <Button onClick={() => setAmounts(Object.fromEntries(rows.filter(i => Number(i.todayAmount) === 0).map(i => [i.accountNo, Number(i.dailyAmount)])))}>{t('pg.fillDaily')}</Button>
          <Button type="primary" size="large" disabled={lines.length === 0} loading={post.isPending} onClick={() => post.mutate()}>
            {t('pg.postSheet', { total: formatMoney(String(total)) })}
          </Button>
        </div>
      )}
    </div>
  )
}

import { CheckCircleFilled, PhoneOutlined, PrinterOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Drawer, Empty, Input, InputNumber, Segmented, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import type { PgRoute, PgRouteItem } from './types'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** The agent's phone screen: their members, what each has given today, and one tap to collect. */
export default function AgentCollect() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const route = useQuery({ queryKey: ['pg-route'], queryFn: () => api<PgRoute>('/pigmy/route'), refetchOnWindowFocus: true })
  const [q, setQ] = useState('')
  const [show, setShow] = useState<'TODO' | 'DONE' | 'ALL'>('TODO')
  const [open, setOpen] = useState<PgRouteItem | null>(null)
  const r = route.data
  const items = useMemo(() => (r?.items ?? [])
    .filter(i => show === 'ALL' || (show === 'DONE' ? Number(i.todayAmount) > 0 : Number(i.todayAmount) === 0 && !i.matured))
    .filter(i => !q || `${i.memberName} ${i.memberNameKn ?? ''} ${i.memberNo} ${i.accountNo}`.toLowerCase().includes(q.toLowerCase())), [r, q, show])
  if (route.isLoading) return <div className="page"><Skeleton active /></div>
  if (route.isError || !r) return <div className="page"><Alert type="error" showIcon title={errorText(route.error)} /></div>
  const done = r.items.filter(i => Number(i.todayAmount) > 0).length

  return (
    <div className="page agent-page">
      <div className="agent-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('pg.myTitle')}</h1>
          <div className="muted small">{r.agentName}{r.area ? ` · ${r.area}` : ''} · {dayjs(r.day).format('DD-MM-YYYY')}</div>
        </div>
        <Button icon={<PrinterOutlined />} onClick={() => nav(`/pigmy/agents/${r.agentId}/day?date=${r.day}`)}>{t('pg.daySheet')}</Button>
      </div>
      <div className="report-kpis">
        <div className="good"><span>{t('pg.collectedToday')}</span><strong className="num">{rs(r.todayTotal)}</strong></div>
        <div><span>{t('pg.membersDone')}</span><strong className="num">{done} / {r.items.length}</strong></div>
        <div><span>{t('pg.cashWithYou')}</span><strong className="num">{rs(r.cashHeld)}</strong></div>
      </div>
      <Input.Search allowClear placeholder={t('pg.findMember')} size="large" onChange={e => setQ(e.target.value)} style={{ marginBottom: 8 }} />
      <Segmented block value={show} onChange={v => setShow(v as typeof show)} style={{ marginBottom: 10 }}
        options={[{ value: 'TODO', label: t('pg.toVisit') }, { value: 'DONE', label: t('pg.done') }, { value: 'ALL', label: t('pg.everyone') }]} />
      {items.length === 0 && <Empty description={show === 'TODO' ? t('pg.allDone') : t('pg.nobody')} />}
      <div className="agent-list">
        {items.map(i => {
          const given = Number(i.todayAmount) > 0
          return (
            <button key={i.accountNo} type="button" className={`agent-row${given ? ' given' : ''}`} disabled={i.matured} onClick={() => setOpen(i)}>
              <span className="agent-row-main">
                <strong>{name(i.memberName, i.memberNameKn)}</strong>
                <span className="muted small num">{i.accountNo} · {t('pg.balanceShort', { amount: formatMoney(i.balance) })}</span>
                {i.matured && <span className="small" style={{ color: '#B26B00' }}>{t('pg.maturedOffice')}</span>}
              </span>
              <span className="agent-row-amt">
                {given ? <><CheckCircleFilled /> <span className="num">{rs(i.todayAmount)}</span></> : <span className="num">{rs(i.dailyAmount)}</span>}
              </span>
            </button>
          )
        })}
      </div>
      {open && <CollectSheet item={open} onClose={() => setOpen(null)} />}
    </div>
  )
}

function CollectSheet({ item, onClose }: { item: PgRouteItem; onClose: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const daily = Number(item.dailyAmount)
  const [amount, setAmount] = useState<number | null>(daily)
  const [key] = useState(() => newKey('pgcol'))
  const given = Number(item.todayAmount)
  const go = useMutation({
    mutationFn: () => api<{ balance: string; todayTotal: string }>('/pigmy/collect', { body: { accountNo: item.accountNo, amount: String(amount), idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('pg.collectedOk', { balance: formatMoney(r.balance) }))
      void qc.invalidateQueries({ queryKey: ['pg-route'] })
      onClose()
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Drawer open placement="bottom" height="auto" onClose={onClose} title={name(item.memberName, item.memberNameKn)} className="collect-drawer">
      <p className="muted" style={{ marginTop: 0 }}>
        <span className="num">{item.accountNo}</span> · {t('pg.balanceShort', { amount: formatMoney(item.balance) })}
        {item.phone && <> · <a href={`tel:${item.phone}`}><PhoneOutlined /> {item.phone}</a></>}
      </p>
      {given > 0 && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('pg.alreadyToday', { amount: formatMoney(item.todayAmount) })} />}
      <div className="collect-quick">
        {[1, 2, 7].map(k => <Button key={k} size="large" onClick={() => setAmount(daily * k)}>{k === 1 ? t('pg.oneDay') : t('pg.nDays', { count: k })}<div className="small num">₹ {daily * k}</div></Button>)}
      </div>
      <InputNumber size="large" min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%', margin: '12px 0' }} inputMode="decimal" />
      <Button type="primary" size="large" block disabled={!amount} loading={go.isPending} onClick={() => go.mutate()}>
        {t('pg.collectAmount', { amount: formatMoney(String(amount ?? 0)) })}
      </Button>
    </Drawer>
  )
}

import { CheckCircleFilled, ClockCircleOutlined, CloudSyncOutlined, DeleteOutlined, PhoneOutlined, PrinterOutlined, WhatsAppOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Drawer, Empty, Input, InputNumber, Segmented, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { isRetryable, loadRoute, routeCacheKey, saveRoute, useCollectionQueue, whatsappLink } from './offline'
import type { PgRoute, PgRouteItem } from './types'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** The agent's phone screen: their members, what each has given today, and one tap to collect. */
export default function AgentCollect() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { modal } = App.useApp()
  const { auth } = useSession()
  const sangha = auth?.sangha.code ?? ''
  const userId = auth?.user.id ?? 0
  const cacheKey = routeCacheKey(sangha, userId)
  // The list as last seen stays on the phone, so it still opens without a signal
  const route = useQuery({
    queryKey: ['pg-route'], refetchOnWindowFocus: true, retry: 1,
    queryFn: async () => { const r = await api<PgRoute>('/pigmy/route'); saveRoute(cacheKey, r); return r },
    initialData: () => loadRoute(cacheKey), initialDataUpdatedAt: 0,
  })
  const queue = useCollectionQueue(sangha, userId)
  const pendingOf = useMemo(() => {
    const m = new Map<string, number>()
    for (const c of queue.waiting) m.set(c.accountNo, (m.get(c.accountNo) ?? 0) + c.amount)
    return m
  }, [queue.waiting])
  const [q, setQ] = useState('')
  const [show, setShow] = useState<'TODO' | 'DONE' | 'ALL'>('TODO')
  const [open, setOpen] = useState<PgRouteItem | null>(null)
  const r = route.data
  const items = useMemo(() => (r?.items ?? [])
    .map(i => ({ ...i, pending: pendingOf.get(i.accountNo) ?? 0 }))
    .filter(i => show === 'ALL' || (show === 'DONE' ? Number(i.todayAmount) + i.pending > 0 : Number(i.todayAmount) + i.pending === 0 && !i.matured))
    .filter(i => !q || `${i.memberName} ${i.memberNameKn ?? ''} ${i.memberNo} ${i.accountNo}`.toLowerCase().includes(q.toLowerCase())), [r, q, show, pendingOf])
  if (route.isLoading && !r) return <div className="page"><Skeleton active /></div>
  if (!r) return <div className="page"><Alert type="error" showIcon title={errorText(route.error)} /></div>
  const done = r.items.filter(i => Number(i.todayAmount) > 0 || pendingOf.has(i.accountNo)).length
  const stale = route.isError || dayjs(r.day).isBefore(dayjs(), 'day')

  return (
    <div className="page agent-page">
      <div className="agent-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('pg.myTitle')}</h1>
          <div className="muted small">{r.agentName}{r.area ? ` · ${r.area}` : ''} · {dayjs(r.day).format('DD-MM-YYYY')}</div>
        </div>
        <Button icon={<PrinterOutlined />} onClick={() => nav(`/pigmy/agents/${r.agentId}/day?date=${r.day}`)}>{t('pg.daySheet')}</Button>
      </div>
      {!queue.online && <Alert type="warning" showIcon className="agent-offline" title={t('pg.off.noSignal')} description={t('pg.off.noSignalText')} />}
      {queue.online && stale && route.isError && <Alert type="warning" showIcon className="agent-offline" title={t('pg.off.oldList')} />}
      {queue.waiting.length > 0 && (
        <Alert type="info" showIcon icon={<ClockCircleOutlined />} className="agent-offline"
          title={t('pg.off.waiting', { count: queue.waiting.length, amount: formatMoney(queue.waitingTotal.toFixed(2)) })}
          action={queue.online && <Button size="small" icon={<CloudSyncOutlined />} loading={queue.sending} onClick={() => void queue.flush()}>{t('pg.off.sendNow')}</Button>} />
      )}
      {queue.refused.map(c => (
        <Alert key={c.key} type="error" showIcon className="agent-offline"
          title={t('pg.off.refused', { name: c.memberName, amount: formatMoney(c.amount.toFixed(2)), when: dayjs(c.takenAt).format('DD-MM HH:mm') })}
          description={<>{c.error} <div className="muted small">{t('pg.off.refusedHint')}</div></>}
          action={<Button size="small" icon={<DeleteOutlined />} onClick={() => modal.confirm({ title: t('pg.off.discardConfirm'), onOk: () => queue.discard(c.key) })}>{t('pg.off.discard')}</Button>} />
      ))}
      <div className="report-kpis">
        <div className="good"><span>{t('pg.collectedToday')}</span><strong className="num">{rs(Number(r.todayTotal) + queue.waitingTotal)}</strong></div>
        <div><span>{t('pg.membersDone')}</span><strong className="num">{done} / {r.items.length}</strong></div>
        <div><span>{t('pg.cashWithYou')}</span><strong className="num">{rs(Number(r.cashHeld) + queue.waitingTotal)}</strong></div>
      </div>
      <Input.Search allowClear placeholder={t('pg.findMember')} size="large" onChange={e => setQ(e.target.value)} style={{ marginBottom: 8 }} />
      <Segmented block value={show} onChange={v => setShow(v as typeof show)} style={{ marginBottom: 10 }}
        options={[{ value: 'TODO', label: t('pg.toVisit') }, { value: 'DONE', label: t('pg.done') }, { value: 'ALL', label: t('pg.everyone') }]} />
      {items.length === 0 && <Empty description={show === 'TODO' ? t('pg.allDone') : t('pg.nobody')} />}
      <div className="agent-list">
        {items.map(i => {
          const given = Number(i.todayAmount) + i.pending > 0
          return (
            <button key={i.accountNo} type="button" className={`agent-row${given ? ' given' : ''}`} disabled={i.matured} onClick={() => setOpen(i)}>
              <span className="agent-row-main">
                <strong>{name(i.memberName, i.memberNameKn)}</strong>
                <span className="muted small num">{i.accountNo} · {t('pg.balanceShort', { amount: formatMoney(i.balance) })}</span>
                {i.matured && <span className="small" style={{ color: '#B26B00' }}>{t('pg.maturedOffice')}</span>}
              </span>
              <span className="agent-row-amt">
                {given ? <>{i.pending > 0 ? <ClockCircleOutlined title={t('pg.off.notSent')} /> : <CheckCircleFilled />} <span className="num">{rs(Number(i.todayAmount) + i.pending)}</span></> : <span className="num">{rs(i.dailyAmount)}</span>}
              </span>
            </button>
          )
        })}
      </div>
      {open && <CollectSheet item={open} pending={pendingOf.get(open.accountNo) ?? 0} agentName={r.agentName} queue={queue} onClose={() => setOpen(null)} />}
    </div>
  )
}

type Done = { amount: number; balance: number | null; at: string; queued: boolean }

function CollectSheet({ item, pending, agentName, queue, onClose }: {
  item: PgRouteItem; pending: number; agentName: string; queue: ReturnType<typeof useCollectionQueue>; onClose: () => void
}) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { auth } = useSession()
  const daily = Number(item.dailyAmount)
  const [amount, setAmount] = useState<number | null>(daily)
  const [key] = useState(() => newKey('pgcol'))
  const [done, setDone] = useState<Done | null>(null)
  const given = Number(item.todayAmount) + pending
  const memberName = name(item.memberName, item.memberNameKn)
  const keep = () => {
    queue.add({ key, accountNo: item.accountNo, memberName, phone: item.phone, amount: amount ?? 0 })
    setDone({ amount: amount ?? 0, balance: null, at: new Date().toISOString(), queued: true })
  }
  const go = useMutation({
    mutationFn: () => api<{ balance: string; todayTotal: string }>('/pigmy/collect', { body: { accountNo: item.accountNo, amount: String(amount), idempotencyKey: key } }),
    onSuccess: r => {
      void qc.invalidateQueries({ queryKey: ['pg-route'] })
      setDone({ amount: amount ?? 0, balance: Number(r.balance), at: new Date().toISOString(), queued: false })
    },
    // No signal half-way: keep it on the phone with the same key, so it is never taken twice
    onError: e => isRetryable(e) ? keep() : message.error(errorText(e)),
  })
  const collect = () => queue.online ? go.mutate() : keep()

  if (done) {
    const sangha = auth ? name(auth.sangha.nameEn, auth.sangha.nameKn) : ''
    const text = [
      sangha,
      t('pg.wa.line1', { amount: formatMoney(done.amount.toFixed(2)), account: item.accountNo, when: dayjs(done.at).format('DD-MM-YYYY HH:mm') }),
      done.balance !== null ? t('pg.wa.balance', { amount: formatMoney(done.balance.toFixed(2)) }) : t('pg.wa.later'),
      t('pg.wa.agent', { name: agentName }),
    ].join('\n')
    const wa = whatsappLink(item.phone, text)
    return (
      <Drawer open placement="bottom" height="auto" onClose={onClose} title={memberName} className="collect-drawer">
        <div className="collect-done">
          {done.queued ? <ClockCircleOutlined className="collect-done-icon wait" /> : <CheckCircleFilled className="collect-done-icon" />}
          <strong className="num">{rs(done.amount)}</strong>
          <span className="muted">{done.queued ? t('pg.off.kept') : t('pg.collectedOk', { balance: formatMoney(done.balance!.toFixed(2)) })}</span>
        </div>
        {wa ? <Button size="large" block icon={<WhatsAppOutlined />} href={wa} target="_blank" rel="noopener" className="wa-btn">{t('pg.wa.send')}</Button>
          : <p className="muted small">{t('pg.wa.noPhone')}</p>}
        <Button size="large" block type="primary" style={{ marginTop: 8 }} onClick={onClose}>{t('pg.wa.next')}</Button>
      </Drawer>
    )
  }

  return (
    <Drawer open placement="bottom" height="auto" onClose={onClose} title={memberName} className="collect-drawer">
      <p className="muted" style={{ marginTop: 0 }}>
        <span className="num">{item.accountNo}</span> · {t('pg.balanceShort', { amount: formatMoney(item.balance) })}
        {item.phone && <> · <a href={`tel:${item.phone}`}><PhoneOutlined /> {item.phone}</a></>}
      </p>
      {given > 0 && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('pg.alreadyToday', { amount: formatMoney(given.toFixed(2)) })} />}
      {!queue.online && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('pg.off.willKeep')} />}
      <div className="collect-quick">
        {[1, 2, 7].map(k => <Button key={k} size="large" onClick={() => setAmount(daily * k)}>{k === 1 ? t('pg.oneDay') : t('pg.nDays', { count: k })}<div className="small num">₹ {daily * k}</div></Button>)}
      </div>
      <InputNumber size="large" min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%', margin: '12px 0' }} inputMode="decimal" />
      <Button type="primary" size="large" block disabled={!amount} loading={go.isPending} onClick={collect}>
        {t('pg.collectAmount', { amount: formatMoney(String(amount ?? 0)) })}
      </Button>
    </Drawer>
  )
}

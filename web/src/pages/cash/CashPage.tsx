import { CheckOutlined, ExclamationCircleOutlined, InboxOutlined, RollbackOutlined, SendOutlined, WalletOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, Grid, Input, InputNumber, Modal, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { CashHandover, CashPosition, DrawerPosition } from '../../api/types'
import { useErrorText } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { ReceiveModal } from '../pigmy/AgentsPage'
import type { PgAgent } from '../pigmy/types'

const VALUE: Record<string, number> = { N500: 500, N200: 200, N100: 100, N50: 50, N20: 20, N10: 10, C20: 20, C10: 10, C5: 5, C2: 2, C1: 1 }
const rs = (v: string | number | null | undefined) => `₹ ${formatMoney(String(v ?? 0))}`
const total = (counts: Record<string, number>, loose: number) =>
  Object.entries(counts).reduce((s, [k, n]) => s + (VALUE[k] ?? 0) * (n || 0), 0) + (loose || 0)

/** The difference as staff read it: short in red, excess in brass, nil in green. */
function DiffTag({ v }: { v: number }) {
  const { t } = useTranslation()
  if (Math.abs(v) < 0.005) return <Tag color="green">{t('cash.matches')}</Tag>
  return v < 0
    ? <Tag color="red" className="num">{t('cash.short', { amount: formatMoney(String(-v)) })}</Tag>
    : <Tag color="gold" className="num">{t('cash.excess', { amount: formatMoney(String(v)) })}</Tag>
}

/** Notes and coins counted, as a compact table. */
function CountTable({ h }: { h: CashHandover }) {
  const { t } = useTranslation()
  const rows = Object.entries(h.denominations).filter(([, n]) => n > 0).sort((a, b) => VALUE[b[0]] - VALUE[a[0]] || a[0].localeCompare(b[0]))
  return (
    <table className="cash-count-table">
      <tbody>
        {rows.map(([k, n]) => (
          <tr key={k}><td>{t(`cash.den.${k}`)}</td><td className="num">× {n}</td><td className="num">{rs(VALUE[k] * n)}</td></tr>
        ))}
        {Number(h.looseAmount) > 0 && <tr><td>{t('cash.loose')}</td><td /><td className="num">{rs(h.looseAmount)}</td></tr>}
        <tr className="is-total"><td>{t('cash.counted')}</td><td /><td className="num">{rs(h.counted)}</td></tr>
        <tr><td>{t('cash.book')}</td><td /><td className="num">{rs(h.bookBalance)}</td></tr>
      </tbody>
    </table>
  )
}

/** The cashier's count, note by note, with the difference shown as they type. */
function CountForm({ position, drawer, onDone }: { position: CashPosition; drawer: DrawerPosition; onDone: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [loose, setLoose] = useState<number>(0)
  const [remarks, setRemarks] = useState('')
  const counted = total(counts, loose)
  const book = Number(drawer.balance)
  const diff = Math.round((counted - book) * 100) / 100
  const submit = useMutation({
    mutationFn: () => api<CashHandover>('/cash/handovers', { body: { denominations: counts, looseAmount: loose, remarks: remarks || null } }),
    onSuccess: () => { message.success(t('cash.sentOk')); void qc.invalidateQueries({ queryKey: ['cash'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  const notes = position.denominations.filter(k => k.startsWith('N'))
  const coins = position.denominations.filter(k => k.startsWith('C'))
  const row = (k: string) => (
    <div key={k} className="cash-den-row">
      <span className="cash-den-label">{t(`cash.den.${k}`)}</span>
      <span className="muted">×</span>
      <InputNumber min={0} max={100000} precision={0} value={counts[k] ?? null} placeholder="0" aria-label={t(`cash.den.${k}`)}
        onChange={v => setCounts(c => ({ ...c, [k]: v ?? 0 }))} className="num" />
      <span className="num cash-den-amount">{counts[k] ? rs(VALUE[k] * counts[k]) : '—'}</span>
    </div>
  )
  return (
    <div className="cash-count-form">
      <div className="cash-den-cols">
        <div><div className="cash-den-head">{t('cash.notes')}</div>{notes.map(row)}</div>
        <div>
          <div className="cash-den-head">{t('cash.coins')}</div>{coins.map(row)}
          <div className="cash-den-row">
            <span className="cash-den-label">{t('cash.loose')}</span><span />
            <InputNumber min={0} max={999.99} precision={2} value={loose || null} placeholder="0.00" onChange={v => setLoose(v ?? 0)} className="num" aria-label={t('cash.loose')} />
            <span className="num cash-den-amount">{loose ? rs(loose) : '—'}</span>
          </div>
        </div>
      </div>
      <dl className="fd-quote cash-count-sum">
        <div className="big"><dt>{t('cash.counted')}</dt><dd className="num">{rs(counted)}</dd></div>
        <div><dt>{t('cash.book')}</dt><dd className="num">{rs(book)}</dd></div>
        <div><dt>{t('cash.difference')}</dt><dd><DiffTag v={diff} /></dd></div>
      </dl>
      {diff !== 0 && (
        <label className="field" style={{ marginTop: 8 }}>
          <span>{t('cash.remarks')} <span className="req-mark">*</span></span>
          <Input.TextArea rows={2} maxLength={300} value={remarks} onChange={e => setRemarks(e.target.value)} placeholder={t('cash.remarksHint')} />
        </label>
      )}
      <Button type="primary" size="large" icon={<SendOutlined />} style={{ marginTop: 12 }} loading={submit.isPending}
        disabled={(counted === 0 && book === 0) || (diff !== 0 && !remarks.trim())} onClick={() => submit.mutate()}>
        {t('cash.handOver', { amount: formatMoney(String(counted)) })}
      </Button>
    </div>
  )
}

/** The manager's look at one count: accept it into the safe, or ask for a recount. */
function ReviewModal({ h, onClose }: { h: CashHandover | null; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const [note, setNote] = useState('')
  const done = (msg: string) => { message.success(msg); setNote(''); void qc.invalidateQueries({ queryKey: ['cash'] }); void qc.invalidateQueries({ queryKey: ['drawer'] }); onClose() }
  const accept = useMutation({
    mutationFn: () => api<CashHandover>(`/cash/handovers/${h!.id}/accept`, { body: { note: note || null } }),
    onSuccess: r => done(t('cash.acceptedOk', { no: r.voucherNo })), onError: e => message.error(errorText(e)),
  })
  const back = useMutation({
    mutationFn: () => api<CashHandover>(`/cash/handovers/${h!.id}/return`, { body: { note } }),
    onSuccess: () => done(t('cash.returnedOk')), onError: e => message.error(errorText(e)),
  })
  if (!h) return null
  const diff = Number(h.difference)
  const moved = h.bookNow !== null && Number(h.bookNow) !== Number(h.bookBalance)
  return (
    <Modal open onCancel={onClose} title={t('cash.reviewTitle', { name: h.cashierName })} width={520} destroyOnHidden
      footer={[
        <Button key="back" icon={<RollbackOutlined />} disabled={!note.trim()} loading={back.isPending} onClick={() => back.mutate()}>{t('cash.askRecount')}</Button>,
        <Button key="ok" type="primary" icon={<CheckOutlined />} disabled={moved} loading={accept.isPending} onClick={() => accept.mutate()}>
          {t('cash.accept', { amount: formatMoney(h.counted) })}
        </Button>,
      ]}>
      <p className="muted small" style={{ marginTop: 0 }}>{t('cash.countedAt', { time: dayjs(h.submittedAt).format('h:mm a') })}</p>
      <CountTable h={h} />
      <div style={{ margin: '10px 0' }}><DiffTag v={diff} /></div>
      {h.remarks && <Alert type={diff === 0 ? 'info' : 'warning'} showIcon title={t('cash.cashierSays')} description={h.remarks} style={{ marginBottom: 10 }} />}
      {diff < 0 && <p className="small">{t('cash.shortNote')}</p>}
      {diff > 0 && <p className="small">{t('cash.excessNote')}</p>}
      {moved && <Alert type="error" showIcon title={t('cash.movedSince', { amount: formatMoney(h.bookNow!) })} style={{ marginBottom: 10 }} />}
      <label className="field">
        <span>{t('cash.managerNote')}</span>
        <Input value={note} onChange={e => setNote(e.target.value)} maxLength={300} placeholder={t('cash.managerNoteHint')} />
      </label>
    </Modal>
  )
}

function IssueModal({ drawer, safe, onClose }: { drawer: DrawerPosition | null; safe: number; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const [amount, setAmount] = useState<number | null>(null)
  const [key, setKey] = useState(() => newKey('cashissue'))
  const issue = useMutation({
    mutationFn: () => api<{ voucherNo: string }>('/cash/issue', { body: { drawerAccountNo: drawer!.accountNo, amount, note: null, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('cash.issuedOk', { no: r.voucherNo })); setKey(newKey('cashissue')); setAmount(null)
      void qc.invalidateQueries({ queryKey: ['cash'] }); void qc.invalidateQueries({ queryKey: ['drawer'] }); onClose()
    },
    onError: e => message.error(errorText(e)),
  })
  if (!drawer) return null
  return (
    <Modal open onCancel={onClose} title={t('cash.issueTitle', { name: drawer.ownerName })} destroyOnHidden
      okText={t('cash.issueOk', { amount: formatMoney(String(amount ?? 0)) })} okButtonProps={{ disabled: !amount || amount > safe, loading: issue.isPending }}
      onOk={() => issue.mutate()}>
      <dl className="fd-quote">
        <div><dt>{t('cash.safe')}</dt><dd className="num">{rs(safe)}</dd></div>
        <div><dt>{t('cash.inDrawerNow')}</dt><dd className="num">{rs(drawer.balance)}</dd></div>
      </dl>
      <label className="field" style={{ marginTop: 12 }}>
        <span>{t('cash.amountToGive')}</span>
        <InputNumber size="large" min={1} max={safe} precision={0} step={500} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%' }} autoFocus />
      </label>
      {amount !== null && amount > safe && <Alert type="error" showIcon title={t('cash.safeShort')} />}
    </Modal>
  )
}

/**
 * Cash and the day-end handover. A cashier sees their own drawer and counts it in the evening;
 * the manager sees the safe and every drawer, gives cash in the morning and accepts the counts.
 */
export default function CashPage() {
  const wide = Grid.useBreakpoint().xl
  const { t } = useTranslation()
  const errorText = useErrorText()
  const pos = useQuery({ queryKey: ['cash', 'position'], queryFn: () => api<CashPosition>('/cash/position'), refetchInterval: 30_000 })
  const [counting, setCounting] = useState(false)
  const [review, setReview] = useState<CashHandover | null>(null)
  const [issueTo, setIssueTo] = useState<DrawerPosition | null>(null)
  const p = pos.data
  // Review a handover, or give cash from the safe; on smaller screens this sits under the cashier's name
  const drawerAction = (d: DrawerPosition) => d.waiting
    ? <Button type="primary" size="small" onClick={() => setReview(d.waiting)}>{t('cash.review')}</Button>
    : <Button size="small" disabled={!p?.dayOpen} onClick={() => setIssueTo(d)}>{t('cash.give')}</Button>

  if (pos.isLoading) return <div className="page"><Skeleton active /></div>
  if (pos.isError || !p) return <div className="page"><Alert type="error" showIcon title={errorText(pos.error)} /></div>

  const mine = p.drawers.find(d => d.accountNo === p.myDrawer) ?? null
  const myToday = p.today.filter(h => h.drawerAccountNo === p.myDrawer)
  const lastReturned = myToday.find(h => h.status === 'RETURNED')
  const holding = p.drawers.filter(d => Number(d.balance) !== 0 || d.waiting)
  const waiting = p.drawers.filter(d => d.waiting).length

  const statusOf = (d: DrawerPosition) =>
    d.waiting ? <Tag color="gold" icon={<ExclamationCircleOutlined />}>{t('cash.st.waiting')}</Tag>
      : Number(d.balance) !== 0 ? <Tag color="red">{t('cash.st.holding')}</Tag>
        : d.handedOverToday > 0 ? <Tag color="green" icon={<CheckOutlined />}>{t('cash.st.done')}</Tag>
          : <Tag>{t('cash.st.empty')}</Tag>

  return (
    <div className="page page-wide cash-page">
      <h1 className="page-title">{t('cash.title')}</h1>
      <p className="muted" style={{ marginTop: -8 }}>{p.businessDate ? t('cash.subtitle', { date: dayjs(p.businessDate).format('DD-MM-YYYY') }) : ''}</p>
      {!p.dayOpen && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('cash.dayClosed')} />}

      {p.canManage && (
        <section className="cash-tiles">
          <div className="fd-tile"><span>{t('cash.safe')}</span><strong className="num">{rs(p.safeBalance)}</strong><small>{t('cash.safeHint')}</small></div>
          <div className="fd-tile"><span>{t('cash.inDrawers')}</span><strong className="num">{rs(p.drawersTotal)}</strong>
            <small>{t('cash.drawerCount', { count: p.drawers.length })}</small></div>
          <div className={`fd-tile${holding.length ? ' is-warn' : ' is-ok'}`}>
            <span>{t('cash.dayEnd')}</span>
            <strong>{holding.length ? t('cash.toHandOver', { count: holding.length }) : t('cash.allIn')}</strong>
            <small>{waiting ? t('cash.waitingCount', { count: waiting }) : holding.length ? t('cash.closeBlocked') : t('cash.readyToClose')}</small>
          </div>
        </section>
      )}

      {mine && (
        <Card title={<span><WalletOutlined /> {t('cash.myDrawer')} <span className="muted num small">{mine.accountNo}</span></span>} style={{ marginBottom: 16 }}>
          <div className="cash-mine">
            <dl className="fd-quote">
              <div><dt>{t('cash.opening')}</dt><dd className="num">{rs(mine.openingToday)}</dd></div>
              <div><dt>{t('cash.issuedToday')}</dt><dd className="num">{rs(mine.issuedToday)}</dd></div>
              <div><dt>{t('cash.receivedToday')}</dt><dd className="num">{rs(mine.receivedToday)}</dd></div>
              <div><dt>{t('cash.paidToday')}</dt><dd className="num">− {rs(mine.paidToday)}</dd></div>
              {Number(mine.handedToday) > 0 && <div><dt>{t('cash.handedToday')}</dt><dd className="num">− {rs(mine.handedToday)}</dd></div>}
              <div className="big"><dt>{t('cash.inDrawerNow')}</dt><dd className="num">{rs(mine.balance)}</dd></div>
            </dl>
            <div>
              {mine.waiting ? (
                <Alert type="warning" showIcon icon={<InboxOutlined />} title={t('cash.withManager', { amount: formatMoney(mine.waiting.counted) })}
                  description={<><DiffTag v={Number(mine.waiting.difference)} /> {t('cash.waitHint')}</>} />
              ) : counting ? (
                <CountForm position={p} drawer={mine} onDone={() => setCounting(false)} />
              ) : (
                <>
                  {lastReturned && <Alert type="error" showIcon style={{ marginBottom: 10 }} title={t('cash.recountAsked', { name: lastReturned.decidedBy })}
                    description={lastReturned.decisionNote} />}
                  {Number(mine.balance) === 0 && myToday.some(h => h.status === 'ACCEPTED')
                    ? <Alert type="success" showIcon title={t('cash.handedOverDone')} />
                    : <p className="muted">{t('cash.countHint')}</p>}
                  <Button type="primary" size="large" disabled={!p.dayOpen || Number(mine.balance) === 0} onClick={() => setCounting(true)}>
                    {t('cash.countAndHandOver')}
                  </Button>
                </>
              )}
            </div>
          </div>
        </Card>
      )}
      {!mine && !p.canManage && <Empty description={t('cash.noDrawer')} />}

      {p.canManage && (
        <Card title={t('cash.drawers')} styles={{ body: { padding: 0 } }} style={{ marginBottom: 16 }}>
          <Table rowKey="accountNo" pagination={false} dataSource={p.drawers} scroll={{ x: 860 }} locale={{ emptyText: t('cash.noDrawers') }}
            columns={[
              { title: t('cash.cashier'), render: (_, d) => <><strong>{d.ownerName}</strong>{!wide && <div className="cash-row-extra">{statusOf(d)}{drawerAction(d)}</div>}<div className="muted small num">{d.accountNo}</div></> },
              { title: t('cash.opening'), align: 'right', render: (_, d) => <span className="num">{rs(d.openingToday)}</span> },
              { title: t('cash.issuedToday'), align: 'right', render: (_, d) => <span className="num">{rs(d.issuedToday)}</span> },
              { title: t('cash.receivedToday'), align: 'right', render: (_, d) => <span className="num">{rs(d.receivedToday)}</span> },
              { title: t('cash.paidToday'), align: 'right', render: (_, d) => <span className="num">{rs(d.paidToday)}</span> },
              { title: t('cash.handedToday'), align: 'right', render: (_, d) => <span className="num">{rs(d.handedToday)}</span> },
              { title: t('cash.inDrawerNow'), align: 'right', render: (_, d) => <strong className="num">{rs(d.balance)}</strong> },
              { title: t('cash.status'), responsive: ['xl'], render: (_, d) => statusOf(d) },
              { title: '', align: 'right', responsive: ['xl'], render: (_, d) => drawerAction(d) },
            ]} />
        </Card>
      )}

      <AgentsCash />

      <Card title={t('cash.todayCounts')} styles={{ body: { padding: 0 } }}>
        <Table rowKey="id" pagination={false} dataSource={p.today} scroll={{ x: 720 }} locale={{ emptyText: t('cash.noCounts') }}
          expandable={{ expandedRowRender: h => <div style={{ maxWidth: 420 }}><CountTable h={h} />{h.remarks && <p className="small">{t('cash.cashierSays')}: {h.remarks}</p>}{h.decisionNote && <p className="small">{t('cash.managerNote')}: {h.decisionNote}</p>}</div> }}
          columns={[
            { title: t('cash.time'), render: (_, h) => <span className="num">{dayjs(h.submittedAt).format('h:mm a')}</span> },
            { title: t('cash.cashier'), dataIndex: 'cashierName' },
            { title: t('cash.counted'), align: 'right', render: (_, h) => <span className="num">{rs(h.counted)}</span> },
            { title: t('cash.book'), align: 'right', render: (_, h) => <span className="num">{rs(h.bookBalance)}</span> },
            { title: t('cash.difference'), render: (_, h) => <DiffTag v={Number(h.difference)} /> },
            {
              title: t('cash.status'), render: (_, h) => h.status === 'ACCEPTED'
                ? <span><Tag color="green">{t('cash.hs.ACCEPTED')}</Tag>{h.voucherId && <Link to={`/books/vouchers/${h.voucherId}`} className="num small">{h.voucherNo}</Link>}</span>
                : <Tag color={h.status === 'SUBMITTED' ? 'gold' : 'default'}>{t(`cash.hs.${h.status}`)}</Tag>,
            },
            { title: t('cash.decidedBy'), render: (_, h) => h.decidedBy ?? '—' },
          ]} />
      </Card>

      <ReviewModal h={review} onClose={() => setReview(null)} />
      <IssueModal drawer={issueTo} safe={Number(p.safeBalance)} onClose={() => setIssueTo(null)} />
    </div>
  )
}

/** Pigmy agents carrying collected cash: the cashier counts it and takes it into the drawer. */
function AgentsCash() {
  const { t } = useTranslation()
  const [receive, setReceive] = useState<PgAgent | null>(null)
  const agents = useQuery({ queryKey: ['pg-agents'], queryFn: () => api<PgAgent[]>('/pigmy/agents'), refetchInterval: 60_000, retry: false })
  const holding = (agents.data ?? []).filter(a => Number(a.cashHeld) !== 0)
  if (agents.isError || !agents.data || agents.data.length === 0) return null
  return (
    <Card title={t('cash.agentsCash')} styles={{ body: { padding: 0 } }} style={{ marginBottom: 16 }}
      extra={<Link to="/pigmy/agents">{t('nav.pgMenu.agents')}</Link>}>
      <Table rowKey="id" pagination={false} dataSource={holding} scroll={{ x: 'max-content' }} locale={{ emptyText: t('cash.agentsNone') }}
        columns={[
          { title: t('pg.agent'), render: (_, a) => <><strong>{a.fullName}</strong><div className="muted small">{a.area ?? ''}</div></> },
          { title: t('pg.today'), align: 'right', render: (_, a) => <span className="num">{rs(a.todayCollected)}<div className="muted small">{t('pg.collections', { count: a.todayCount })}</div></span> },
          { title: t('pg.cashHeld'), align: 'right', render: (_, a) => <strong className="num">{rs(a.cashHeld)}</strong> },
          { title: '', align: 'right', render: (_, a) => <Button type="primary" size="small" icon={<WalletOutlined />} onClick={() => setReceive(a)}>{t('pg.receiveCash')}</Button> },
        ]} />
      {receive && <ReceiveModal agent={receive} onDone={() => setReceive(null)} />}
    </Card>
  )
}

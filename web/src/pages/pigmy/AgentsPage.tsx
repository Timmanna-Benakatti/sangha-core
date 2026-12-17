import { EditOutlined, PlusOutlined, SwapOutlined, WalletOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Input, InputNumber, Modal, Select, Switch, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import type { PgAgent, PgCommissionMonth, PgCommissionRow } from './types'
import { PigmySectionTabs } from './sections'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** Pigmy agents: who collects where, the cash each holds, and their monthly commission. */
export default function AgentsPage() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'agents'
  return (
    <div className="page page-wide">
      <PigmySectionTabs />
      <h1 className="page-title">{t('pg.agentsTitle')}</h1>
      <Tabs activeKey={tab} onChange={k => setParams({ tab: k }, { replace: true })}
        items={[{ key: 'agents', label: t('pg.agentsTab'), children: <Agents /> }, { key: 'commission', label: t('pg.commissionTab'), children: <Commission /> }]} />
    </div>
  )
}

function Agents() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const agents = useQuery({ queryKey: ['pg-agents'], queryFn: () => api<PgAgent[]>('/pigmy/agents'), refetchInterval: 60_000 })
  const [edit, setEdit] = useState<PgAgent | 'new' | null>(null)
  const [receive, setReceive] = useState<PgAgent | null>(null)
  const [move, setMove] = useState<PgAgent | null>(null)
  const list = agents.data ?? []
  const held = list.reduce((s, a) => s + Number(a.cashHeld), 0)
  return (
    <>
      <div className="voucher-actions">
        <div style={{ flex: 1 }} className="muted">{t('pg.cashWithAgents', { amount: formatMoney(String(held)) })}</div>
        {can('pigmy.manage') && <Button type="primary" icon={<PlusOutlined />} onClick={() => setEdit('new')}>{t('pg.addAgent')}</Button>}
      </div>
      {agents.isError && <Alert type="error" showIcon title={errorText(agents.error)} />}
      <Table rowKey="id" loading={agents.isLoading} dataSource={list} pagination={false} scroll={{ x: 'max-content' }} locale={{ emptyText: t('pg.noAgentsYet') }}
        columns={[
          { title: t('pg.agent'), render: (_, a) => <><strong>{a.fullName}</strong> {!a.isActive && <Tag>{t('rd.s.inactive')}</Tag>}<div className="muted small">{a.area ?? ''}{a.phone ? ` · ${a.phone}` : ''}</div></> },
          { title: t('pg.accounts'), align: 'right', render: (_, a) => <Link to={`/pigmy?agent=${a.id}`}>{a.accounts}</Link> },
          { title: t('pg.today'), align: 'right', render: (_, a) => <span className="num">{rs(a.todayCollected)}<div className="muted small">{t('pg.collections', { count: a.todayCount })}</div></span> },
          { title: t('pg.cashHeld'), align: 'right', render: (_, a) => <strong className={`num${Number(a.cashHeld) > 0 ? ' debit' : ''}`}>{rs(a.cashHeld)}</strong> },
          { title: t('pg.commissionPct'), align: 'right', responsive: ['md'], render: (_, a) => <span className="num">{Number(a.commissionPct).toFixed(2)}%</span> },
          {
            title: '', align: 'right', render: (_, a) => (
              <span className="row-actions">
                {can('cash.handle') && Number(a.cashHeld) > 0 && <Button size="small" type="primary" icon={<WalletOutlined />} onClick={() => setReceive(a)}>{t('pg.receiveCash')}</Button>}
                <Button size="small" onClick={() => nav(`/pigmy/sheet?agent=${a.id}`)}>{t('pg.sheetShort')}</Button>
                <Button size="small" onClick={() => nav(`/pigmy/agents/${a.id}/day?date=${dayjs().format('YYYY-MM-DD')}`)}>{t('pg.daySheet')}</Button>
                {can('pigmy.manage') && a.accounts > 0 && <Button size="small" icon={<SwapOutlined />} onClick={() => setMove(a)}>{t('pg.move')}</Button>}
                {can('pigmy.manage') && <Button size="small" icon={<EditOutlined />} aria-label={t('rd.s.edit')} onClick={() => setEdit(a)} />}
              </span>
            ),
          },
        ]} />
      {edit && <AgentModal agent={edit === 'new' ? null : edit} onDone={() => setEdit(null)} />}
      {receive && <ReceiveModal agent={receive} onDone={() => setReceive(null)} />}
      {move && <MoveModal agent={move} agents={agents.data ?? []} onDone={() => setMove(null)} />}
    </>
  )
}

interface MemberHit { id: number; memberNo: string; nameEn: string; nameKn: string | null }

function AgentModal({ agent, onDone }: { agent: PgAgent | null; onDone: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const nav = useNavigate()
  const candidates = useQuery({ queryKey: ['pg-candidates'], queryFn: () => api<{ userId: number; username: string; fullName: string }[]>('/pigmy/agents/candidates'), enabled: !agent })
  const [userId, setUserId] = useState<number | null>(agent?.userId ?? null)
  const [pct, setPct] = useState<number | null>(agent ? Number(agent.commissionPct) : 3)
  const [security, setSecurity] = useState<number | null>(agent ? Number(agent.securityDeposit) : 0)
  const [area, setArea] = useState(agent?.area ?? '')
  const [active, setActive] = useState(agent?.isActive ?? true)
  const [memberId, setMemberId] = useState<number | null>(agent?.memberId ?? null)
  const [q, setQ] = useState('')
  const hits = useQuery({ queryKey: ['pg-member-search', q], queryFn: () => api<{ items: MemberHit[] }>(`/members?q=${encodeURIComponent(q)}&pageSize=10`), enabled: q.trim().length >= 2 })
  const save = useMutation({
    mutationFn: () => {
      const body = { userId: userId ?? 0, memberId, commissionPct: pct ?? 0, securityDeposit: security ?? 0, area, isActive: active }
      return agent ? api<PgAgent>(`/pigmy/agents/${agent.id}`, { method: 'PUT', body }) : api<PgAgent>('/pigmy/agents', { body })
    },
    onSuccess: () => { message.success(t('pg.agentSaved')); void qc.invalidateQueries({ queryKey: ['pg-agents'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  const memberOptions = [
    ...(agent?.memberId && agent.memberName ? [{ value: agent.memberId, label: `${agent.memberName} · ${agent.memberNo}` }] : []),
    ...(hits.data?.items ?? []).filter(m => m.id !== agent?.memberId).map(m => ({ value: m.id, label: `${name(m.nameEn, m.nameKn)} · ${m.memberNo}` })),
  ]
  return (
    <Modal open onCancel={onDone} title={agent ? agent.fullName : t('pg.addAgent')} okText={t('common.save')}
      okButtonProps={{ loading: save.isPending, disabled: !agent && !userId }} onOk={() => save.mutate()}>
      {!agent && (
        candidates.data && candidates.data.length === 0
          ? <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('pg.noCandidates')}
              action={<Button size="small" onClick={() => nav('/settings/users')}>{t('nav.users')}</Button>} />
          : <label className="field"><span>{t('pg.whoCollects')}</span>
              <Select value={userId} onChange={setUserId} placeholder={t('pg.pickStaff')} loading={candidates.isLoading}
                options={(candidates.data ?? []).map(c => ({ value: c.userId, label: `${c.fullName} (${c.username})` }))} /></label>
      )}
      <label className="field"><span>{t('pg.area')}</span><Input value={area} onChange={e => setArea(e.target.value)} placeholder={t('pg.areaHint')} /></label>
      <div className="form-row">
        <label className="field"><span>{t('pg.commissionPct')}</span><InputNumber min={0} max={10} step={0.25} precision={2} suffix="%" value={pct} onChange={setPct} style={{ width: '100%' }} /></label>
        <label className="field"><span>{t('pg.security')}</span><InputNumber min={0} precision={0} prefix="₹" value={security} onChange={setSecurity} style={{ width: '100%' }} /></label>
      </div>
      <label className="field"><span>{t('pg.payInto')}</span>
        <Select showSearch allowClear filterOption={false} value={memberId} onChange={v => setMemberId(v ?? null)} onSearch={setQ}
          placeholder={t('pg.payIntoHint')} options={memberOptions} notFoundContent={null} /></label>
      {agent && <label className="sbi-switch"><Switch checked={active} onChange={setActive} /> {t('pg.agentActive')}</label>}
    </Modal>
  )
}

export function ReceiveModal({ agent, onDone }: { agent: PgAgent; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [counted, setCounted] = useState<number | null>(Number(agent.cashHeld))
  const [remarks, setRemarks] = useState('')
  const [key] = useState(() => newKey('pgho'))
  const diff = (counted ?? 0) - Number(agent.cashHeld)
  const go = useMutation({
    mutationFn: () => api<{ voucherNo: string }>(`/pigmy/agents/${agent.id}/handover`, { body: { counted: counted ?? 0, remarks: remarks || null, idempotencyKey: key } }),
    onSuccess: r => { message.success(t('pg.received', { no: r.voucherNo })); void qc.invalidateQueries({ queryKey: ['pg-agents'] }); void qc.invalidateQueries({ queryKey: ['cash'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('pg.receiveFrom', { name: agent.fullName })} okText={t('pg.receiveCash')}
      okButtonProps={{ loading: go.isPending, disabled: counted === null || (diff !== 0 && !remarks.trim()) }} onOk={() => go.mutate()}>
      <dl className="fd-quote">
        <div><dt>{t('pg.cashHeld')}</dt><dd className="num">{rs(agent.cashHeld)}</dd></div>
        <div><dt>{t('pg.collectedToday')}</dt><dd className="num">{rs(agent.todayCollected)}</dd></div>
      </dl>
      <label className="field"><span>{t('pg.counted')}</span>
        <InputNumber size="large" min={0} precision={2} prefix="₹" value={counted} onChange={setCounted} style={{ width: 220 }} autoFocus /></label>
      {diff !== 0 && counted !== null && (
        <>
          <Alert type="warning" showIcon style={{ margin: '8px 0' }} title={diff < 0 ? t('pg.short', { amount: formatMoney(String(-diff)) }) : t('pg.excess', { amount: formatMoney(String(diff)) })} />
          <label className="field"><span>{t('pg.whatHappened')}</span><Input.TextArea rows={2} value={remarks} onChange={e => setRemarks(e.target.value)} /></label>
        </>
      )}
    </Modal>
  )
}

/** Hands an agent's running accounts to another agent: when an agent leaves, or areas are redrawn. */
function MoveModal({ agent, agents, onDone }: { agent: PgAgent; agents: PgAgent[]; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const others = agents.filter(a => a.id !== agent.id && a.isActive)
  const [to, setTo] = useState<number | null>(others.length === 1 ? others[0].id : null)
  const [only, setOnly] = useState('')
  const accountNos = only.split(/[\s,]+/).map(x => x.trim().toUpperCase()).filter(Boolean)
  const save = useMutation({
    mutationFn: () => api<{ moved: number; toAgent: string }>(`/pigmy/agents/${agent.id}/move`, { body: { toAgentId: to, accountNos } }),
    onSuccess: r => {
      message.success(t('pg.movedOk', { count: r.moved, name: r.toAgent }))
      void qc.invalidateQueries({ queryKey: ['pg-agents'] }); void qc.invalidateQueries({ queryKey: ['pigmy'] }); onDone()
    },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('pg.moveTitle', { name: agent.fullName })} okText={t('pg.moveOk')}
      okButtonProps={{ disabled: !to, loading: save.isPending }} onOk={() => save.mutate()}>
      <p className="muted">{t('pg.moveHint', { count: agent.accounts })}</p>
      {others.length === 0 ? <Alert type="warning" showIcon title={t('pg.noOtherAgent')} /> : (
        <>
          <label className="field"><span>{t('pg.moveTo')}</span>
            <Select value={to ?? undefined} onChange={setTo} style={{ width: '100%' }}
              options={others.map(a => ({ value: a.id, label: `${a.fullName}${a.area ? ` · ${a.area}` : ''}` }))} /></label>
          <label className="field"><span>{t('pg.moveOnly')}</span>
            <Input.TextArea autoSize={{ minRows: 2, maxRows: 5 }} value={only} onChange={e => setOnly(e.target.value)} placeholder="PG-KLD-000001, PG-KLD-000002" /></label>
          <p className="muted small" style={{ marginTop: 0 }}>{accountNos.length ? t('pg.moveSome', { count: accountNos.length }) : t('pg.moveAll', { count: agent.accounts })}</p>
        </>
      )}
    </Modal>
  )
}

function Commission() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const qc = useQueryClient()
  const { can } = useSession()
  const [month, setMonth] = useState(() => dayjs().subtract(1, 'month').startOf('month'))
  const m = month.format('YYYY-MM-01')
  const data = useQuery({ queryKey: ['pg-commission', m], queryFn: () => api<PgCommissionMonth>(`/pigmy/commission?month=${m}`) })
  const book = useMutation({
    mutationFn: () => api<PgCommissionMonth>('/pigmy/commission', { body: { month: m } }),
    onSuccess: () => { message.success(t('pg.commissionBooked')); void qc.invalidateQueries({ queryKey: ['pg-commission'] }) },
    onError: e => message.error(errorText(e)),
  })
  const pay = useMutation({
    mutationFn: ({ row, via }: { row: PgCommissionRow; via: 'CASH' | 'SB' }) =>
      api<PgCommissionRow>(`/pigmy/commission/${row.id}/pay`, { body: { via, idempotencyKey: newKey('pgcom') } }),
    onSuccess: () => { message.success(t('pg.commissionPaid')); void qc.invalidateQueries({ queryKey: ['pg-commission'] }) },
    onError: e => message.error(errorText(e)),
  })
  const d = data.data
  const anyRecovery = !!d?.rows.some(r => Number(r.recovery) > 0)
  const bookable = !!d?.rows.some(r => Number(r.gross) > 0 || Number(r.recovery) > 0)
  return (
    <>
      <div className="fd-filters">
        <DatePicker picker="month" value={month} format="MMM YYYY" allowClear={false} onChange={v => v && setMonth(v.startOf('month'))} />
        {d && !d.posted && can('pigmy.manage') && (
          <Button type="primary" disabled={!bookable} loading={book.isPending}
            onClick={() => modal.confirm({ title: t('pg.bookConfirm', { month: month.format('MMM YYYY'), total: formatMoney(d.total) }), onOk: () => book.mutateAsync() })}>
            {t('pg.bookCommission')}
          </Button>
        )}
        {d?.posted && <Tag color="green">{t('pg.booked')}</Tag>}
      </div>
      <p className="muted small">{t('pg.commissionHint')}{anyRecovery ? ` ${t('pg.recoveryHint')}` : ''}</p>
      {data.isError && <Alert type="error" showIcon title={errorText(data.error)} />}
      <Card styles={{ body: { padding: 0 } }}>
        <Table rowKey="agentId" loading={data.isLoading} dataSource={d?.rows ?? []} pagination={false} scroll={{ x: 'max-content' }}
          columns={[
            { title: t('pg.agent'), dataIndex: 'agentName' },
            { title: t('pg.collectedMonth'), align: 'right', render: (_, r) => <span className="num">{rs(r.collected)}</span> },
            { title: t('pg.commissionPct'), align: 'right', render: (_, r) => <span className="num">{Number(r.pct).toFixed(2)}%</span> },
            ...(anyRecovery ? [
              { title: t('pg.gross'), align: 'right' as const, render: (_: unknown, r: PgCommissionRow) => <span className="num">{rs(r.gross)}</span> },
              { title: t('pg.recovery'), align: 'right' as const, render: (_: unknown, r: PgCommissionRow) => Number(r.recovery) > 0 ? <span className="num debit">− {rs(r.recovery)}</span> : <span className="muted">—</span> },
            ] : []),
            { title: t('pg.commission'), align: 'right', render: (_, r) => <strong className="num">{rs(r.amount)}</strong> },
            {
              title: '', align: 'right', render: (_, r) => r.paidOn ? <Tag color="green">{t('pg.paidOn', { date: dayjs(r.paidOn).format('DD-MM-YYYY'), via: t(`pg.via.${r.paidVia}`) })}</Tag>
                : r.id && Number(r.amount) > 0 && can('txn.post') ? (
                  <span className="row-actions">
                    {r.canPayToSavings && <Button size="small" onClick={() => pay.mutate({ row: r, via: 'SB' })}>{t('pg.payToSb')}</Button>}
                    <Button size="small" onClick={() => pay.mutate({ row: r, via: 'CASH' })}>{t('pg.payCash')}</Button>
                  </span>
                ) : r.id ? null : <span className="muted small">{t('pg.notBooked')}</span>,
            },
          ]}
          summary={() => d && (
            <Table.Summary.Row style={{ fontWeight: 600 }}>
              <Table.Summary.Cell index={0} colSpan={anyRecovery ? 5 : 3}>{t('common.total')}</Table.Summary.Cell>
              <Table.Summary.Cell index={1} align="right"><span className="num">{rs(d.total)}</span></Table.Summary.Cell>
              <Table.Summary.Cell index={2} />
            </Table.Summary.Row>
          )} />
      </Card>
    </>
  )
}

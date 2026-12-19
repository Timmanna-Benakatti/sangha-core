import { ArrowDownOutlined, ArrowUpOutlined, CheckSquareOutlined, EyeOutlined, SwapOutlined, TableOutlined, TeamOutlined, ThunderboltOutlined, UserAddOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Badge, Button, DatePicker, Empty, Modal, Segmented, Skeleton, Space, Table, Tag, Tooltip } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useBackupStatus } from './settings/backups'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../api/client'
import { useApprovals, useBranchSession, useDrawer } from '../api/queries'
import type { BusinessDay, CashPosition, Dashboard } from '../api/types'
import { useSession } from '../auth/session'
import { CashFlowChart } from '../components/charts/CashFlowChart'
import { useErrorText, useLocalName } from '../i18n'
import { formatMoney } from '../lib/money'

function DayControl() {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const { data } = useBranchSession()
  const day = data?.day
  const nextDate = day ? dayjs(day.businessDate).add(day.state === 'OPEN' ? 0 : 1, 'day') : dayjs()
  const [date, setDate] = useState<Dayjs>(nextDate)

  const refresh = () => qc.invalidateQueries()
  const open = useMutation({
    mutationFn: () => api<BusinessDay>('/day/open', { body: { businessDate: date.format('YYYY-MM-DD') } }),
    onSuccess: d => { message.success(t('day.opened', { date: d.businessDate })); void refresh() },
    onError: e => message.error(errorText(e)),
  })
  const close = useMutation({
    mutationFn: () => api<BusinessDay>('/day/close', { method: 'POST' }),
    onSuccess: d => { message.success(t('day.closedMsg', { date: d.businessDate })); void refresh() },
    onError: e => message.error(errorText(e)),
  })

  const navigate = useNavigate()
  // The confirm window sits outside the router, so it navigates through this
  const go = (to: string) => { Modal.destroyAll(); navigate(to) }
  const approvals = useApprovals()
  const cash = useQuery({ queryKey: ['cash', 'position'], queryFn: () => api<CashPosition>('/cash/position'), enabled: day?.state === 'OPEN' })

  if (day?.state === 'OPEN') {
    // Everything that would stop the day closing, so the manager sees it all at once
    const waiting = approvals.data?.length ?? 0
    const holders = (cash.data?.drawers ?? []).filter(d => Number(d.balance) !== 0 || d.waiting)
    const blocked = waiting > 0 || holders.length > 0
    return (
      <Button danger onClick={async () => {
        const [a, c] = await Promise.all([approvals.refetch(), cash.refetch()])
        const w = a.data?.length ?? 0
        const h = (c.data?.drawers ?? []).filter(d => Number(d.balance) !== 0 || d.waiting)
        modal.confirm({
          title: t('day.closeDay'),
          width: 480,
          content: w > 0 || h.length > 0 ? (
            <div>
              <p>{t('day.beforeClosing')}</p>
              <ul className="day-blockers">
                {w > 0 && <li><Button type="link" size="small" className="day-blocker-link" onClick={() => go('/approvals')}>{t('day.blockApprovals', { count: w })}</Button></li>}
                {h.map(d => (
                  <li key={d.accountNo}><Button type="link" size="small" className="day-blocker-link" onClick={() => go('/cash')}>
                    {d.waiting ? t('day.blockCount', { name: d.ownerName }) : t('day.blockCash', { name: d.ownerName, amount: formatMoney(d.balance) })}
                  </Button></li>
                ))}
              </ul>
            </div>
          ) : t('day.closeConfirm', { date: dayjs(day.businessDate).format('DD MMM YYYY') }),
          okText: t('day.closeDay'), okButtonProps: { danger: true, disabled: w > 0 || h.length > 0 }, cancelText: t('common.cancel'),
          onOk: () => close.mutateAsync(),
        })
      }} loading={close.isPending}>{t('day.closeDay')}{blocked && <Badge status="warning" style={{ marginLeft: 6 }} />}</Button>
    )
  }
  return (
    <Space>
      <DatePicker value={date} onChange={d => d && setDate(d)} format="DD MMM YYYY" allowClear={false} aria-label={t('day.date')} />
      <Button type="primary" onClick={() => open.mutate()} loading={open.isPending}>{t('day.openDay')}</Button>
    </Space>
  )
}

export default function Today() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const backups = useBackupStatus()
  const { auth, can, branch } = useSession()
  const session = useBranchSession()
  const drawer = useDrawer(can('txn.post'))
  const canAll = can('report.consolidated') || ['ADMIN', 'MANAGER', 'AUDITOR'].includes(branch?.role ?? '')
  const multiBranch = (auth?.branches.length ?? 0) > 1 || canAll
  const [scope, setScope] = useState<'branch' | 'all'>('branch')
  const [date, setDate] = useState<Dayjs | null>(null)
  const [trendAsTable, setTrendAsTable] = useState(false)

  const q = new URLSearchParams()
  if (date) q.set('date', date.format('YYYY-MM-DD'))
  if (scope === 'all') q.set('allBranches', 'true')
  const dash = useQuery({
    queryKey: ['dashboard', branch?.id, q.toString()],
    queryFn: () => api<Dashboard>(`/dashboard?${q}`),
    refetchInterval: 60_000,
    placeholderData: prev => prev,
  })
  const d = dash.data
  const dayOpen = session.data?.day?.state === 'OPEN'
  const event = (code: string) => t(`events.${code}`, { defaultValue: code })

  return (
    <div className="page page-wide dash">
      <header className="dash-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('today.greeting', { name: auth?.user.fullName })}</h1>
          <div className="dash-sub">
            {d && <span>{name(d.scopeNameEn, d.scopeNameKn)}</span>}
            {d && <span className={`day-pill day-${d.day.state.toLowerCase()}`}>
              {d.day.state === 'OPEN' ? t('dash.dayOpen') : d.day.state === 'CLOSED' ? t('dash.dayClosed') : t('dash.noDay')}
              {' · '}{dayjs(d.day.date).format('ddd, D MMM YYYY')}
            </span>}
            {d?.day.openedBy && d.day.state === 'OPEN' && <span className="muted">{t('dash.openedBy', { name: d.day.openedBy })}</span>}
          </div>
        </div>
        <Space wrap>
          {multiBranch && canAll && (
            <Segmented value={scope} onChange={v => setScope(v as 'branch' | 'all')}
              options={[{ value: 'branch', label: t('dash.thisBranch') }, { value: 'all', label: t('dash.allBranches') }]} />
          )}
          <DatePicker value={date} onChange={setDate} format="DD MMM YYYY" placeholder={t('dash.pickDay')} allowClear
            disabledDate={x => x.isAfter(dayjs())} aria-label={t('dash.pickDay')} />
          {(can('day.open') || can('day.close')) && !date && <DayControl />}
        </Space>
      </header>

      {!dayOpen && session.isSuccess && !date && <Alert type="warning" showIcon style={{ marginBottom: 16 }} title={t('day.notOpenHint')} />}
      {backups.data && (backups.data.stale || backups.data.lastFailed) && (
        <Alert type="error" showIcon style={{ marginBottom: 16 }}
          title={backups.data.lastFailed ? t('bk.todayFailed') : t('bk.todayStale')}
          action={<Button size="small" onClick={() => nav('/settings/backups')}>{t('bk.open')}</Button>} />
      )}
      {dash.isError && <Alert type="error" showIcon title={errorText(dash.error)} />}
      {!d && dash.isLoading && <Skeleton active paragraph={{ rows: 10 }} />}

      {d && (
        <>
          <section className="dash-kpis" aria-label={t('dash.todayAtAGlance')}>
            <Kpi label={t('dash.cashIn')} tone="in" icon={<ArrowDownOutlined />} value={<Rs v={d.today.in} />}
              foot={t('dash.vouchers', { count: d.today.vouchers })} />
            <Kpi label={t('dash.cashOut')} tone="out" icon={<ArrowUpOutlined />} value={<Rs v={d.today.out} />}
              foot={d.today.closures ? t('dash.closuresToday', { count: d.today.closures }) : t('dash.withdrawalsAndRefunds')} />
            <Kpi label={t('dash.net')} icon={<SwapOutlined />} value={<Rs v={d.today.net} signed />}
              foot={<>{t('dash.inDrawers')} <span className="num">₹ {formatMoney(d.position.cashInDrawers)}</span></>} />
            <Kpi label={t('dash.newMembers')} icon={<UserAddOutlined />} value={<span className="num">{d.today.newMembers}</span>}
              foot={t('dash.thisMonth', { count: d.position.membersThisMonth })} />
          </section>

          <div className="dash-grid">
            <section className="dash-card dash-trend">
              <div className="dash-card-head">
                <h2>{t('dash.trendTitle')}</h2>
                <Button size="small" type="text" icon={trendAsTable ? undefined : <TableOutlined />}
                  onClick={() => setTrendAsTable(v => !v)}>{trendAsTable ? t('dash.showChart') : t('dash.showTable')}</Button>
              </div>
              {trendAsTable
                ? <Table size="small" pagination={false} scroll={{ y: 230 }} rowKey="date" dataSource={[...d.trend].reverse()}
                    columns={[
                      { title: t('member.pb.date'), dataIndex: 'date', render: v => dayjs(v).format('ddd, D MMM') },
                      { title: t('dash.cashIn'), dataIndex: 'in', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                      { title: t('dash.cashOut'), dataIndex: 'out', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                      { title: t('dash.net'), align: 'right', render: (_, r) => <span className="num">{formatMoney(Number(r.in) - Number(r.out))}</span> },
                    ]} />
                : <CashFlowChart points={d.trend} />}
            </section>

            <section className="dash-card dash-attention">
              <div className="dash-card-head"><h2>{t('dash.attention')}</h2></div>
              <ul className="attn-list">
                <Attn n={d.attention.pendingApprovals} label={t('dash.pendingApprovals')} to="/approvals" urgent />
                <Attn n={d.attention.pendingClosures} label={t('dash.pendingClosures')} to="/approvals" urgent />
                <Attn n={d.attention.noNominee} label={t('dash.noNominee')} to="/members" />
                <Attn n={d.attention.noPhoto} label={t('dash.noPhoto')} to="/members" />
                <Attn n={d.attention.noAadhaar} label={t('dash.noAadhaar')} to="/members" />
              </ul>
              {Object.values(d.attention).every(v => v === 0) && <p className="muted">{t('dash.allClear')}</p>}
              <div className="dash-quick">
                {can('txn.post') && <Button icon={<SwapOutlined />} onClick={() => nav('/counter')} disabled={!dayOpen}>{t('nav.counter')}</Button>}
                {can('member.create') && <Button icon={<ThunderboltOutlined />} onClick={() => nav('/members/quick')} disabled={!dayOpen}>{t('members.quickAdmit')}</Button>}
                {can('member.view') && <Button icon={<TeamOutlined />} onClick={() => nav('/members')}>{t('nav.members')}</Button>}
                {can('txn.approve') && <Button icon={<CheckSquareOutlined />} onClick={() => nav('/approvals')}>{t('nav.approvals')}</Button>}
              </div>
              {can('txn.post') && drawer.data && (
                <div className="dash-drawer muted">{t('today.drawer')}: <span className="num">₹ {formatMoney(drawer.data.balance)}</span></div>
              )}
            </section>

            <section className="dash-card">
              <div className="dash-card-head"><h2>{t('dash.inByType')}</h2><span className="num muted"><Rs v={d.today.in} /></span></div>
              <Breakdown rows={d.inBy.map(e => ({ label: event(e.eventCode), amount: e.amount, count: e.count }))} total={d.today.in} tone="in" empty={t('dash.nothingYet')} />
              {d.chargesToday.length > 0 && (
                <div className="dash-charges">
                  <div className="muted small">{t('dash.chargesToday')}</div>
                  {d.chargesToday.map(c => <div key={c.nameEn} className="dash-row"><span>{name(c.nameEn, c.nameKn)}</span><span className="num">₹ {formatMoney(c.amount)}</span></div>)}
                </div>
              )}
            </section>

            <section className="dash-card">
              <div className="dash-card-head"><h2>{t('dash.outByType')}</h2><span className="num muted"><Rs v={d.today.out} /></span></div>
              <Breakdown rows={d.outBy.map(e => ({ label: event(e.eventCode), amount: e.amount, count: e.count }))} total={d.today.out} tone="out" empty={t('dash.nothingYet')} />
            </section>

            <section className="dash-card">
              <div className="dash-card-head"><h2>{t('dash.position')}</h2></div>
              <dl className="dash-position">
                <div><dt>{t('dash.activeMembers')}</dt><dd className="num">{d.position.activeMembers}</dd></div>
                <div><dt>{t('dash.closedMembers')}</dt><dd className="num">{d.position.closedMembers}</dd></div>
                <div><dt>{t('dash.shareCapital')}</dt><dd><Rs v={d.position.shareCapital} /></dd></div>
                <div><dt>{t('dash.savings')}</dt><dd><Rs v={d.position.savings} /><span className="muted small"> · {t('dash.accounts', { count: d.position.savingsAccounts })}</span></dd></div>
                <div><dt>{t('dash.inDrawers')}</dt><dd><Rs v={d.position.cashInDrawers} /></dd></div>
              </dl>
            </section>

            {(d.allBranches || d.branches.length > 1) && (
              <section className="dash-card dash-wide">
                <div className="dash-card-head"><h2>{t('dash.byBranch')}</h2></div>
                <Table size="small" pagination={false} rowKey="branchId" dataSource={d.branches} scroll={{ x: 560 }}
                  columns={[
                    { title: t('members.homeBranch'), render: (_, b) => name(b.nameEn, b.nameKn) },
                    { title: t('dash.day'), dataIndex: 'dayState', render: v => v === 'OPEN' ? <Tag color="green">{t('dash.dayOpen')}</Tag> : v === 'CLOSED' ? <Tag>{t('dash.dayClosed')}</Tag> : <span className="muted">—</span> },
                    { title: t('dash.cashIn'), dataIndex: 'in', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                    { title: t('dash.cashOut'), dataIndex: 'out', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                    { title: t('dash.newMembers'), dataIndex: 'newMembers', align: 'right' },
                    { title: t('dash.activeMembers'), dataIndex: 'activeMembers', align: 'right' },
                  ]} />
              </section>
            )}

            <section className="dash-card">
              <div className="dash-card-head"><h2>{t('dash.byStaff')}</h2></div>
              {d.staff.length === 0 ? <p className="muted">{t('dash.nothingYet')}</p> : (
                <Table size="small" pagination={false} rowKey="name" dataSource={d.staff} scroll={{ x: 300 }}
                  columns={[
                    { title: t('dash.staff'), dataIndex: 'name' },
                    { title: t('dash.count'), dataIndex: 'vouchers', align: 'right', responsive: ['xxl'] },
                    { title: t('dash.cashIn'), dataIndex: 'in', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                    { title: t('dash.cashOut'), dataIndex: 'out', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                  ]} />
              )}
            </section>

            <section className="dash-card dash-recent">
              <div className="dash-card-head"><h2>{t('dash.recent')}</h2>{can('report.view') && <Link to="/reports/day-book">{t('dash.dayBook')}</Link>}</div>
              {d.recent.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('dash.nothingYet')} /> : (
                <ul className="recent-list">
                  {d.recent.map(r => (
                    <li key={r.voucherId} className={r.reversed ? 'is-reversed' : undefined}>
                      <span className={`flow-dot ${r.direction === 'IN' ? 'in' : 'out'}`} aria-label={r.direction === 'IN' ? t('dash.cashIn') : t('dash.cashOut')} />
                      <div className="recent-main">
                        <div><strong>{event(r.eventCode)}</strong>{r.memberName && <span className="muted"> · {r.memberName}</span>}</div>
                        <div className="small muted"><span className="num">{r.voucherNo.split('/').pop()}</span> · {dayjs(r.postedAt).format('h:mm a')} · {r.makerName}
                          {r.reversed && <Tag color="red" style={{ marginLeft: 6 }}>{t('member.pb.reversed')}</Tag>}</div>
                      </div>
                      <span className="num recent-amt">{r.direction === 'IN' ? '+' : '−'} ₹ {formatMoney(r.amount)}</span>
                      <Tooltip title={t('receipt.view')}><Button type="text" shape="circle" icon={<EyeOutlined />} aria-label={`${t('receipt.view')} ${r.voucherNo}`} onClick={() => nav(`/vouchers/${r.voucherId}`)} /></Tooltip>
                    </li>
                  ))}
                </ul>
              )}
            </section>
          </div>
        </>
      )}
    </div>
  )
}

function Rs({ v, signed }: { v: string; signed?: boolean }) {
  const n = Number(v)
  return <span className="num">{signed && n > 0 ? '+' : ''}{n < 0 ? '−' : ''}₹ {formatMoney(Math.abs(n))}</span>
}

function Kpi({ label, value, foot, icon, tone }: { label: string; value: React.ReactNode; foot: React.ReactNode; icon: React.ReactNode; tone?: 'in' | 'out' }) {
  return (
    <div className={`kpi${tone ? ` kpi-${tone}` : ''}`}>
      <div className="kpi-label"><span className="kpi-icon" aria-hidden>{icon}</span>{label}</div>
      <div className="kpi-value">{value}</div>
      <div className="kpi-foot">{foot}</div>
    </div>
  )
}

function Attn({ n, label, to, urgent }: { n: number; label: string; to: string; urgent?: boolean }) {
  if (n === 0) return null
  return (
    <li>
      <Link to={to} className={`attn${urgent ? ' urgent' : ''}`}>
        <span className="attn-n num">{n}</span><span>{label}</span>
      </Link>
    </li>
  )
}

/** One-series bars: each type's share of the day's total, value printed beside it. */
function Breakdown({ rows, total, tone, empty }: { rows: { label: string; amount: string; count: number }[]; total: string; tone: 'in' | 'out'; empty: string }) {
  const max = Math.max(...rows.map(r => Number(r.amount)), 1)
  if (rows.length === 0) return <p className="muted">{empty}</p>
  return (
    <ul className="breakdown">
      {rows.map(r => (
        <li key={r.label}>
          <div className="dash-row"><span>{r.label} <span className="muted small">× {r.count}</span></span><span className="num">₹ {formatMoney(r.amount)}</span></div>
          <div className="breakdown-track"><div className={`breakdown-bar ${tone}`} style={{ width: `${(Number(r.amount) / max) * 100}%` }} /></div>
        </li>
      ))}
      <li className="sr-only">{total}</li>
    </ul>
  )
}

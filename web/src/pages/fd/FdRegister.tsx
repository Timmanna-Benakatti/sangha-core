import { DownloadOutlined, EyeOutlined, PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Empty, Grid, Input, Pagination, Segmented, Select, Skeleton, Table, Tabs, Tag, Tooltip } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useFdSchemes } from '../../api/queries'
import type { FdList, FdListItem, FdListView } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { toCsvLine } from '../../lib/csv'
import { formatMoney } from '../../lib/money'
import { periodText } from './fdText'
import { FdSectionTabs } from './sections'

/** Which register: each FD menu entry is one of these over the same list. */
export type RegisterKind = 'active' | 'premature' | 'matured' | 'soon'

const TABS: Record<RegisterKind, FdListView[]> = {
  active: ['ACTIVE', 'CLOSED', 'ALL'],
  premature: ['PREMATURE'],
  matured: ['MATURED', 'PAID'],
  soon: ['SOON'],
}
const WINDOWS = [7, 15, 30, 60, 90]
const CLOSED_VIEWS: FdListView[] = ['CLOSED', 'PREMATURE', 'PAID']

/** The FD registers: filters, totals, export, and the one action each register is for. */
export default function FdRegister({ kind }: { kind: RegisterKind }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { branch, can } = useSession()
  const schemes = useFdSchemes()
  const [view, setView] = useState<FdListView>(TABS[kind][0])
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')
  const [range, setRange] = useState<[Dayjs, Dayjs] | null>(null)
  const [scheme, setScheme] = useState<string | null>(null)
  const [mode, setMode] = useState<string | null>(null)
  const [openedBy, setOpenedBy] = useState<number | null>(null)
  const [days, setDays] = useState(30)
  const [cardPage, setCardPage] = useState(1)
  const phone = !Grid.useBreakpoint().md

  // Switching between registers keeps the component, so start each one fresh
  const [shownKind, setShownKind] = useState(kind)
  if (shownKind !== kind) {
    setShownKind(kind); setCardPage(1); setView(TABS[kind][0]); setQ(''); setTerm(''); setRange(null); setScheme(null); setMode(null); setOpenedBy(null)
  }

  const params = new URLSearchParams({ view, q: term, days: String(days) })
  if (range) { params.set('from', range[0].format('YYYY-MM-DD')); params.set('to', range[1].format('YYYY-MM-DD')) }
  if (scheme) params.set('scheme', scheme)
  if (mode) params.set('mode', mode)
  if (openedBy) params.set('openedBy', String(openedBy))
  const list = useQuery({ queryKey: ['fd', 'list', branch?.id, params.toString()], queryFn: () => api<FdList>(`/fd?${params}`) })
  const d = list.data
  const closedView = CLOSED_VIEWS.includes(view)
  const counts: Partial<Record<FdListView, number>> = { ACTIVE: d?.active, CLOSED: d?.closed, MATURED: d?.matured, SOON: d?.maturingSoon }
  // A filter can shorten the list under the page the phone was on
  const page = Math.min(cardPage, Math.max(1, Math.ceil((d?.items.length ?? 0) / 20)))
  const daysLeft = (r: FdListItem) => d ? dayjs(r.maturityDate).diff(dayjs(d.businessDate), 'day') : 0

  const exportCsv = () => {
    if (!d) return
    if (kind === 'premature') {
      const head = [t('fd.member'), t('fd.memberNo'), t('fd.fdNo'), t('fd.scheme'), t('fd.rate'), t('fd.principal'), t('fd.opens'), t('fd.closedOnCol'),
        t('fd.ce.heldDays'), t('fd.period'), t('fd.ce.wasDue'), t('fd.ce.interestEarned'), t('fd.ce.paid'), t('fd.paidInto'), t('fd.ce.closedBy')]
      const rows = d.items.map(r => [name(r.memberName, r.memberNameKn), r.memberNo, r.accountNo, name(r.schemeNameEn, r.schemeNameKn), Number(r.rate).toFixed(2),
        r.principal, dayjs(r.openedOn).format('DD-MM-YYYY'), r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : '', String(heldDays(r)), String(r.tenureDays),
        dayjs(r.maturityDate).format('DD-MM-YYYY'), r.interestPaid, r.paidAtClosure ?? '', viaText(r), r.closedBy ?? ''])
      download([head, ...rows])
      return
    }
    const head = [t('fd.member'), t('fd.memberNo'), t('fd.fdNo'), t('fd.opens'), t('fd.scheme'), t('fd.rate'), t('fd.principal'),
      t('fd.period'), t('fd.matures'), t('fd.maturityAmount'), t('fd.interestMode'), t('fd.status'), t('fd.closedOnCol'), t('fd.openedBy')]
    const rows = d.items.map(r => [name(r.memberName, r.memberNameKn), r.memberNo, r.accountNo, dayjs(r.openedOn).format('DD-MM-YYYY'),
      name(r.schemeNameEn, r.schemeNameKn), Number(r.rate).toFixed(2), r.principal, periodText(r.tenureDays, t),
      dayjs(r.maturityDate).format('DD-MM-YYYY'), r.maturityAmount, t(`fd.modes.${r.interestMode}`), statusText(r),
      r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : '', r.openedBy ?? ''])
    download([head, ...rows])
  }
  function download(lines: string[][]) {
    const csv = '\uFEFF' + lines.map(toCsvLine).join('\r\n') + '\r\n'
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    a.download = `fd-${view.toLowerCase()}-${dayjs().format('YYYY-MM-DD')}.csv`
    a.click()
  }

  function statusText(r: FdListItem) {
    if (r.status === 'CLOSED') return r.closureType === 'PREMATURE' ? t('fd.st.closedEarly') : t('fd.st.closedMaturity')
    return d && r.maturityDate <= d.businessDate ? t('fd.st.matured') : t('fd.st.running')
  }
  const statusTag = (r: FdListItem) => {
    const color = r.status === 'CLOSED' ? 'default' : d && r.maturityDate <= d.businessDate ? 'gold' : 'green'
    return <Tag color={color}>{statusText(r)}</Tag>
  }

  // Running FDs can be closed from the list: early (manager) before maturity, paid or renewed after it
  const action = (r: FdListItem) => {
    if (r.status !== 'ACTIVE' || !d || kind === 'soon') return null
    const go = (e: React.MouseEvent) => { e.stopPropagation(); nav(`/fd/${r.accountNo}?close=1`) }
    if (r.maturityDate <= d.businessDate)
      return can('txn.post') ? <Button size="small" type="primary" onClick={go}>{t('fd.payOrRenew')}</Button> : null
    return can('fd.close_early') && kind === 'active' ? <Button size="small" danger onClick={go}>{t('fd.closeEarly')}</Button> : null
  }
  const heldDays = (r: FdListItem) => r.closedOn ? dayjs(r.closedOn).diff(dayjs(r.openedOn), 'day') : 0
  const viaText = (r: FdListItem) => r.paidVia === 'CASH' ? t('fd.viaCash') : r.paidVia === 'FD' ? t('fd.viaFd', { no: r.paidToAccountNo }) : r.paidToAccountNo ?? ''
  const earlyTotals = kind === 'premature' && d ? {
    paid: d.items.reduce((a, r) => a + Number(r.paidAtClosure ?? 0), 0),
    interest: d.items.reduce((a, r) => a + Number(r.interestPaid), 0),
  } : null

  const memberCol = {
    title: t('fd.member'), render: (_: unknown, r: FdListItem) => (
      <div><Link to={`/members/${r.memberId}`} onClick={e => e.stopPropagation()}>{name(r.memberName, r.memberNameKn)}</Link>
        <div className="num small muted">{r.memberNo}</div></div>
    ),
  }
  const viewCol = {
    title: '', align: 'right' as const, render: (_: unknown, r: FdListItem) => (
      <Tooltip title={t('fd.view')}><Button size="small" shape="circle" icon={<EyeOutlined />} aria-label={t('fd.view')}
        onClick={e => { e.stopPropagation(); nav(`/fd/${r.accountNo}`) }} /></Tooltip>
    ),
  }
  const earlyColumns: ColumnsType<FdListItem> = [
    memberCol,
    { title: t('fd.fdNo'), render: (_, r) => <Link className="num" to={`/fd/${r.accountNo}`} onClick={e => e.stopPropagation()}>{r.accountNo}</Link> },
    { title: t('fd.scheme'), render: (_, r) => <div>{name(r.schemeNameEn, r.schemeNameKn)}<div className="num small muted">{Number(r.rate).toFixed(2)}%</div></div> },
    { title: t('fd.principal'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.principal)}</span> },
    { title: t('fd.opens'), responsive: ['xl'], render: (_, r) => <span className="num">{dayjs(r.openedOn).format('DD-MM-YYYY')}</span> },
    {
      title: t('fd.closedOnCol'), render: (_, r) => (
        <div><span className="num">{r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : ''}</span>
          <div className="small muted">{t('fd.ce.heldOf', { held: heldDays(r), total: r.tenureDays })}</div></div>
      ),
    },
    { title: t('fd.ce.wasDue'), responsive: ['xl'], render: (_, r) => <span className="num muted">{dayjs(r.maturityDate).format('DD-MM-YYYY')}</span> },
    { title: t('fd.ce.interestEarned'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.interestPaid)}</span> },
    { title: t('fd.ce.paid'), align: 'right', render: (_, r) => <strong className="num">{r.paidAtClosure !== null ? `₹ ${formatMoney(r.paidAtClosure)}` : ''}</strong> },
    { title: t('fd.paidInto'), responsive: ['xl'], render: (_, r) => <span className="num small">{viaText(r)}</span> },
    { title: t('fd.ce.closedBy'), responsive: ['xxl'], render: (_, r) => <span className="small">{r.closedBy}</span> },
    viewCol,
  ]

  const columns: ColumnsType<FdListItem> = [
    {
      title: t('fd.member'), render: (_, r) => (
        <div><Link to={`/members/${r.memberId}`} onClick={e => e.stopPropagation()}>{name(r.memberName, r.memberNameKn)}</Link>
          <div className="num small muted">{r.memberNo}</div></div>
      ),
    },
    { title: t('fd.fdNo'), render: (_, r) => <Link className="num" to={`/fd/${r.accountNo}`} onClick={e => e.stopPropagation()}>{r.accountNo}</Link> },
    { title: t('fd.opens'), responsive: ['xl'], render: (_, r) => <span className="num">{dayjs(r.openedOn).format('DD-MM-YYYY')}</span> },
    { title: t('fd.scheme'), render: (_, r) => <div>{name(r.schemeNameEn, r.schemeNameKn)}<div className="num small muted">{Number(r.rate).toFixed(2)}%</div></div> },
    { title: t('fd.principal'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.principal)}</span> },
    {
      title: t('fd.matures'), render: (_, r) => (
        <div><span className="num">{dayjs(r.maturityDate).format('DD-MM-YYYY')}</span><div className="small muted">{periodText(r.tenureDays, t)}</div></div>
      ),
    },
    { title: t('fd.maturityAmount'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.maturityAmount)}</span> },
    { title: t('fd.interestMode'), responsive: ['xl'], render: (_, r) => <span className="small">{t(`fd.modesShort.${r.interestMode}`)}</span> },
    ...(kind === 'soon' ? [{
      title: t('fd.daysLeft'), align: 'right' as const, responsive: ['xxl'] as Array<'xxl'>, render: (_: unknown, r: FdListItem) => {
        const n = daysLeft(r)
        return <Tag color={n <= 7 ? 'red' : n <= 15 ? 'orange' : 'blue'} className="num">{t('fd.days', { count: n })}</Tag>
      },
    }] : []),
    ...(closedView ? [{ title: t('fd.closedOnCol'), render: (_: unknown, r: FdListItem) => <span className="num">{r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : ''}</span> }] : []),
    { title: t('fd.status'), render: (_, r) => statusTag(r) },
    {
      title: '', align: 'right', render: (_, r) => (
        <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }}>
          {action(r)}
          <Tooltip title={t('fd.view')}><Button size="small" shape="circle" icon={<EyeOutlined />} aria-label={t('fd.view')}
            onClick={e => { e.stopPropagation(); nav(`/fd/${r.accountNo}`) }} /></Tooltip>
        </div>
      ),
    },
  ]

  return (
    <div className="page page-wide">
      <FdSectionTabs />
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t(`fd.reg.${kind}.title`)}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t(`fd.reg.${kind}.intro`)}
            {kind === 'premature' && <> <Link to="/fd">{t('fd.ce.howTo')}</Link></>}</p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          {kind === 'active' && can('settings.edit') && <Link to="/settings/fd-schemes"><Button>{t('fd.schemes')}</Button></Link>}
          {kind === 'active' && can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/fd/new')}>{t('fd.newFd')}</Button>}
        </div>
      </div>

      {kind === 'soon' && d && d.matured > 0 && (
        <Alert type="warning" showIcon style={{ marginTop: 16 }} title={t('fd.maturedWaiting', { count: d.matured })}
          action={<Button size="small" onClick={() => nav('/fd/matured')}>{t('fd.seeMatured')}</Button>} />
      )}

      {TABS[kind].length > 1 && (
        <Tabs activeKey={view} onChange={v => setView(v as FdListView)} style={{ marginTop: 8 }}
          items={TABS[kind].map(v => ({
            key: v, label: <span>{t(`fd.views.${v}`)}{counts[v] !== undefined && <span className="tab-count">{counts[v]}</span>}</span>,
          }))} />
      )}

      <div className="fd-filters" style={{ marginTop: TABS[kind].length > 1 ? 0 : 16 }}>
        {kind === 'soon' && (
          <Segmented value={days} onChange={v => setDays(Number(v))} aria-label={t('fd.window')}
            options={WINDOWS.map(n => ({ value: n, label: t('fd.days', { count: n }) }))} />
        )}
        <Input.Search placeholder={t('fd.search')} value={q} onChange={e => setQ(e.target.value)} onSearch={setTerm} allowClear
          style={{ width: 240 }} aria-label={t('fd.search')} />
        {kind !== 'soon' && (
          <DatePicker.RangePicker format="DD-MM-YYYY" value={range} onChange={v => setRange(v && v[0] && v[1] ? [v[0], v[1]] : null)}
            placeholder={closedView ? [t('fd.closedFrom'), t('fd.closedTo')] : [t('fd.openedFrom'), t('fd.openedTo')]} />
        )}
        <Select allowClear placeholder={t('fd.allSchemes')} value={scheme} onChange={setScheme} style={{ minWidth: 170 }} aria-label={t('fd.scheme')}
          options={(schemes.data ?? []).map(s => ({ value: s.code, label: name(s.nameEn, s.nameKn) }))} />
        <Select allowClear placeholder={t('fd.allModes')} value={mode} onChange={setMode} style={{ minWidth: 170 }} aria-label={t('fd.interestMode')}
          options={(['CUMULATIVE', 'MONTHLY', 'QUARTERLY'] as const).map(m => ({ value: m, label: t(`fd.modes.${m}`) }))} />
        <Select allowClear placeholder={t('fd.allUsers')} value={openedBy} onChange={setOpenedBy} style={{ minWidth: 150 }} aria-label={t('fd.openedBy')}
          options={(d?.makers ?? []).map(m => ({ value: m.id, label: m.name }))} />
        <Button icon={<DownloadOutlined />} disabled={!d?.items.length} onClick={exportCsv}>{t('fd.export')}</Button>
      </div>

      {d && (
        <div className="fd-total">
          <span>{t('fd.found', { count: d.count })}</span>
          <span>{t('fd.principal')} <strong className="num">₹ {formatMoney(d.totalPrincipal)}</strong></span>
          {earlyTotals ? (
            <>
              <span>{t('fd.ce.interestEarned')} <strong className="num">₹ {formatMoney(earlyTotals.interest.toFixed(2))}</strong></span>
              <span>{t('fd.ce.paid')} <strong className="num">₹ {formatMoney(earlyTotals.paid.toFixed(2))}</strong></span>
            </>
          ) : <span>{t('fd.maturityAmount')} <strong className="num">₹ {formatMoney(d.totalMaturity)}</strong></span>}
        </div>
      )}

      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} />}
      {phone ? (
        list.isLoading ? <Skeleton active /> : !d?.items.length ? <Empty description={t(`fd.reg.${kind}.empty`)} /> : (
          <div className="fd-cards">
            {d.items.slice((page - 1) * 20, page * 20).map(r => (
              <div key={r.accountNo} className="fd-card" role="link" tabIndex={0} onClick={() => nav(`/fd/${r.accountNo}`)}
                onKeyDown={e => { if (e.key === 'Enter') nav(`/fd/${r.accountNo}`) }}>
                <div className="fd-card-top">
                  <strong>{name(r.memberName, r.memberNameKn)}</strong>
                  <span className="num small muted">{r.accountNo}</span>
                </div>
                <div className="small muted">{name(r.schemeNameEn, r.schemeNameKn)} · <span className="num">{Number(r.rate).toFixed(2)}%</span> · {t(`fd.modesShort.${r.interestMode}`)}</div>
                <div className="fd-card-amounts">
                  <span>{t('fd.principal')}<br /><strong className="num">₹ {formatMoney(r.principal)}</strong></span>
                  <span style={{ textAlign: 'right' }}>{closedView ? t('fd.closedOnCol') : t('fd.matures')}<br />
                    <strong className="num">{dayjs(closedView && r.closedOn ? r.closedOn : r.maturityDate).format('DD-MM-YYYY')}</strong></span>
                </div>
                <div className="fd-card-foot">
                  <span>
                    {statusTag(r)}
                    {kind === 'soon' && <Tag color={daysLeft(r) <= 7 ? 'red' : daysLeft(r) <= 15 ? 'orange' : 'blue'}>{t('fd.days', { count: daysLeft(r) })}</Tag>}
                  </span>
                  {action(r)}
                </div>
              </div>
            ))}
            {d.items.length > 20 && <Pagination simple current={page} pageSize={20} total={d.items.length} onChange={setCardPage} style={{ justifySelf: 'center' }} />}
          </div>
        )
      ) : (
      <Card styles={{ body: { padding: 0 } }}>
        <Table<FdListItem> rowKey="accountNo" loading={list.isLoading} dataSource={d?.items} size="middle" scroll={{ x: 860 }}
          pagination={(d?.items.length ?? 0) > 50 ? { pageSize: 50, showSizeChanger: false } : false}
          onRow={r => ({ onClick: () => nav(`/fd/${r.accountNo}`), style: { cursor: 'pointer' } })}
          locale={{ emptyText: t(`fd.reg.${kind}.empty`) }} columns={kind === 'premature' ? earlyColumns : columns} />
      </Card>
      )}
    </div>
  )
}

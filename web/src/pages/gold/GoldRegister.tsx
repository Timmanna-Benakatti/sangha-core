import { DownloadOutlined, EyeOutlined, PlusOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Empty, Grid, Input, Pagination, Segmented, Select, Skeleton, Table, Tabs, Tag, Tooltip } from 'antd'
import type { ColumnsType } from 'antd/es/table'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useGoldSchemes } from '../../api/queries'
import type { GoldList, GoldListItem, GoldView } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { toCsvLine } from '../../lib/csv'
import { formatMoney } from '../../lib/money'
import { GOLD_PATHS } from './paths'

const TABS: GoldView[] = ['ACTIVE', 'PENDING', 'OVERDUE', 'SOON', 'CLOSED', 'ALL']
const WINDOWS = [7, 15, 30, 60]

/** The gold loan registers: running, waiting for sanction, overdue, due soon, closed. Each tab has its own menu entry and address. */
export default function GoldRegister({ view }: { view: GoldView }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { branch, can } = useSession()
  const schemes = useGoldSchemes()
  const phone = !Grid.useBreakpoint().md
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')
  const [range, setRange] = useState<[Dayjs, Dayjs] | null>(null)
  const [scheme, setScheme] = useState<string | null>(null)
  const [days, setDays] = useState(30)
  const [cardPage, setCardPage] = useState(1)

  const params = new URLSearchParams({ view, q: term, days: String(days) })
  if (range) { params.set('from', range[0].format('YYYY-MM-DD')); params.set('to', range[1].format('YYYY-MM-DD')) }
  if (scheme) params.set('scheme', scheme)
  const list = useQuery({ queryKey: ['gold', 'list', branch?.id, params.toString()], queryFn: () => api<GoldList>(`/gold?${params}`) })
  const d = list.data
  const counts: Partial<Record<GoldView, number>> = { ACTIVE: d?.active, PENDING: d?.pending, OVERDUE: d?.overdue, SOON: d?.dueSoon, CLOSED: d?.closed }
  const page = Math.min(cardPage, Math.max(1, Math.ceil((d?.items.length ?? 0) / 20)))
  const daysTo = (r: GoldListItem) => d && r.dueDate ? dayjs(r.dueDate).diff(dayjs(d.businessDate), 'day') : null
  const dateLabel = view === 'CLOSED' ? t('gold.closedFrom') : view === 'PENDING' ? t('gold.appliedFrom') : t('gold.sanctionedFrom')

  const statusTag = (r: GoldListItem) => {
    if (r.status === 'PENDING') return <Tag color="gold">{t('gold.st.PENDING')}</Tag>
    if (r.status === 'CLOSED') return <Tag>{t('gold.st.CLOSED')}</Tag>
    const n = daysTo(r)
    if (n !== null && n < 0) return <Tag color="red">{t('gold.overdueBy', { count: -n })}</Tag>
    if (n !== null && n <= 15) return <Tag color="orange">{t('gold.dueIn', { count: n })}</Tag>
    return <Tag color="green">{t('gold.st.ACTIVE')}</Tag>
  }

  const exportCsv = () => {
    if (!d) return
    const head = [t('fd.member'), t('fd.memberNo'), t('gold.loanNo'), t('gold.scheme'), t('gold.rate'), t('gold.sanctionedOn'), t('gold.dueOn'),
      t('gold.netWeight'), t('gold.packetNo'), t('gold.loanAmount'), t('gold.outstanding'), t('gold.interestPaid'), t('fd.status'), t('gold.closedOn')]
    const rows = d.items.map(r => [name(r.memberName, r.memberNameKn), r.memberNo, r.accountNo ?? '', name(r.schemeNameEn, r.schemeNameKn),
      Number(r.rate).toFixed(2), r.sanctionedOn ? dayjs(r.sanctionedOn).format('DD-MM-YYYY') : '', r.dueDate ? dayjs(r.dueDate).format('DD-MM-YYYY') : '',
      Number(r.netWeight).toFixed(3), r.packetNo ?? '', r.principal, r.outstanding, r.interestPaid, t(`gold.st.${r.status}`),
      r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : ''])
    const csv = '﻿' + [head, ...rows].map(toCsvLine).join('\r\n') + '\r\n'
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    a.download = `gold-loans-${view.toLowerCase()}-${dayjs().format('YYYY-MM-DD')}.csv`
    a.click()
  }

  const columns: ColumnsType<GoldListItem> = [
    {
      title: t('fd.member'), render: (_, r) => (
        <div><Link to={`/members/${r.memberId}`} onClick={e => e.stopPropagation()}>{name(r.memberName, r.memberNameKn)}</Link>
          <div className="num small muted">{r.memberNo}</div></div>
      ),
    },
    { title: t('gold.loanNo'), render: (_, r) => r.accountNo ? <span className="num">{r.accountNo}</span> : <span className="muted small">{t('gold.notYet')}</span> },
    {
      title: view === 'PENDING' ? t('gold.appliedOn') : t('gold.sanctionedOn'),
      render: (_, r) => <span className="num">{dayjs(r.sanctionedOn ?? r.appliedOn).format('DD-MM-YYYY')}</span>,
    },
    { title: t('gold.scheme'), responsive: ['xl'], render: (_, r) => <div>{name(r.schemeNameEn, r.schemeNameKn)}<div className="num small muted">{Number(r.rate).toFixed(2)}%</div></div> },
    { title: t('gold.gold'), align: 'right', render: (_, r) => <div><span className="num">{Number(r.netWeight).toFixed(3)} g</span>{r.packetNo && <div className="small muted num">{r.packetNo}</div>}</div> },
    { title: t('gold.loanAmount'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.principal)}</span> },
    { title: t('gold.outstanding'), align: 'right', render: (_, r) => <strong className="num">{r.status === 'ACTIVE' ? `₹ ${formatMoney(r.outstanding)}` : '—'}</strong> },
    view === 'CLOSED'
      ? { title: t('gold.closedOn'), render: (_, r) => <div><span className="num">{r.closedOn ? dayjs(r.closedOn).format('DD-MM-YYYY') : ''}</span>{r.releasedTo && <div className="small muted">{t('gold.returnedTo', { name: r.releasedTo })}</div>}</div> }
      : { title: t('gold.dueOn'), render: (_, r) => <span className="num">{r.dueDate ? dayjs(r.dueDate).format('DD-MM-YYYY') : '—'}</span> },
    { title: t('fd.status'), render: (_, r) => statusTag(r) },
    {
      title: '', align: 'right', render: (_, r) => (
        <Tooltip title={t('fd.view')}><Button size="small" shape="circle" icon={<EyeOutlined />} aria-label={t('fd.view')}
          onClick={e => { e.stopPropagation(); nav(`/gold/${r.id}`) }} /></Tooltip>
      ),
    },
  ]

  return (
    <div className="page page-wide">
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t(`gold.reg.${view}.title`)}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t(`gold.reg.${view}.intro`)}</p>
        </div>
        {can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/gold/new')}>{t('gold.newLoan')}</Button>}
      </div>

      {d && (d.todayGoldRate
        ? (
          <div className={`gold-rate-strip${d.todayRateDate && d.todayRateDate < d.businessDate ? ' is-old' : ''}`} style={{ marginTop: 12 }}>
            <SafetyCertificateOutlined />
            <span>{t('gold.rateToday')} <strong className="num">₹ {formatMoney(d.todayGoldRate)}</strong> {t('gold.perGram22')}</span>
            {d.todayRateDate && d.todayRateDate < d.businessDate && <Tag color="orange">{t('gold.rateFrom', { date: dayjs(d.todayRateDate).format('DD-MM-YYYY') })}</Tag>}
            <span className="muted small">{t('gold.inCustody', { grams: Number(d.activeNetWeight).toFixed(3), amount: formatMoney(d.activeOutstanding) })}</span>
          </div>
        )
        : <Alert type="error" showIcon style={{ marginTop: 12 }} title={t('gold.noRate')} />)}

      <Tabs activeKey={view} onChange={v => nav(GOLD_PATHS[v as GoldView])} style={{ marginTop: 8 }}
        items={TABS.map(v => ({
          key: v,
          label: <span>{t(`gold.views.${v}`)}{counts[v] !== undefined && <span className={`tab-count${v === 'OVERDUE' && (counts[v] ?? 0) > 0 ? ' is-alert' : ''}`}>{counts[v]}</span>}</span>,
        }))} />

      <div className="fd-filters">
        {view === 'SOON' && (
          <Segmented value={days} onChange={v => setDays(Number(v))} options={WINDOWS.map(n => ({ value: n, label: t('fd.days', { count: n }) }))} />
        )}
        <Input.Search placeholder={t('gold.search')} value={q} onChange={e => setQ(e.target.value)} onSearch={setTerm} allowClear style={{ width: 260 }} aria-label={t('gold.search')} />
        <DatePicker.RangePicker format="DD-MM-YYYY" value={range} onChange={v => setRange(v && v[0] && v[1] ? [v[0], v[1]] : null)}
          placeholder={[dateLabel, t('fd.openedTo')]} />
        <Select allowClear placeholder={t('fd.allSchemes')} value={scheme} onChange={setScheme} style={{ minWidth: 200 }} aria-label={t('gold.scheme')}
          options={(schemes.data ?? []).map(s => ({ value: s.code, label: name(s.nameEn, s.nameKn) }))} />
        <Button icon={<DownloadOutlined />} disabled={!d?.items.length} onClick={exportCsv}>{t('fd.export')}</Button>
      </div>

      {d && (
        <div className="fd-total">
          <span>{t('gold.found', { count: d.count })}</span>
          <span>{t('gold.loanAmount')} <strong className="num">₹ {formatMoney(d.totalPrincipal)}</strong></span>
          {view !== 'CLOSED' && view !== 'PENDING' && <span>{t('gold.outstanding')} <strong className="num">₹ {formatMoney(d.totalOutstanding)}</strong></span>}
          <span>{t('gold.gold')} <strong className="num">{Number(d.totalNetWeight).toFixed(3)} g</strong></span>
        </div>
      )}

      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} />}
      {phone ? (
        list.isLoading ? <Skeleton active /> : !d?.items.length ? <Empty description={t(`gold.reg.${view}.empty`)} /> : (
          <div className="fd-cards">
            {d.items.slice((page - 1) * 20, page * 20).map(r => (
              <div key={r.id} className="fd-card" role="link" tabIndex={0} onClick={() => nav(`/gold/${r.id}`)} onKeyDown={e => { if (e.key === 'Enter') nav(`/gold/${r.id}`) }}>
                <div className="fd-card-top"><strong>{name(r.memberName, r.memberNameKn)}</strong><span className="num small muted">{r.accountNo ?? t('gold.notYet')}</span></div>
                <div className="small muted">{name(r.schemeNameEn, r.schemeNameKn)} · <span className="num">{Number(r.netWeight).toFixed(3)} g</span>{r.packetNo ? ` · ${r.packetNo}` : ''}</div>
                <div className="fd-card-amounts">
                  <span>{t('gold.outstanding')}<br /><strong className="num">₹ {formatMoney(r.status === 'ACTIVE' ? r.outstanding : r.principal)}</strong></span>
                  <span style={{ textAlign: 'right' }}>{t('gold.dueOn')}<br /><strong className="num">{r.dueDate ? dayjs(r.dueDate).format('DD-MM-YYYY') : '—'}</strong></span>
                </div>
                <div className="fd-card-foot">{statusTag(r)}</div>
              </div>
            ))}
            {d.items.length > 20 && <Pagination simple current={page} pageSize={20} total={d.items.length} onChange={setCardPage} style={{ justifySelf: 'center' }} />}
          </div>
        )
      ) : (
        <Card styles={{ body: { padding: 0 } }}>
          <Table<GoldListItem> rowKey="id" loading={list.isLoading} dataSource={d?.items} size="middle" scroll={{ x: 860 }}
            pagination={(d?.items.length ?? 0) > 50 ? { pageSize: 50, showSizeChanger: false } : false}
            onRow={r => ({ onClick: () => nav(`/gold/${r.id}`), style: { cursor: 'pointer' } })}
            locale={{ emptyText: t(`gold.reg.${view}.empty`) }} columns={columns} />
        </Card>
      )}
    </div>
  )
}

import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Button, Input, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { LnList, LnListItem } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'

const VIEWS = { ACTIVE: '/loans', PENDING: '/loans/pending', OVERDUE: '/loans/overdue', NPA: '/loans/npa', CLOSED: '/loans/closed', ALL: '/loans/all' } as const
type View = keyof typeof VIEWS

/** Member loans by state: waiting for sanction, running, overdue (most behind first), NPA, closed. */
export default function LoanRegister() {
  const { t } = useTranslation()
  const name = useLocalName()
  const nav = useNavigate()
  const { can } = useSession()
  const { pathname } = useLocation()
  const view = ((Object.entries(VIEWS) as [View, string][]).find(([, p]) => p === pathname)?.[0] ?? 'ACTIVE')
  const [q, setQ] = useState('')
  const list = useQuery({ queryKey: ['loans', 'list', view, q], queryFn: () => api<LnList>(`/loans?view=${view}${q ? `&q=${encodeURIComponent(q)}` : ''}`), placeholderData: p => p })
  const d = list.data
  const counts: Record<View, number | undefined> = { ACTIVE: d?.active, PENDING: d?.pending, OVERDUE: d?.overdue, NPA: d?.npa, CLOSED: d?.closed, ALL: undefined }
  const stateOf = (i: LnListItem) => i.status === 'PENDING' ? <Tag color="gold">{t('ln.st.PENDING')}</Tag> : i.status !== 'ACTIVE' ? <Tag>{t(`ln.st.${i.status}`)}</Tag>
    : i.daysOverdue > 90 ? <Tag color="red">{t('ln.st.NPA')}</Tag> : i.emisOverdue > 0 ? <Tag color="volcano">{t('ln.daysLate', { count: i.daysOverdue })}</Tag> : <Tag color="green">{t('ln.st.REGULAR')}</Tag>
  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <div style={{ flex: 1 }}>
          <h1 className="page-title" style={{ margin: 0 }}>{t('ln.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t(`ln.viewHint.${view}`)}</p>
        </div>
        {can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/loans/new')}>{t('ln.newTitle')}</Button>}
      </div>
      <Tabs activeKey={view} onChange={k => nav(VIEWS[k as View])}
        items={(Object.keys(VIEWS) as View[]).map(k => ({ key: k, label: <span>{t(`ln.views.${k}`)}{counts[k] !== undefined && <Tag style={{ marginLeft: 6 }}>{counts[k]}</Tag>}</span> }))} />
      <Input.Search allowClear placeholder={t('ln.search')} style={{ maxWidth: 340, marginBottom: 12 }} onSearch={setQ} />
      {d && <div className="fd-totals"><span>{t('dl.count', { count: d.count })}</span><span>{t('ln.outstanding')} <strong className="num">₹ {formatMoney(d.totalOutstanding)}</strong></span>
        {Number(d.totalOverdue) > 0 && <span>{t('ln.overdueTotal')} <strong className="num debit">₹ {formatMoney(d.totalOverdue)}</strong></span>}</div>}
      <Table rowKey="id" loading={list.isLoading} dataSource={d?.items ?? []} scroll={{ x: 1000 }} pagination={{ pageSize: 50, hideOnSinglePage: true }}
        onRow={i => ({ onClick: () => nav(`/loans/${i.id}`), style: { cursor: 'pointer' } })} locale={{ emptyText: t(`ln.empty.${view}`) }}
        columns={[
          { title: t('rd.member'), render: (_, i) => <><Link to={`/members/${i.memberId}`} onClick={e => e.stopPropagation()}>{name(i.memberName, i.memberNameKn)}</Link><div className="muted small num">{i.memberNo}</div><div className="small num xs-only">{i.accountNo ?? `#${i.id}`}</div></> },
          { title: t('dl.no'), responsive: ['sm'], render: (_, i) => <span className="num">{i.accountNo ?? `#${i.id}`}<div className="muted small">{i.schemeCode}</div></span> },
          { title: t('ln.amount'), align: 'right', responsive: ['md'], render: (_, i) => <span className="num">₹ {formatMoney(i.amount)}<div className="muted small">{t('ln.emiShort', { emi: formatMoney(i.emi), months: i.months })}</div></span> },
          { title: t('ln.outstanding'), align: 'right', render: (_, i) => <strong className="num">₹ {formatMoney(i.outstanding)}</strong> },
          { title: t('ln.dueNow'), align: 'right', render: (_, i) => Number(i.dueNow) > 0 && i.emisOverdue > 0 ? <span className="num debit">₹ {formatMoney(i.dueNow)}</span> : '—' },
          { title: t('ln.sureties'), dataIndex: 'sureties', responsive: ['lg'], render: v => <span className="small">{v}</span> },
          { title: t('ln.lastEmiCol'), responsive: ['md'], render: (_, i) => i.lastDue ? <span className="num">{dayjs(i.lastDue).format('DD-MM-YYYY')}</span> : '—' },
          { title: '', render: (_, i) => stateOf(i) },
        ]} />
    </div>
  )
}

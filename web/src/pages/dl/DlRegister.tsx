import { useQuery } from '@tanstack/react-query'
import { Input, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { DlList } from '../../api/types'
import { useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'

const VIEWS = { ACTIVE: '/dl', OVERDUE: '/dl/overdue', CLOSED: '/dl/closed', ALL: '/dl/all' } as const
type View = keyof typeof VIEWS

/** Loans against deposits: running, past due, closed. New loans start from the FD or RD page. */
export default function DlRegister() {
  const { t } = useTranslation()
  const name = useLocalName()
  const nav = useNavigate()
  const { pathname } = useLocation()
  const view = ((Object.entries(VIEWS) as [View, string][]).find(([, p]) => p === pathname)?.[0] ?? 'ACTIVE')
  const [q, setQ] = useState('')
  const list = useQuery({ queryKey: ['dl', 'list', view, q], queryFn: () => api<DlList>(`/dl?view=${view}${q ? `&q=${encodeURIComponent(q)}` : ''}`), placeholderData: p => p })
  const d = list.data
  const counts: Record<View, number | undefined> = { ACTIVE: d?.active, OVERDUE: d?.overdue, CLOSED: d?.closed, ALL: undefined }
  return (
    <div className="page page-wide">
      <h1 className="page-title" style={{ marginBottom: 4 }}>{t('dl.title')}</h1>
      <p className="muted" style={{ marginTop: 0 }}>{t('dl.registerHint')}</p>
      <Tabs activeKey={view} onChange={k => nav(VIEWS[k as View])}
        items={(Object.keys(VIEWS) as View[]).map(k => ({ key: k, label: <span>{t(`dl.views.${k}`)}{counts[k] !== undefined && <Tag style={{ marginLeft: 6 }}>{counts[k]}</Tag>}</span> }))} />
      <Input.Search allowClear placeholder={t('dl.search')} style={{ maxWidth: 340, marginBottom: 12 }} onSearch={setQ} />
      {d && <div className="fd-totals"><span>{t('dl.count', { count: d.count })}</span><span>{t('dl.outstanding')} <strong className="num">₹ {formatMoney(d.totalOutstanding)}</strong></span></div>}
      <Table rowKey="id" loading={list.isLoading} dataSource={d?.items ?? []} scroll={{ x: 900 }} pagination={{ pageSize: 50, hideOnSinglePage: true }}
        onRow={i => ({ onClick: () => nav(`/dl/${i.id}`), style: { cursor: 'pointer' } })} locale={{ emptyText: t(`dl.empty.${view}`) }}
        columns={[
          { title: t('rd.member'), render: (_, i) => <><Link to={`/members/${i.memberId}`} onClick={e => e.stopPropagation()}>{name(i.memberName, i.memberNameKn)}</Link><div className="muted small num">{i.memberNo}</div></> },
          { title: t('dl.no'), dataIndex: 'accountNo', render: v => <span className="num">{v}</span> },
          { title: t('dl.security'), render: (_, i) => <span className="num">{i.depositAccountNo}<div className="muted small">{t(i.depositKind === 'FIXED' ? 'dl.fd' : i.depositKind === 'PIGMY' ? 'dl.pg' : 'dl.rd')}</div></span> },
          { title: t('dl.loanAmount'), align: 'right', render: (_, i) => <span className="num">₹ {formatMoney(i.principal)}<div className="muted small">{Number(i.rate).toFixed(2)}%</div></span> },
          { title: t('dl.outstanding'), align: 'right', render: (_, i) => <strong className="num">₹ {formatMoney(i.outstanding)}</strong> },
          { title: t('dl.dueOn'), render: (_, i) => <span className="num">{dayjs(i.dueDate).format('DD-MM-YYYY')}</span> },
          {
            title: '', render: (_, i) => i.status === 'CLOSED' ? <Tag>{t(i.closedBy === 'DEPOSIT' ? 'dl.st.FROM_DEPOSIT' : 'dl.st.REPAID')}</Tag>
              : dayjs(i.dueDate).isBefore(dayjs(d?.businessDate)) ? <Tag color="red">{t('dl.st.OVERDUE')}</Tag> : <Tag color="green">{t('dl.st.ACTIVE')}</Tag>,
          },
        ]} />
    </div>
  )
}

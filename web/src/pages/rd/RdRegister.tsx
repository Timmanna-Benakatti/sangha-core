import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Input, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { RdList, RdListItem, RdViewKind } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { RD_PATHS } from './paths'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** Recurring deposits by state: running, instalments due, stopped, matured, closed. */
export default function RdRegister() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { pathname } = useLocation()
  const { can } = useSession()
  const view = (Object.entries(RD_PATHS).find(([, p]) => p === pathname)?.[0] ?? 'ACTIVE') as RdViewKind
  const [q, setQ] = useState('')
  const list = useQuery({
    queryKey: ['rd', 'list', view, q],
    queryFn: () => api<RdList>(`/rd?view=${view}${q ? `&q=${encodeURIComponent(q)}` : ''}`),
    placeholderData: p => p,
  })
  const d = list.data
  const counts: Record<RdViewKind, number | undefined> = { ACTIVE: d?.active, DUE: d?.due, DEFAULT: d?.defaulted, MATURED: d?.matured, CLOSED: d?.closed, ALL: undefined }
  const statusOf = (i: RdListItem) => i.status === 'CLOSED' ? <Tag>{t('rd.st.CLOSED')}</Tag>
    : dayjs(i.maturityDate).isAfter(dayjs(d?.businessDate)) ? (i.blocked ? <Tag color="red">{t('rd.st.STOPPED')}</Tag>
      : i.missed > 0 ? <Tag color="gold">{t('rd.st.DUE', { count: i.missed })}</Tag> : <Tag color="green">{t('rd.st.ON_TIME')}</Tag>)
      : <Tag color="blue">{t('rd.st.MATURED')}</Tag>

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <div style={{ flex: 1 }}>
          <h1 className="page-title" style={{ margin: 0 }}>{t('rd.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t(`rd.viewHint.${view}`)}</p>
        </div>
        {can('txn.post') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/rd/new')}>{t('rd.newTitle')}</Button>}
      </div>
      <Tabs activeKey={view} onChange={k => nav(RD_PATHS[k as RdViewKind])}
        items={(Object.keys(RD_PATHS) as RdViewKind[]).map(k => ({ key: k, label: <span>{t(`rd.views.${k}`)}{counts[k] !== undefined && <Tag style={{ marginLeft: 6 }}>{counts[k]}</Tag>}</span> }))} />
      <Input.Search allowClear placeholder={t('rd.search')} style={{ maxWidth: 340, marginBottom: 12 }} onSearch={setQ} />
      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} />}
      {d && (
        <div className="fd-totals">
          <span>{t('rd.count', { count: d.count })}</span>
          <span>{t('rd.balanceTotal')} <strong className="num">{rs(d.totalBalance)}</strong></span>
          {view === 'ACTIVE' && <span>{t('rd.monthly')} <strong className="num">{rs(d.monthlyCollection)}</strong></span>}
        </div>
      )}
      <Table rowKey="accountNo" loading={list.isLoading} dataSource={d?.items ?? []} scroll={{ x: 860 }} pagination={{ pageSize: 50, hideOnSinglePage: true }}
        onRow={i => ({ onClick: () => nav(`/rd/${i.accountNo}`), style: { cursor: 'pointer' } })} locale={{ emptyText: t(`rd.empty.${view}`) }}
        columns={[
          { title: t('rd.member'), render: (_, i) => <><Link to={`/members/${i.memberId}`} onClick={e => e.stopPropagation()}>{name(i.memberName, i.memberNameKn)}</Link><div className="muted small num">{i.memberNo}</div></> },
          { title: t('rd.no'), dataIndex: 'accountNo', render: v => <span className="num">{v}</span> },
          { title: t('rd.everyMonth'), align: 'right', render: (_, i) => <span className="num">{rs(i.instalment)}<div className="muted small">{Number(i.rate).toFixed(2)}%</div></span> },
          { title: t('rd.paidSoFar'), align: 'center', render: (_, i) => <span className="num">{i.instalmentsPaid} / {i.months}</span> },
          { title: t('rd.balance'), align: 'right', render: (_, i) => <strong className="num">{rs(i.balance)}</strong> },
          { title: t('rd.maturityDate'), render: (_, i) => <span className="num">{dayjs(i.maturityDate).format('DD-MM-YYYY')}<div className="muted small">{rs(i.maturityAmount)}</div></span> },
          { title: t('rd.status'), render: (_, i) => statusOf(i) },
        ]} />
    </div>
  )
}

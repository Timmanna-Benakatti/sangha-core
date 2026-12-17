import { PlusOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Input, Select, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { PG_PATHS, type PgAgent, type PgList, type PgListItem, type PgViewKind } from './types'
import { PigmySectionTabs } from './sections'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** Pigmy accounts: running, not collected lately, matured, closed. */
export default function PigmyRegister() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { pathname } = useLocation()
  const { can } = useSession()
  const view = (Object.entries(PG_PATHS).find(([, p]) => p === pathname)?.[0] ?? 'ACTIVE') as PgViewKind
  const [q, setQ] = useState('')
  const [params] = useSearchParams()
  const [agent, setAgent] = useState<number | undefined>(params.get('agent') ? Number(params.get('agent')) : undefined)
  const agents = useQuery({ queryKey: ['pg-agents'], queryFn: () => api<PgAgent[]>('/pigmy/agents') })
  const list = useQuery({
    queryKey: ['pigmy', 'list', view, q, agent],
    queryFn: () => api<PgList>(`/pigmy?view=${view}${q ? `&q=${encodeURIComponent(q)}` : ''}${agent ? `&agentId=${agent}` : ''}`),
    placeholderData: p => p,
  })
  const d = list.data
  const counts: Record<PgViewKind, number | undefined> = { ACTIVE: d?.active, IDLE: d?.idle, MATURED: d?.matured, CLOSED: d?.closed, ALL: undefined }
  const statusOf = (i: PgListItem) => i.status === 'CLOSED' ? <Tag>{t('pg.st.CLOSED')}</Tag>
    : !dayjs(i.maturityDate).isAfter(dayjs(d?.businessDate)) ? <Tag color="blue">{t('pg.st.MATURED')}</Tag>
    : i.daysSinceCollection >= 7 ? <Tag color="gold">{t('pg.st.IDLE', { count: i.daysSinceCollection })}</Tag>
    : <Tag color="green">{t('pg.st.ACTIVE')}</Tag>

  return (
    <div className="page page-wide">
      <PigmySectionTabs />
      <div className="voucher-actions">
        <div style={{ flex: 1 }}>
          <h1 className="page-title" style={{ margin: 0 }}>{t('pg.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t(`pg.viewHint.${view}`)}</p>
        </div>
        {can('account.open') && <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/pigmy/new')}>{t('pg.newTitle')}</Button>}
      </div>
      <Tabs activeKey={view} onChange={k => nav(PG_PATHS[k as PgViewKind])}
        items={(Object.keys(PG_PATHS) as PgViewKind[]).map(k => ({ key: k, label: <span>{t(`pg.views.${k}`)}{counts[k] !== undefined && <Tag style={{ marginLeft: 6 }}>{counts[k]}</Tag>}</span> }))} />
      <div className="fd-filters">
        <Input.Search allowClear placeholder={t('rd.search')} style={{ maxWidth: 340 }} onSearch={setQ} />
        <Select allowClear placeholder={t('pg.allAgents')} style={{ minWidth: 200 }} value={agent} onChange={setAgent}
          options={(agents.data ?? []).map(a => ({ value: a.id, label: a.fullName }))} />
      </div>
      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} />}
      {d && (
        <div className="fd-totals">
          <span>{t('pg.count', { count: d.count })}</span>
          <span>{t('rd.balanceTotal')} <strong className="num">{rs(d.totalBalance)}</strong></span>
        </div>
      )}
      <Table rowKey="accountNo" loading={list.isLoading} dataSource={d?.items ?? []} scroll={{ x: 'max-content' }} pagination={{ pageSize: 50, hideOnSinglePage: true }}
        onRow={i => ({ onClick: () => nav(`/pigmy/${i.accountNo}`), style: { cursor: 'pointer' } })} locale={{ emptyText: t(`pg.empty.${view}`) }}
        columns={[
          { title: t('rd.member'), render: (_, i) => <><Link to={`/members/${i.memberId}`} onClick={e => e.stopPropagation()}>{name(i.memberName, i.memberNameKn)}</Link><div className="muted small num">{i.memberNo}</div><div className="small num xs-only">{i.accountNo}</div></> },
          { title: t('rd.no'), dataIndex: 'accountNo', responsive: ['sm'], render: v => <span className="num">{v}</span> },
          { title: t('pg.agent'), dataIndex: 'agentName', responsive: ['md'] },
          { title: t('pg.daily'), align: 'right', responsive: ['md'], render: (_, i) => <span className="num">{rs(i.dailyAmount)}</span> },
          { title: t('rd.balance'), align: 'right', render: (_, i) => <strong className="num">{rs(i.balance)}</strong> },
          { title: t('pg.lastCollected'), responsive: ['sm'], render: (_, i) => <span className="num">{i.lastCollectedOn ? dayjs(i.lastCollectedOn).format('DD-MM-YYYY') : t('pg.never')}</span> },
          { title: t('rd.maturityDate'), responsive: ['lg'], render: (_, i) => <span className="num">{dayjs(i.maturityDate).format('DD-MM-YYYY')}</span> },
          { title: t('rd.status'), render: (_, i) => statusOf(i) },
        ]} />
    </div>
  )
}

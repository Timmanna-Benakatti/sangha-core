import { DollarOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, Table, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { FdList as FdListData, FdListItem } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'

const VIEWS = ['ACTIVE', 'SOON', 'MATURED', 'CLOSED'] as const

/** Fixed deposits of the branch: what is running, what matures soon, what is due, and the interest run. */
export default function FdList() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { branch, can } = useSession()
  const [view, setView] = useState<(typeof VIEWS)[number]>('ACTIVE')
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')
  const list = useQuery({
    queryKey: ['fd', 'list', branch?.id, view, term],
    queryFn: () => api<FdListData>(`/fd?view=${view}&q=${encodeURIComponent(term)}`),
  })
  const d = list.data
  const run = useMutation({
    mutationFn: () => api<{ deposits: number; amount: string }>('/fd/payouts/run', { method: 'POST' }),
    onSuccess: r => { message.success(t('fd.runDone', { count: r.deposits, amount: formatMoney(r.amount) })); void qc.invalidateQueries({ queryKey: ['fd'] }) },
    onError: e => message.error(errorText(e)),
  })
  const counts: Record<string, number> = { ACTIVE: d?.active ?? 0, SOON: d?.maturingSoon ?? 0, MATURED: d?.matured ?? 0, CLOSED: d?.closed ?? 0 }

  return (
    <div className="page page-wide">
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('fd.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t('fd.listIntro')}</p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          {can('settings.edit') && <Link to="/settings/fd-schemes"><Button>{t('fd.schemes')}</Button></Link>}
          <Button type="primary" icon={<PlusOutlined />} onClick={() => nav('/members')}>{t('fd.openFromMember')}</Button>
        </div>
      </div>

      {d && (
        <div className="ledger-strip" style={{ marginTop: 16 }}>
          <div><span>{t('fd.activeCount')}</span><strong className="num">{d.active}</strong></div>
          <div><span>{t('fd.activePrincipal')}</span><strong className="num">₹ {formatMoney(d.activePrincipal)}</strong></div>
          <div><span>{t('fd.maturingSoon')}</span><strong className="num">{d.maturingSoon}</strong></div>
          <div className={d.payoutsDue ? 'closing' : ''}>
            <span>{t('fd.payoutsDue')}</span>
            <strong className="num">{d.payoutsDue} · ₹ {formatMoney(d.payoutsDueAmount)}</strong>
            {d.payoutsDue > 0 && can('txn.approve') && (
              <Button size="small" type="primary" icon={<DollarOutlined />} loading={run.isPending} style={{ justifySelf: 'start', marginTop: 4 }}
                onClick={() => modal.confirm({ title: t('fd.runTitle'), content: t('fd.runBody', { count: d.payoutsDue, amount: formatMoney(d.payoutsDueAmount) }),
                  okText: t('fd.runOk'), onOk: () => run.mutateAsync() })}>{t('fd.runOk')}</Button>
            )}
          </div>
        </div>
      )}

      <Tabs activeKey={view} onChange={v => setView(v as typeof view)}
        items={VIEWS.map(v => ({ key: v, label: <span>{t(`fd.views.${v}`)}<span className="tab-count">{counts[v]}</span></span> }))} />
      <Input.Search placeholder={t('fd.search')} value={q} onChange={e => setQ(e.target.value)} onSearch={setTerm} allowClear enterButton={t('common.search')}
        style={{ maxWidth: 420, marginBottom: 12 }} />
      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} />}
      <Card styles={{ body: { padding: 0 } }}>
        <Table<FdListItem> rowKey="accountNo" loading={list.isLoading} dataSource={d?.items} size="middle" scroll={{ x: 900 }}
          pagination={(d?.items.length ?? 0) > 50 ? { pageSize: 50 } : false}
          onRow={r => ({ onClick: () => nav(`/fd/${r.accountNo}`), style: { cursor: 'pointer' } })}
          locale={{ emptyText: t('fd.empty') }}
          columns={[
            { title: t('fd.fdNo'), render: (_, r) => <Link className="num" to={`/fd/${r.accountNo}`} onClick={e => e.stopPropagation()}>{r.accountNo}</Link> },
            { title: t('fd.depositor'), render: (_, r) => <div>{r.memberName}<div className="num small muted">{r.memberNo}</div></div> },
            { title: t('fd.scheme'), render: (_, r) => name(r.schemeNameEn, r.schemeNameKn) },
            { title: t('fd.principal'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.principal)}</span> },
            { title: t('fd.rate'), align: 'right', render: (_, r) => <span className="num">{Number(r.rate).toFixed(2)}%</span> },
            { title: t('fd.opens'), render: (_, r) => <span className="num">{dayjs(r.openedOn).format('DD-MM-YYYY')}</span> },
            {
              title: t('fd.matures'), render: (_, r) => r.status === 'CLOSED'
                ? <span className="muted num">{t('fd.closedOn', { date: dayjs(r.closedOn).format('DD-MM-YYYY') })}</span>
                : <span className="num">{dayjs(r.maturityDate).format('DD-MM-YYYY')}</span>,
            },
            { title: t('fd.maturityAmount'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.maturityAmount)}</span> },
            { title: '', render: (_, r) => r.interestMode !== 'CUMULATIVE' ? <Tag>{t(`fd.modes.${r.interestMode}`)}</Tag> : null },
          ]} />
      </Card>
    </div>
  )
}

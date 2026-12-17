import { DollarOutlined, HistoryOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Table } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { FdPayoutDue } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { FdSectionTabs } from './sections'

/** Monthly and quarterly FD interest that has fallen due, and paying it into the members' savings in one go. */
export default function FdPayouts() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { branch, can } = useSession()
  const session = useBranchSession()
  const day = session.data?.day?.businessDate
  const due = useQuery({ queryKey: ['fd', 'due', branch?.id], queryFn: () => api<FdPayoutDue[]>('/fd/payouts/due') })
  const rows = due.data ?? []
  const total = rows.reduce((s, r) => s + Number(r.amount), 0)
  const run = useMutation({
    mutationFn: () => api<{ deposits: number; amount: string }>('/fd/payouts/run', { method: 'POST' }),
    onSuccess: r => { message.success(t('fd.runDone', { count: r.deposits, amount: formatMoney(r.amount) })); void qc.invalidateQueries({ queryKey: ['fd'] }) },
    onError: e => message.error(errorText(e)),
  })

  return (
    <div className="page page-wide">
      <FdSectionTabs />
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('fd.reg.payouts.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t('fd.reg.payouts.intro')}</p>
        </div>
        <Link to="/fd/payout-log"><Button icon={<HistoryOutlined />}>{t('fd.reg.log.title')}</Button></Link>
      </div>

      <div className="fd-total" style={{ marginTop: 16 }}>
        <span>{day ? t('fd.dueAsOf', { date: dayjs(day).format('DD-MM-YYYY') }) : t('fd.reg.payouts.title')}</span>
        <span>{t('fd.found', { count: rows.length })}</span>
        <span>{t('fd.interest')} <strong className="num">₹ {formatMoney(total.toFixed(2))}</strong></span>
      </div>

      {rows.length > 0 && (can('txn.approve')
        ? (
          <Button type="primary" size="large" icon={<DollarOutlined />} loading={run.isPending} style={{ marginBottom: 12 }}
            onClick={() => modal.confirm({
              title: t('fd.runTitle'), content: t('fd.runBody', { count: rows.length, amount: formatMoney(total.toFixed(2)) }),
              okText: t('fd.runOk'), onOk: () => run.mutateAsync(),
            })}>
            {t('fd.payAll', { amount: formatMoney(total.toFixed(2)) })}
          </Button>
        )
        : <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('fd.managerPays')} />)}

      {due.isError && <Alert type="error" showIcon title={errorText(due.error)} />}
      <Card styles={{ body: { padding: 0 } }}>
        <Table<FdPayoutDue> rowKey="accountNo" loading={due.isLoading} dataSource={rows} size="middle" scroll={{ x: 800 }}
          pagination={rows.length > 50 ? { pageSize: 50 } : false}
          onRow={r => ({ onClick: () => nav(`/fd/${r.accountNo}`), style: { cursor: 'pointer' } })}
          locale={{ emptyText: t('fd.reg.payouts.empty') }}
          columns={[
            { title: t('fd.member'), render: (_, r) => <div>{r.memberName}<div className="num small muted">{r.memberNo}</div></div> },
            { title: t('fd.fdNo'), render: (_, r) => <Link className="num" to={`/fd/${r.accountNo}`} onClick={e => e.stopPropagation()}>{r.accountNo}</Link> },
            { title: t('fd.howOften'), render: (_, r) => t(`fd.modesShort.${r.interestMode}`) },
            {
              title: t('fd.periodCol'), render: (_, r) => (
                <div><span className="num">{dayjs(r.periodFrom).format('DD-MM-YYYY')} – {dayjs(r.periodTo).format('DD-MM-YYYY')}</span>
                  {r.periods > 1 && <div className="small muted">{t('fd.periods', { count: r.periods })}</div>}</div>
              ),
            },
            { title: t('fd.paidInto'), render: (_, r) => <span className="num">{r.payoutAccountNo}</span> },
            { title: t('fd.interest'), align: 'right', render: (_, r) => <strong className="num">₹ {formatMoney(r.amount)}</strong> },
          ]} />
      </Card>
    </div>
  )
}

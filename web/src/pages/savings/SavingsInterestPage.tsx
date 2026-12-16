import { CheckCircleOutlined, EyeOutlined, RollbackOutlined, SettingOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Drawer, Empty, Input, Modal, Select, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { InterestLine, InterestPreview, InterestRun, InterestRunDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`
const month = (m: string) => dayjs(m).format('MMM YYYY')

/** Accounts with the lowest balance of each month and the interest, shared by the preview and a past run. */
function LinesTable({ lines, months }: { lines: InterestLine[]; months: string[] }) {
  const { t } = useTranslation()
  const name = useLocalName()
  return (
    <Table rowKey="accountNo" size="small" dataSource={lines} pagination={lines.length > 50 ? { pageSize: 50 } : false}
      scroll={{ x: 520 + months.length * 120 }} locale={{ emptyText: t('sbi.noAccounts') }}
      columns={[
        {
          title: t('sbi.account'), fixed: 'left', width: 220, sorter: (a, b) => a.accountNo.localeCompare(b.accountNo),
          render: (_, l) => <><Link to={`/members/${l.memberId}`}>{name(l.memberName, l.memberNameKn)}</Link>{l.senior && <Tag color="gold" style={{ marginLeft: 6 }}>{t('sbi.senior')}</Tag>}
            <div className="muted small num">{l.accountNo} · {l.memberNo}</div></>,
        },
        ...months.map(m => ({
          title: <span>{month(m)}<div className="muted small" style={{ fontWeight: 400 }}>{t('sbi.lowest')}</div></span>, align: 'right' as const, width: 120,
          render: (_: unknown, l: InterestLine) => {
            const x = l.months.find(y => y.month === m)
            return x ? <span className="num" title={`${Number(x.rate).toFixed(2)}% → ₹ ${formatMoney(x.interest)}`}>{formatMoney(x.minBalance)}</span> : '—'
          },
        })),
        { title: t('sbi.balanceNow'), align: 'right', width: 130, render: (_, l) => <span className="num muted">{formatMoney(l.balance)}</span> },
        {
          title: t('sbi.interest'), align: 'right', width: 120, fixed: 'right', sorter: (a, b) => Number(a.interest) - Number(b.interest),
          render: (_, l) => Number(l.interest) > 0 ? <strong className="num">{rs(l.interest)}</strong> : <span className="muted">—</span>,
        },
      ]} />
  )
}

/** A past run: its accounts, and taking it back when it is the latest. */
function RunDrawer({ id, onClose }: { id: number | null; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const [reason, setReason] = useState('')
  const [asking, setAsking] = useState(false)
  const run = useQuery({ queryKey: ['sb-interest', 'run', id], queryFn: () => api<InterestRunDetail>(`/savings/interest/runs/${id}`), enabled: id !== null })
  const reverse = useMutation({
    mutationFn: () => api<InterestRunDetail>(`/savings/interest/runs/${id}/reverse`, { body: { reason } }),
    onSuccess: () => { message.success(t('sbi.reversedOk')); setAsking(false); setReason(''); void qc.invalidateQueries({ queryKey: ['sb-interest'] }) },
    onError: e => message.error(errorText(e)),
  })
  const d = run.data
  const months = d ? [...new Set(d.lines.flatMap(l => l.months.map(m => m.month)))].sort() : []
  return (
    <Drawer open={id !== null} onClose={onClose} width={Math.min(1100, window.innerWidth)} destroyOnHidden
      title={d ? t('sbi.runTitle', { from: month(d.run.periodFrom), to: month(d.run.periodTo) }) : ''}
      extra={d?.canReverse && <Button danger icon={<RollbackOutlined />} onClick={() => setAsking(true)}>{t('sbi.reverse')}</Button>}>
      {!d ? <Skeleton active /> : (
        <>
          {d.run.status === 'REVERSED' && <Alert type="warning" showIcon style={{ marginBottom: 12 }}
            title={t('sbi.reversedBy', { name: d.run.reversedBy, date: dayjs(d.run.reversedAt).format('DD-MM-YYYY') })} description={d.run.reverseReason} />}
          <dl className="fd-quote sbi-run-sum">
            <div><dt>{t('sbi.accountsPaid')}</dt><dd className="num">{d.run.accounts}</dd></div>
            <div><dt>{t('sbi.total')}</dt><dd className="num">{rs(d.run.total)}</dd></div>
            <div><dt>{t('sbi.voucher')}</dt><dd>{d.run.voucherId ? <Link to={`/books/vouchers/${d.run.voucherId}`}>{d.run.voucherNo}</Link> : '—'}</dd></div>
            <div><dt>{t('sbi.postedBy')}</dt><dd>{d.run.runBy} · <span className="num">{dayjs(d.run.businessDate).format('DD-MM-YYYY')}</span></dd></div>
          </dl>
          <LinesTable lines={d.lines} months={months} />
        </>
      )}
      <Modal open={asking} onCancel={() => setAsking(false)} title={t('sbi.reverseTitle')} okText={t('sbi.reverse')}
        okButtonProps={{ danger: true, disabled: !reason.trim(), loading: reverse.isPending }} onOk={() => reverse.mutate()}>
        <p>{t('sbi.reverseText')}</p>
        <Input.TextArea rows={2} maxLength={300} value={reason} onChange={e => setReason(e.target.value)} placeholder={t('sbi.reverseHint')} />
      </Modal>
    </Drawer>
  )
}

/**
 * Savings interest: the manager picks the period that has ended, checks every account's lowest balances and
 * interest in the preview, and credits it in one voucher. Past runs are listed below.
 */
export default function SavingsInterestPage() {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const { can } = useSession()
  const [periodTo, setPeriodTo] = useState<string | null>(null)
  const [open, setOpen] = useState<number | null>(null)
  const [key, setKey] = useState(() => newKey('sbint'))
  const preview = useQuery({
    queryKey: ['sb-interest', 'preview', periodTo],
    queryFn: () => api<InterestPreview>(`/savings/interest/preview${periodTo ? `?periodTo=${periodTo}` : ''}`),
  })
  const runs = useQuery({ queryKey: ['sb-interest', 'runs'], queryFn: () => api<InterestRun[]>('/savings/interest/runs') })
  const post = useMutation({
    mutationFn: (to: string) => api<InterestRunDetail>('/savings/interest/runs', { body: { periodTo: to, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('sbi.postedOk', { count: r.run.accounts, amount: formatMoney(r.run.total) }))
      setKey(newKey('sbint')); setPeriodTo(null)
      void qc.invalidateQueries({ queryKey: ['sb-interest'] }); void qc.invalidateQueries({ queryKey: ['member'] })
    },
    onError: e => message.error(errorText(e)),
  })
  const p = preview.data
  const months = p ? [...new Set(p.lines.flatMap(l => l.months.map(m => m.month)))].sort() : []
  const due = !!p && !p.problem && !!p.periodTo
  const lines = p ? [...p.lines].sort((a, b) => Number(b.interest) - Number(a.interest) || a.accountNo.localeCompare(b.accountNo)) : []

  const confirm = () => modal.confirm({
    title: t('sbi.confirmTitle'),
    content: t('sbi.confirmText', { count: p!.accounts, amount: formatMoney(p!.total), from: month(p!.periodFrom!), to: month(p!.periodTo!) }),
    okText: t('sbi.credit', { amount: formatMoney(p!.total) }), cancelText: t('common.cancel'),
    onOk: () => post.mutateAsync(p!.periodTo!),
  })

  return (
    <div className="page page-wide">
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0 }}>{t('sbi.title')}</h1>
        {can('settings.edit') && <Link to="/settings/savings-interest"><Button icon={<SettingOutlined />}>{t('sbi.settings')}</Button></Link>}
      </div>

      {preview.isLoading ? <Skeleton active /> : preview.isError ? <Alert type="error" showIcon title={errorText(preview.error)} /> : p && (
        <>
          <Card className="sbi-head" style={{ marginBottom: 16 }}>
            <div className="sbi-head-grid">
              <div>
                <div className="muted small">{t('sbi.method')}</div>
                <div>{t('sbi.methodText', { day: p.fromDay, freq: t(`sbi.freq.${p.frequency}`).toLowerCase() })}{p.roundRupee ? ` · ${t('sbi.rounded')}` : ''}</div>
              </div>
              <div>
                <div className="muted small">{t('sbi.period')}</div>
                {p.dueEnds.length > 1 ? (
                  <Select value={p.periodTo} style={{ minWidth: 220 }} onChange={setPeriodTo}
                    options={p.dueEnds.map(e => ({ value: e, label: `${month(p.periodFrom!)} – ${month(e)}` }))} />
                ) : <strong>{p.periodFrom && p.periodTo ? `${month(p.periodFrom)} – ${month(p.periodTo)}` : '—'}</strong>}
              </div>
              <div className="sbi-total">
                <div className="muted small">{t('sbi.toCredit', { count: p.accounts })}</div>
                <strong className="num">{rs(p.total)}</strong>
              </div>
              <Button type="primary" size="large" icon={<CheckCircleOutlined />} disabled={!due || Number(p.total) === 0 && p.lines.length === 0 || !can('txn.approve')}
                loading={post.isPending} onClick={confirm}>
                {Number(p.total) > 0 ? t('sbi.credit', { amount: formatMoney(p.total) }) : t('sbi.closePeriod')}
              </Button>
            </div>
            {p.problem && <Alert type="info" showIcon style={{ marginTop: 12 }} title={p.problem}
              description={p.nextEnd && !due ? t('sbi.nextDue', { date: dayjs(p.nextEnd).format('DD-MM-YYYY') }) : undefined} />}
            {due && p.dueEnds.length > 1 && <Alert type="warning" showIcon style={{ marginTop: 12 }} title={t('sbi.behind', { count: p.dueEnds.length })} />}
            {p.withoutInterest > 0 && <p className="muted small" style={{ margin: '10px 0 0' }}>{t('sbi.withoutInterest', { count: p.withoutInterest, day: p.fromDay })}</p>}
          </Card>

          <Card title={t('sbi.preview')} styles={{ body: { padding: 0 } }} style={{ marginBottom: 16 }}>
            <LinesTable lines={lines} months={months} />
          </Card>
        </>
      )}

      <Card title={t('sbi.runs')} styles={{ body: { padding: 0 } }}>
        {runs.data && runs.data.length === 0 ? <Empty style={{ padding: 24 }} description={t('sbi.noRuns')} /> : (
          <Table rowKey="id" size="small" pagination={false} dataSource={runs.data ?? []} loading={runs.isLoading} scroll={{ x: 820 }}
            columns={[
              { title: t('sbi.period'), render: (_, r) => <span>{month(r.periodFrom)} – {month(r.periodTo)}</span> },
              { title: t('sbi.how'), render: (_, r) => <span className="small">{t(`sbi.freq.${r.frequency}`)} · {t('sbi.fromDayShort', { day: r.fromDay })}</span> },
              { title: t('sbi.accountsPaid'), dataIndex: 'accounts', align: 'right', render: n => <span className="num">{n}</span> },
              { title: t('sbi.total'), dataIndex: 'total', align: 'right', render: v => <strong className="num">{rs(v)}</strong> },
              { title: t('sbi.voucher'), render: (_, r) => r.voucherId ? <Link to={`/books/vouchers/${r.voucherId}`} className="num">{r.voucherNo}</Link> : '—' },
              { title: t('sbi.postedBy'), render: (_, r) => <span>{r.runBy}<div className="muted small num">{dayjs(r.businessDate).format('DD-MM-YYYY')}</div></span> },
              { title: '', render: (_, r) => r.status === 'REVERSED' ? <Tag>{t('sbi.reversed')}</Tag> : <Tag color="green">{t('sbi.posted')}</Tag> },
              { title: '', align: 'right', render: (_, r) => <Button size="small" icon={<EyeOutlined />} onClick={() => setOpen(r.id)}>{t('sbi.view')}</Button> },
            ]} />
        )}
      </Card>
      <RunDrawer id={open} onClose={() => setOpen(null)} />
    </div>
  )
}

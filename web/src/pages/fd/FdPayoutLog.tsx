import { DownloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Input, Select, Table, Tag } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { FdPayoutKind, FdPayoutLog as Log, FdPayoutLogItem } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { toCsvLine } from '../../lib/csv'
import { formatMoney } from '../../lib/money'
import { FdSectionTabs } from './sections'

const KINDS: FdPayoutKind[] = ['PERIODIC', 'MATURITY', 'RENEWAL', 'PREMATURE']
const KIND_COLOR: Record<FdPayoutKind, string> = { PERIODIC: 'blue', MATURITY: 'green', RENEWAL: 'cyan', PREMATURE: 'orange' }

/** Every FD interest payment, read back from the vouchers: periodic payouts and interest settled at closure. */
export default function FdPayoutLog() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { branch } = useSession()
  const session = useBranchSession()
  const today = session.data?.day?.businessDate
  const [range, setRange] = useState<[Dayjs, Dayjs] | null>(null)
  const [kind, setKind] = useState<FdPayoutKind | null>(null)
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')

  const params = new URLSearchParams({ q: term })
  if (range) { params.set('from', range[0].format('YYYY-MM-DD')); params.set('to', range[1].format('YYYY-MM-DD')) }
  if (kind) params.set('kind', kind)
  const log = useQuery({ queryKey: ['fd', 'log', branch?.id, params.toString()], queryFn: () => api<Log>(`/fd/payouts/log?${params}`) })
  const d = log.data
  // Until the user picks dates, show the month the server chose
  const shown: [Dayjs, Dayjs] | null = range ?? (d ? [dayjs(d.from), dayjs(d.to)] : today ? [dayjs(today).startOf('month'), dayjs(today)] : null)

  const via = (r: FdPayoutLogItem) => r.paidVia === 'CASH' ? t('fd.viaCash') : r.paidVia === 'FD' ? t('fd.viaFd', { no: r.paidTo }) : r.paidTo ?? ''

  const exportCsv = () => {
    if (!d) return
    const head = [t('common.date'), t('vouchers.no'), t('fd.kind'), t('fd.fdNo'), t('fd.member'), t('fd.memberNo'), t('fd.interest'), t('fd.paidInto'), t('fd.paidBy'), t('fd.reversedCol')]
    const rows = d.items.map(r => [dayjs(r.paidOn).format('DD-MM-YYYY'), r.voucherNo, t(`fd.kinds.${r.kind}`), r.accountNo,
      name(r.memberName, r.memberNameKn), r.memberNo, r.amount, via(r), r.paidBy, r.reversed ? t('common.yes') : ''])
    const csv = '﻿' + [head, ...rows].map(toCsvLine).join('\r\n') + '\r\n'
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    a.download = `fd-interest-${d.from}-to-${d.to}.csv`
    a.click()
  }

  return (
    <div className="page page-wide">
      <FdSectionTabs />
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('fd.reg.log.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t('fd.reg.log.intro')}</p>
        </div>
      </div>

      <div className="fd-filters" style={{ marginTop: 16 }}>
        <DatePicker.RangePicker format="DD-MM-YYYY" allowClear={false} value={shown} onChange={v => v && v[0] && v[1] && setRange([v[0], v[1]])} />
        <Select allowClear placeholder={t('fd.allKinds')} value={kind} onChange={setKind} style={{ minWidth: 200 }} aria-label={t('fd.kind')}
          options={KINDS.map(k => ({ value: k, label: t(`fd.kinds.${k}`) }))} />
        <Input.Search placeholder={t('fd.logSearch')} value={q} onChange={e => setQ(e.target.value)} onSearch={setTerm} allowClear style={{ width: 280 }} />
        <Button icon={<DownloadOutlined />} disabled={!d?.items.length} onClick={exportCsv}>{t('fd.export')}</Button>
      </div>

      {d && (
        <div className="fd-total">
          <span>{t('fd.payments', { count: d.count })}</span>
          <span>{t('fd.interest')} <strong className="num">₹ {formatMoney(d.total)}</strong></span>
        </div>
      )}

      {log.isError && <Alert type="error" showIcon title={errorText(log.error)} />}
      <Card styles={{ body: { padding: 0 } }}>
        <Table<FdPayoutLogItem> rowKey="voucherId" loading={log.isLoading} dataSource={d?.items} size="middle" scroll={{ x: 950 }}
          pagination={(d?.items.length ?? 0) > 50 ? { pageSize: 50, showSizeChanger: false } : false}
          onRow={r => ({ onClick: () => nav(`/books/vouchers/${r.voucherId}`), style: { cursor: 'pointer' } })}
          rowClassName={r => r.reversed ? 'row-reversed' : ''}
          locale={{ emptyText: t('fd.reg.log.empty') }}
          columns={[
            { title: t('common.date'), render: (_, r) => <span className="num">{dayjs(r.paidOn).format('DD-MM-YYYY')}</span> },
            { title: t('vouchers.no'), render: (_, r) => <Link className="num" to={`/books/vouchers/${r.voucherId}`} onClick={e => e.stopPropagation()}>{r.voucherNo}</Link> },
            { title: t('fd.kind'), render: (_, r) => <Tag color={KIND_COLOR[r.kind]}>{t(`fd.kinds.${r.kind}`)}</Tag> },
            { title: t('fd.fdNo'), render: (_, r) => <Link className="num" to={`/fd/${r.accountNo}`} onClick={e => e.stopPropagation()}>{r.accountNo}</Link> },
            { title: t('fd.member'), render: (_, r) => <div>{name(r.memberName, r.memberNameKn)}<div className="num small muted">{r.memberNo}</div></div> },
            {
              title: t('fd.interest'), align: 'right', render: (_, r) => (
                <div><strong className="num">₹ {formatMoney(r.amount)}</strong>
                  {Number(r.amount) < 0 && <div className="small muted">{t('fd.recovered')}</div>}
                  {r.reversed && <div><Tag>{t('fd.reversedCol')}</Tag></div>}</div>
              ),
            },
            { title: t('fd.paidInto'), render: (_, r) => <span className="num">{via(r)}</span> },
            { title: t('fd.paidBy'), dataIndex: 'paidBy' },
          ]} />
      </Card>
    </div>
  )
}

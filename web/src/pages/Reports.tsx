import { PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Empty, Segmented, Space, Table, Tag, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import { useBranchSession } from '../api/queries'
import type { TrialBalance as TB, Voucher } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'

export function TrialBalance() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { branch } = useSession()
  const canConsolidate = branch?.role === 'ADMIN' || branch?.role === 'MANAGER' || branch?.role === 'AUDITOR'
  const [scope, setScope] = useState<'branch' | 'all'>('branch')
  const tb = useQuery({
    queryKey: ['trial-balance', branch?.id, scope],
    queryFn: () => api<TB>(`/reports/trial-balance?consolidated=${scope === 'all'}`),
  })
  const balanced = tb.data && tb.data.totalDebit === tb.data.totalCredit

  return (
    <div className="page" style={{ maxWidth: 920 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap', marginBottom: 16 }}>
        <h1 className="page-title" style={{ margin: 0 }}>{t('reports.trialBalance')}</h1>
        <Space className="no-print">
          {canConsolidate && (
            <Segmented value={scope} onChange={v => setScope(v as 'branch' | 'all')}
              options={[{ value: 'branch', label: t('reports.thisBranch') }, { value: 'all', label: t('reports.consolidated') }]} />
          )}
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>
      {tb.isError && <Alert type="error" showIcon title={errorText(tb.error)} />}
      {tb.data && (
        <Alert type={balanced ? 'success' : 'error'} showIcon title={balanced ? t('reports.balanced') : t('reports.unbalanced')} style={{ marginBottom: 16 }} />
      )}
      <Card>
        <Table
          rowKey="glCode"
          loading={tb.isLoading}
          pagination={false}
          size="middle"
          dataSource={tb.data?.rows}
          columns={[
            { title: t('reports.gl'), dataIndex: 'glCode', width: 90, render: v => <span className="num">{v}</span> },
            { title: '', render: (_, r) => <Link to={`/books/ledger/${r.glCode}`}>{name(r.nameEn, r.nameKn)}</Link> },
            { title: t('common.debit'), dataIndex: 'debit', align: 'right', render: v => <Money value={Number(v) ? v : null} /> },
            { title: t('common.credit'), dataIndex: 'credit', align: 'right', render: v => <Money value={Number(v) ? v : null} /> },
          ]}
          summary={() => tb.data && (
            <Table.Summary.Row style={{ fontWeight: 600 }}>
              <Table.Summary.Cell index={0} colSpan={2}>{t('common.total')}</Table.Summary.Cell>
              <Table.Summary.Cell index={2} align="right"><Money value={tb.data.totalDebit} /></Table.Summary.Cell>
              <Table.Summary.Cell index={3} align="right"><Money value={tb.data.totalCredit} /></Table.Summary.Cell>
            </Table.Summary.Row>
          )}
        />
      </Card>
    </div>
  )
}

export function DayBook() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { branch } = useSession()
  const session = useBranchSession()
  const [date, setDate] = useState<Dayjs | null>(null)
  const day = date ?? (session.data?.day ? dayjs(session.data.day.businessDate) : null)
  const iso = day?.format('YYYY-MM-DD')
  const book = useQuery({
    queryKey: ['day-book', branch?.id, iso],
    queryFn: () => api<Voucher[]>(`/reports/day-book?date=${iso}`),
    enabled: !!iso,
  })

  return (
    <div className="page">
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap', marginBottom: 16 }}>
        <h1 className="page-title" style={{ margin: 0 }}>{t('reports.dayBook')}</h1>
        <Space className="no-print">
          <DatePicker value={day} onChange={setDate} format="DD MMM YYYY" allowClear={false} />
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>
      {book.isError && <Alert type="error" showIcon title={errorText(book.error)} />}
      {book.data?.length === 0 && <Card><Empty description={t('reports.noVouchers')} /></Card>}
      <Space direction="vertical" size={14} style={{ width: '100%' }}>
        {book.data?.map(v => (
          <Card key={v.id} size="small"
            title={<Space wrap><Link className="num" to={`/books/vouchers/${v.id}`}>{v.voucherNo}</Link><Tag>{t(`events.${v.eventCode}`, { defaultValue: v.eventCode })}</Tag>
              {v.reversesVoucherNo && <Tag color="red">{t('reports.reverses', { no: v.reversesVoucherNo })}</Tag>}</Space>}
            extra={<Typography.Text type="secondary">{t('reports.maker')}: {v.makerName}{v.checkerName ? `, ${t('reports.checker')}: ${v.checkerName}` : ''}</Typography.Text>}
          >
            {v.narration && <div className="muted" style={{ marginBottom: 6 }}>{v.narration}</div>}
            <Table rowKey={(_, i) => String(i)} size="small" pagination={false} dataSource={v.lines}
              columns={[
                { title: t('reports.gl'), dataIndex: 'glCode', width: 80, render: x => <span className="num">{x}</span> },
                { title: '', render: (_, l) => <>{name(l.glNameEn, l.glNameKn)}{l.accountNo && <span className="muted num"> {l.accountNo}</span>}</> },
                { title: t('common.debit'), dataIndex: 'debit', align: 'right', width: 150, render: x => <Money value={Number(x) ? x : null} /> },
                { title: t('common.credit'), dataIndex: 'credit', align: 'right', width: 150, render: x => <Money value={Number(x) ? x : null} /> },
              ]} />
          </Card>
        ))}
      </Space>
    </div>
  )
}

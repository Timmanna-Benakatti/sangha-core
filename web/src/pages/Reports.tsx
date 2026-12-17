import { PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Empty, Space, Table, Tag, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import { useBranchSession } from '../api/queries'
import type { TrialBalance as TB, Voucher } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'
import { useReportParams } from './reports/period'
import { ReportFrame } from './reports/ReportFrame'

export function TrialBalance() {
  const { t } = useTranslation()
  const name = useLocalName()
  const { branch } = useSession()
  const params = useReportParams('today')
  const tb = useQuery({
    queryKey: ['trial-balance', branch?.id, params.all, params.asOfIso],
    queryFn: () => api<TB>(`/reports/trial-balance?consolidated=${params.all}&asOf=${params.asOfIso}`),
    enabled: !!params.asOfIso,
  })
  const balanced = tb.data && tb.data.totalDebit === tb.data.totalCredit

  return (
    <ReportFrame title={t('reports.trialBalance')} params={params} mode="asOf" loading={tb.isLoading} error={tb.error}>
      {tb.data && (
        <Alert className="no-print" type={balanced ? 'success' : 'error'} showIcon title={balanced ? t('reports.balanced') : t('reports.unbalanced')} style={{ marginBottom: 16 }} />
      )}
      <Card>
        <Table
          rowKey="glCode"
          pagination={false}
          scroll={{ x: 'max-content' }}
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
    </ReportFrame>
  )
}

export function DayBook() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { branch } = useSession()
  const session = useBranchSession()
  const [search] = useSearchParams()
  const [date, setDate] = useState<Dayjs | null>(() => search.get('date') ? dayjs(search.get('date')) : null)
  const day = date ?? (session.data?.day ? dayjs(session.data.day.businessDate) : null)
  const iso = day?.format('YYYY-MM-DD')
  const book = useQuery({
    queryKey: ['day-book', branch?.id, iso],
    queryFn: () => api<Voucher[]>(`/reports/day-book?date=${iso}`),
    enabled: !!iso,
  })

  return (
    <div className="page">
      <div className="report-top" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12, flexWrap: 'wrap', marginBottom: 16, paddingBottom: 12 }}>
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('reports.dayBook')}</h1>
          <div className="print-only">{day?.format('DD-MM-YYYY')} · {name(branch?.nameEn, branch?.nameKn)}</div>
        </div>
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
            extra={<Typography.Text type="secondary" className="daybook-maker-wide">{t('reports.maker')}: {v.makerName}{v.checkerName ? `, ${t('reports.checker')}: ${v.checkerName}` : ''}</Typography.Text>}
          >
            <div className="muted small xs-only" style={{ marginBottom: 4 }}>{t('reports.maker')}: {v.makerName}{v.checkerName ? `, ${t('reports.checker')}: ${v.checkerName}` : ''}</div>
            {v.narration && <div className="muted" style={{ marginBottom: 6 }}>{v.narration}</div>}
            <Table rowKey={(_, i) => String(i)} size="small" pagination={false} dataSource={v.lines} className="daybook-lines"
              columns={[
                { title: t('reports.gl'), dataIndex: 'glCode', width: 80, responsive: ['sm'], render: x => <span className="num">{x}</span> },
                { title: '', render: (_, l) => <>{name(l.glNameEn, l.glNameKn)}{l.accountNo && <span className="muted num"> {l.accountNo}</span>}<span className="muted small num xs-only">{l.glCode}</span></> },
                { title: t('common.debit'), dataIndex: 'debit', align: 'right', width: 112, render: x => <Money value={Number(x) ? x : null} /> },
                { title: t('common.credit'), dataIndex: 'credit', align: 'right', width: 112, render: x => <Money value={Number(x) ? x : null} /> },
              ]} />
          </Card>
        ))}
      </Space>
    </div>
  )
}

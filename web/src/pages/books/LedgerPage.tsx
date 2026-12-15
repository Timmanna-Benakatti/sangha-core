import { DownloadOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, DatePicker, Segmented, Select, Space, Table, Tag } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { Head, Ledger, LedgerLine } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { SidedAmount } from '../../components/SidedAmount'

/** One account head's ledger: opening balance, every entry with a running balance, closing balance. */
export default function LedgerPage() {
  const { code = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { branch } = useSession()
  const canAll = branch?.role === 'ADMIN' || branch?.role === 'MANAGER' || branch?.role === 'AUDITOR'
  const [scope, setScope] = useState<'branch' | 'all'>('branch')
  const [range, setRange] = useState<[Dayjs, Dayjs] | null>(null)

  const heads = useQuery({ queryKey: ['heads', branch?.id, 'branch'], queryFn: () => api<Head[]>('/heads?allBranches=false') })
  const qs = new URLSearchParams({ allBranches: String(scope === 'all') })
  if (range) { qs.set('from', range[0].format('YYYY-MM-DD')); qs.set('to', range[1].format('YYYY-MM-DD')) }
  const ledger = useQuery({ queryKey: ['ledger', branch?.id, code, scope, qs.toString()], queryFn: () => api<Ledger>(`/heads/${code}/ledger?${qs}`), enabled: !!code })
  const l = ledger.data

  const headOptions = useMemo(() => {
    const list = heads.data ?? []
    const groups = list.filter(h => h.level === 2)
    return groups.map(g => ({
      label: name(g.nameEn, g.nameKn),
      options: list.filter(h => h.parentCode === g.code).map(h => ({ value: h.code, label: `${h.code} · ${name(h.nameEn, h.nameKn)}` })),
    })).filter(g => g.options.length)
  }, [heads.data, name])

  const download = () => {
    if (!l) return
    const esc = (s: unknown) => { const v = String(s ?? ''); return /^[=+\-@]/.test(v) ? `"'${v.replace(/"/g, '""')}"` : `"${v.replace(/"/g, '""')}"` }
    const rows = [[t('common.date'), t('vouchers.no'), t('ledger.particulars'), t('common.debit'), t('common.credit'), t('common.balance')]]
    rows.push(['', '', t('ledger.opening'), '', '', l.opening])
    for (const x of l.lines) rows.push([x.businessDate, x.voucherNo, particulars(x), x.debit, x.credit, x.balance])
    rows.push(['', '', t('ledger.closing'), l.totalDebit, l.totalCredit, l.closing])
    const blob = new Blob(['﻿' + rows.map(r => r.map(esc).join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' })
    const a = document.createElement('a')
    a.href = URL.createObjectURL(blob)
    a.download = `ledger-${l.code}-${l.from}-to-${l.to}.csv`
    a.click()
    URL.revokeObjectURL(a.href)
  }

  return (
    <div className="page" style={{ maxWidth: 1200 }}>
      <div className="page-head">
        <div>
          <div className="muted no-print"><Link to="/books/heads">{t('heads.title')}</Link></div>
          <h1 className="page-title" style={{ marginTop: 4 }}>{l ? <>{name(l.nameEn, l.nameKn)} <span className="muted num">{l.code}</span></> : t('ledger.title')}</h1>
          {l && <p className="muted" style={{ margin: 0 }}>{dayjs(l.from).format('DD MMM YYYY')} – {dayjs(l.to).format('DD MMM YYYY')}{scope === 'all' ? ` · ${t('reports.consolidated')}` : ''}</p>}
        </div>
        <Space className="no-print" wrap>
          <Button icon={<DownloadOutlined />} onClick={download} disabled={!l}>{t('ledger.download')}</Button>
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>

      <Space className="no-print" wrap style={{ margin: '16px 0' }}>
        <Select showSearch value={code} onChange={c => nav(`/books/ledger/${c}`)} options={headOptions} optionFilterProp="label"
          style={{ width: 340 }} aria-label={t('heads.head')} popupMatchSelectWidth={false} />
        <DatePicker.RangePicker value={range ?? (l ? [dayjs(l.from), dayjs(l.to)] : null)} format="DD-MM-YYYY" allowClear={false}
          onChange={v => v && v[0] && v[1] && setRange([v[0], v[1]])} />
        {canAll && <Segmented value={scope} onChange={v => setScope(v as 'branch' | 'all')}
          options={[{ value: 'branch', label: t('reports.thisBranch') }, { value: 'all', label: t('reports.consolidated') }]} />}
      </Space>

      {ledger.isError && <Alert type="error" showIcon title={errorText(ledger.error)} />}
      {l?.isControl && <Alert type="info" showIcon title={t('ledger.controlHint')} style={{ marginBottom: 12 }} />}
      {l?.truncated && <Alert type="warning" showIcon title={t('ledger.truncated')} style={{ marginBottom: 12 }} />}

      {l && (
        <div className="ledger-strip">
          <div><span>{t('ledger.opening')}</span><SidedAmount value={l.opening} normal={l.normalBalance} /></div>
          <div><span>{t('common.debit')}</span><span className="num">₹ {formatMoney(l.totalDebit)}</span></div>
          <div><span>{t('common.credit')}</span><span className="num">₹ {formatMoney(l.totalCredit)}</span></div>
          <div className="closing"><span>{t('ledger.closing')}</span><SidedAmount value={l.closing} normal={l.normalBalance} /></div>
        </div>
      )}

      <Card styles={{ body: { padding: 0 } }}>
        <Table<LedgerLine>
          rowKey={(x, i) => `${x.voucherId}-${i}`} loading={ledger.isLoading} dataSource={l?.lines} size="small" scroll={{ x: 900 }}
          pagination={(l?.lines.length ?? 0) > 200 ? { pageSize: 200, showSizeChanger: false } : false}
          locale={{ emptyText: t('ledger.empty') }}
          rowClassName={x => x.isReversed || x.isReversal ? 'row-muted' : ''}
          columns={[
            { title: t('common.date'), width: 110, render: (_, x) => <span className="num">{dayjs(x.businessDate).format('DD-MM-YYYY')}</span> },
            { title: t('vouchers.no'), width: 170, render: (_, x) => <Link className="num" to={`/books/vouchers/${x.voucherId}`}>{x.voucherNo}</Link> },
            {
              title: t('ledger.particulars'), render: (_, x) => (
                <div>
                  <div>{x.narration ?? t(`events.${x.eventCode}`, { defaultValue: x.eventCode })}
                    {x.isReversal && <Tag style={{ marginLeft: 6 }}>{t('events.REVERSAL')}</Tag>}
                    {x.isReversed && <Tag color="orange" style={{ marginLeft: 6 }}>{t('ledger.reversed')}</Tag>}
                  </div>
                  {(x.party || x.accountNo) && <div className="muted small">{[x.party, x.accountNo, x.ownerName].filter(Boolean).join(' · ')}</div>}
                </div>
              ),
            },
            { title: t('common.debit'), align: 'right', width: 140, render: (_, x) => Number(x.debit) ? <span className="num">{formatMoney(x.debit)}</span> : null },
            { title: t('common.credit'), align: 'right', width: 140, render: (_, x) => Number(x.credit) ? <span className="num">{formatMoney(x.credit)}</span> : null },
            { title: t('common.balance'), align: 'right', width: 170, render: (_, x) => <SidedAmount value={x.balance} normal={l!.normalBalance} /> },
          ]}
        />
      </Card>
    </div>
  )

  function particulars(x: LedgerLine) {
    return [x.narration ?? t(`events.${x.eventCode}`, { defaultValue: x.eventCode }), x.party, x.accountNo, x.ownerName].filter(Boolean).join(' · ')
  }
}

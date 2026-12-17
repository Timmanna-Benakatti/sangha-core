import { FileExcelOutlined, PrinterOutlined } from '@ant-design/icons'
import { Alert, App, Button, DatePicker, Segmented, Select, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useRef, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useSession } from '../../auth/session'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText, useLocalName } from '../../i18n'
import { downloadExcel } from './excel'
import type { Preset, useReportParams } from './period'

type Params = ReturnType<typeof useReportParams>

interface Props {
  title: string
  params: Params
  /** A report over a period, or one as on a date */
  mode: 'period' | 'asOf'
  presets?: Exclude<Preset, 'custom'>[]
  /** Wide registers print on landscape paper */
  landscape?: boolean
  /** One line under the title, such as the member's name */
  subtitle?: ReactNode
  /** Hide the branch scope switch (member statements are per member) */
  noScope?: boolean
  loading?: boolean
  error?: unknown
  /** Statements for the general body and the auditor carry signature lines on paper */
  signatures?: boolean
  /** File name for the Excel download, without extension */
  fileName?: string
  children?: ReactNode
}

/** Title, period or date, branch scope and print, and on paper the letterhead with what the report covers. */
export function ReportFrame({ title, params, mode, presets = ['today', 'thisMonth', 'lastMonth', 'thisYear', 'lastYear'], landscape, subtitle, noScope, loading, error, signatures, fileName, children }: Props) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { branch, auth } = useSession()
  const { message } = App.useApp()
  const root = useRef<HTMLDivElement>(null)
  const [exporting, setExporting] = useState(false)
  const user = auth?.user
  const canAll = !noScope && (branch?.role === 'ADMIN' || branch?.role === 'MANAGER' || branch?.role === 'AUDITOR')
  const fmt = (d: dayjs.Dayjs | null) => d?.format('DD-MM-YYYY') ?? ''
  const covers = mode === 'asOf' ? t('rep.asOn', { date: fmt(params.asOf) })
    : params.fromIso === params.toIso ? fmt(params.from) : t('rep.fromTo', { from: fmt(params.from), to: fmt(params.to) })
  const scope = params.all ? t('reports.consolidated') : name(branch?.nameEn, branch?.nameKn)
  const toExcel = async () => {
    if (!root.current) return
    setExporting(true)
    try {
      const stamp = mode === 'asOf' ? params.asOfIso : `${params.fromIso}_${params.toIso}`
      await downloadExcel(root.current, { sangha: name(auth?.sangha.nameEn, auth?.sangha.nameKn), title, covers: `${covers} · ${scope}` },
        `${(fileName ?? title).replace(/[^\p{L}\p{N} _-]/gu, '').trim()} ${stamp}.xlsx`)
    } catch { message.error(t('rep.excelFailed')) } finally { setExporting(false) }
  }

  return (
    <div ref={root} className={`page page-wide report${landscape ? ' report-landscape' : ''}`}>
      {landscape && <style>{'@media print { @page { size: A4 landscape; margin: 10mm; } }'}</style>}
      {!landscape && <style>{'@media print { @page { size: A4; margin: 12mm; } }'}</style>}
      <div className="report-print-head">
        <Letterhead branch={{ code: branch?.code }} />
        <h1>{title}</h1>
        {subtitle && <div className="report-print-sub">{subtitle}</div>}
        <div className="report-print-sub">{covers} · {scope}</div>
      </div>

      <div className="report-top no-print">
      <div className="report-head no-print">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{title}</h1>
          {subtitle && <div className="muted">{subtitle}</div>}
        </div>
        <Space wrap>
          <Button icon={<FileExcelOutlined />} loading={exporting} disabled={loading || !!error} onClick={toExcel}>{t('rep.excel')}</Button>
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>

      <div className="report-tools no-print">
        {mode === 'period' ? (
          <>
            <Select value={params.preset} style={{ minWidth: 170 }} aria-label={t('rep.period')}
              onChange={(v: Preset) => { if (v !== 'custom') params.setPreset(v); else if (params.from && params.to) params.setRange(params.from, params.to) }}
              options={[...presets.map(p => ({ value: p, label: t(`rep.presets.${p}`) })), { value: 'custom', label: t('rep.presets.custom') }]} />
            <DatePicker.RangePicker value={[params.from, params.to]} format="DD-MM-YYYY" allowClear={false} inputReadOnly
              onChange={v => { if (v?.[0] && v[1]) params.setRange(v[0], v[1]) }} />
          </>
        ) : (
          <label className="report-asof"><span>{t('rep.asOnLabel')}</span>
            <DatePicker value={params.asOf} format="DD-MM-YYYY" allowClear={false} inputReadOnly onChange={d => d && params.setAsOf(d)} />
          </label>
        )}
        {canAll && (
          <Segmented value={params.all ? 'all' : 'branch'} onChange={v => params.setAll(v === 'all')}
            options={[{ value: 'branch', label: t('reports.thisBranch') }, { value: 'all', label: t('reports.consolidated') }]} />
        )}
        <span className="muted small report-covers">{covers}</span>
      </div>
      </div>

      {error ? <Alert type="error" showIcon title={errorText(error)} /> : loading ? <Skeleton active /> : children}

      {signatures && (
        <div className="report-signatures">
          <div className="sig-date">{t('rep.sig.place')}: {name(branch?.nameEn, branch?.nameKn)}<br />{t('rep.sig.date')}:</div>
          <div className="sig-row">
            {(['prepared', 'ceo', 'president', 'auditor'] as const).map(k => <div key={k}><span />{t(`rep.sig.${k}`)}</div>)}
          </div>
        </div>
      )}
      <div className="report-print-foot">{t('rep.printed', { date: dayjs().format('DD-MM-YYYY HH:mm'), by: user?.fullName || user?.username || '' })}</div>
    </div>
  )
}

/** Signed amount for statements: losses and negative balances in brackets. */
export function Amt({ v, strong }: { v: string | number | null | undefined; strong?: boolean }) {
  const n = Number(v ?? 0)
  const text = n === 0 ? '—' : `${n < 0 ? '(' : ''}${Math.abs(n).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}${n < 0 ? ')' : ''}`
  return <span className={`num${n < 0 ? ' debit' : ''}`} style={strong ? { fontWeight: 600 } : undefined}>{text}</span>
}

/** A movement with its sign: + adds to the balance, − takes from it. */
export function Signed({ v }: { v: number }) {
  if (!v) return null
  return <span className={`num ${v > 0 ? 'credit' : 'debit'}`}>{v > 0 ? '+' : '−'}{Math.abs(v).toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}</span>
}

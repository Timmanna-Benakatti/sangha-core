import { PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, DatePicker, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import type { PgDaySheet } from './types'

/** What an agent collected on a day, to check against cash and keep on file. */
export default function DaySheetPrint() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { id } = useParams()
  const [params, setParams] = useSearchParams()
  const date = params.get('date') ?? dayjs().format('YYYY-MM-DD')
  const sheet = useQuery({ queryKey: ['pg-day', id, date], queryFn: () => api<PgDaySheet>(`/pigmy/agents/${id}/day?date=${date}`) })
  const s = sheet.data
  return (
    <div className="page">
      <div className="voucher-actions no-print">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('pg.daySheet')}</h1>
        <DatePicker value={dayjs(date)} format="DD-MM-YYYY" allowClear={false} onChange={v => v && setParams({ date: v.format('YYYY-MM-DD') }, { replace: true })} />
        <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
      </div>
      {sheet.isLoading && <Skeleton active />}
      {sheet.isError && <Alert type="error" showIcon title={errorText(sheet.error)} />}
      {s && (
        <>
          <h2 className="print-only" style={{ textAlign: 'center', margin: '6px 0' }}>{t('pg.daySheet')}</h2>
          <p><strong>{s.agentName}</strong>{s.area ? ` · ${s.area}` : ''} · <span className="num">{dayjs(s.day).format('DD-MM-YYYY')}</span></p>
          <table className="report-table">
            <thead><tr><th>#</th><th>{t('rd.member')}</th><th>{t('rd.no')}</th><th>{t('pg.how')}</th><th className="r">{t('rd.amount')}</th></tr></thead>
            <tbody>
              {s.rows.map((r, i) => (
                <tr key={`${r.accountNo}-${i}`}>
                  <td className="num">{i + 1}</td>
                  <td>{name(r.memberName, r.memberNameKn)}<div className="muted small num">{r.memberNo}</div></td>
                  <td className="num">{r.accountNo}</td>
                  <td className="small">{t(`pg.mode.${r.mode}`)} <span className="muted num">{dayjs(r.enteredAt).format('HH:mm')}</span></td>
                  <td className="r num">₹ {formatMoney(r.amount)}</td>
                </tr>
              ))}
              {s.rows.length === 0 && <tr><td colSpan={5} className="muted">{t('pg.noneThatDay')}</td></tr>}
              <tr className="rt-grand"><td /><td colSpan={3}>{t('common.total')} ({s.rows.length})</td><td className="r num">₹ {formatMoney(s.total)}</td></tr>
            </tbody>
          </table>
          <div className="print-only day-sheet-sign">
            <div className="sig-row" style={{ gridTemplateColumns: '1fr 1fr', marginTop: 48 }}>
              <div><span />{t('pg.sigAgent')}</div><div><span />{t('pg.sigCashier')}</div>
            </div>
          </div>
        </>
      )}
    </div>
  )
}

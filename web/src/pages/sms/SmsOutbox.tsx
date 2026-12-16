import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Empty, Input, Segmented, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { useReportParams } from '../reports/period'
import { ReportFrame } from '../reports/ReportFrame'
import { SMS_STATUS_COLOR, type SmsMessage, type SmsMessageList, type SmsStatus } from './types'

/** Every text message made for members: what it said, to whom, and whether the SMS company took it. */
export default function SmsOutbox() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { branch, can } = useSession()
  const params = useReportParams('today', true)
  const [status, setStatus] = useState<SmsStatus | 'ALL'>('ALL')
  const [q, setQ] = useState('')
  const list = useQuery({
    queryKey: ['sms', 'messages', branch?.id, params.fromIso, params.toIso, params.all, status, q],
    queryFn: () => api<SmsMessageList>(`/sms/messages?from=${params.fromIso}&to=${params.toIso}&allBranches=${params.all}${status === 'ALL' ? '' : `&status=${status}`}${q ? `&q=${encodeURIComponent(q)}` : ''}`),
    enabled: !!params.fromIso, refetchInterval: 30_000,
  })
  const retry = useMutation({
    mutationFn: (m: SmsMessage) => api(`/sms/messages/${m.id}/retry`, { method: 'POST' }),
    onSuccess: () => { message.success(t('sms.retried')); void qc.invalidateQueries({ queryKey: ['sms'] }) },
    onError: e => message.error(errorText(e)),
  })
  const d = list.data
  return (
    <ReportFrame title={t('sms.outbox')} params={params} mode="period" loading={list.isLoading} error={list.error} landscape fileName="text-messages">
      {d && (
        <>
          <div className="report-kpis">
            <div className="good"><span>{t('sms.st.SENT')}</span><strong className="num">{d.sent}</strong></div>
            <div><span>{t('sms.st.RECORDED')}</span><strong className="num">{d.recorded}</strong></div>
            <div className={d.queued > 0 ? 'warn' : ''}><span>{t('sms.st.QUEUED')}</span><strong className="num">{d.queued}</strong></div>
            <div className={d.failed > 0 ? 'warn' : ''}><span>{t('sms.st.FAILED')}</span><strong className="num">{d.failed}</strong></div>
            <div><span>{t('sms.st.SKIPPED')}</span><strong className="num">{d.skipped}</strong></div>
          </div>
          <div className="fd-filters no-print">
            <Segmented value={status} onChange={v => setStatus(v as typeof status)}
              options={(['ALL', 'SENT', 'RECORDED', 'QUEUED', 'FAILED', 'SKIPPED'] as const).map(s => ({ value: s, label: s === 'ALL' ? t('sms.all') : t(`sms.st.${s}`) }))} />
            <Input.Search allowClear placeholder={t('sms.find')} onSearch={setQ} style={{ maxWidth: 260 }} />
          </div>
          {d.items.length === 0 ? <Empty description={t('sms.none')} /> : (
            <div className="table-scroll">
              <table className="report-table sms-table">
                <thead><tr><th>{t('sms.time')}</th><th>{t('sms.to')}</th><th>{t('sms.message')}</th><th>{t('sms.status')}</th></tr></thead>
                <tbody>
                  {d.items.map(m => (
                    <tr key={m.id}>
                      <td className="num">{dayjs(m.createdAt).format('DD-MM HH:mm')}</td>
                      <td>
                        {m.memberId ? <Link to={`/members/${m.memberId}`}>{m.memberName}</Link> : <span className="muted">{t('sms.testTo')}</span>}
                        <div className="muted small num">{m.mobile ?? t('sms.noMobile')}</div>
                      </td>
                      <td>
                        <div className="small"><strong>{t(`sms.code.${m.code}`)}</strong>{m.voucherId && <> · <Link className="num" to={`/books/vouchers/${m.voucherId}`}>{m.voucherNo}</Link></>}</div>
                        <div lang={m.lang}>{m.text}</div>
                      </td>
                      <td>
                        <Tag color={SMS_STATUS_COLOR[m.status]}>{t(`sms.st.${m.status}`)}</Tag>
                        {m.sentAt && <div className="muted small num">{dayjs(m.sentAt).format('HH:mm')}</div>}
                        {m.reason && <div className="muted small">{m.reason}</div>}
                        {m.status === 'FAILED' && can('settings.edit') && <Button size="small" className="no-print" onClick={() => retry.mutate(m)}>{t('sms.retry')}</Button>}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </ReportFrame>
  )
}

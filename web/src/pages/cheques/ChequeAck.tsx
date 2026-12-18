import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'
import type { Cheque } from './types'

/** The slip a member gets for a cheque: an acknowledgement, not a receipt, subject to the cheque being paid. */
export default function ChequeAck() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const q = useQuery({ queryKey: ['cheques', 'one', id], queryFn: () => api<Cheque>(`/cheques/${id}`) })
  const c = q.data
  if (q.isLoading) return <div className="page"><Skeleton active /></div>
  if (!c) return <div className="page"><Alert type="error" showIcon title={errorText(q.error)} /></div>
  const kn = (k: string, o?: object) => t(k, { ...o, lng: 'kn' })
  const en = (k: string, o?: object) => t(k, { ...o, lng: 'en' })
  const L = (k: string) => i18n.language === 'kn' ? <>{kn(k)} <span className="bond-en">/ {en(k)}</span></> : <>{en(k)} <span className="bond-en">/ {kn(k)}</span></>
  const date = (d: string | null) => d ? dayjs(d).format('DD-MM-YYYY') : ''
  return (
    <div className="page bond-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav('/cheques')}>{t('chq.title')}</Button>
        <Space><Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button></Space>
      </div>
      <article className="fd-bond cheque-ack">
        <div className="fd-bond-frame">
          <Letterhead />
          <div className="fd-bond-title">
            <div className="kn" lang="kn">{kn('chq.a.title')}</div>
            <div className="en">{en('chq.a.title')}</div>
          </div>
          <div className="fd-bond-refs">
            <span>{L('chq.a.no')}: <strong className="num">CHQ-{String(c.id).padStart(6, '0')}</strong></span>
            <span>{L('chq.a.date')}: <strong className="num">{date(c.receivedOn)}</strong></span>
          </div>
          <table className="fd-bond-table">
            <tbody>
              <tr><th>{L('chq.a.from')}</th><td><strong>{c.memberNameKn ? `${c.memberNameKn} (${c.memberName})` : c.memberName}</strong></td><th>{L('fd.memberNo')}</th><td className="num">{c.memberNo}</td></tr>
              <tr><th>{L('chq.chequeNo')}</th><td className="num">{c.chequeNo}</td><th>{L('chq.chequeDate')}</th><td className="num">{date(c.chequeDate)}</td></tr>
              <tr><th>{L('chq.bank')}</th><td colSpan={3}>{c.draweeBank}{c.drawerName ? ` · ${c.drawerName}` : ''}</td></tr>
              <tr><th>{L('chq.amount')}</th><td colSpan={3}><strong className="num">₹ {formatMoney(c.amount)}</strong> <span className="muted">({amountInWords(toPaise(c.amount) ?? 0)})</span></td></tr>
              <tr><th>{L('chq.for')}</th><td colSpan={3}>{i18n.language === 'kn' ? kn(`chq.purpose.${c.purpose}`) : en(`chq.purpose.${c.purpose}`)}{c.forAccountNo ? ` · ${c.forAccountNo}` : ''}</td></tr>
              <tr><th>{L('chq.a.creditTo')}</th><td colSpan={3} className="num">{c.sbAccountNo}</td></tr>
            </tbody>
          </table>
          <div className="fd-bond-note">
            <div lang="kn">{kn('chq.a.note')}</div>
            <div className="bond-en">{en('chq.a.note')}</div>
          </div>
          <div className="fd-bond-signs">
            <div>{L('chq.a.receivedBy')}<div className="muted small">{c.receivedBy}</div></div>
            <div>{L('chq.a.seal')}</div>
          </div>
        </div>
      </article>
    </div>
  )
}

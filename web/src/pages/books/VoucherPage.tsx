import { ArrowLeftOutlined, PrinterOutlined, RollbackOutlined, UserOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Input, Modal, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { TxnResult, VoucherView } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'

const TITLE_BY_TYPE: Record<string, string> = { PAYMENT: 'PAYMENT', RECEIPT: 'RECEIPT', CONTRA: 'TRANSFER', TRANSFER: 'JOURNAL' }

/** One voucher as the books keep it, ready to print on A5 and sign. */
export default function VoucherPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { auth, can } = useSession()
  const [reverseOpen, setReverseOpen] = useState(false)
  const [reason, setReason] = useState('')

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A5 portrait; margin: 8mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  const voucher = useQuery({ queryKey: ['voucher', id], queryFn: () => api<VoucherView>(`/vouchers/${id}`) })
  const v = voucher.data

  const reverse = useMutation({
    mutationFn: () => api<TxnResult>(`/vouchers/${id}/reverse`, { body: { reason: reason.trim() } }),
    onSuccess: r => {
      message.success(t('vouchers.reversed', { no: r.voucherNo }))
      setReverseOpen(false)
      void qc.invalidateQueries({ queryKey: ['voucher', id] })
      if (r.voucherId) nav(`/books/vouchers/${r.voucherId}`)
    },
    onError: e => message.error(errorText(e)),
  })

  if (voucher.isLoading) return <div className="page"><Skeleton active /></div>
  if (voucher.isError || !v) return <div className="page"><Alert type="error" showIcon title={errorText(voucher.error)} /></div>

  const title = v.reversesId ? 'REVERSAL' : v.kind ?? TITLE_BY_TYPE[v.voucherType] ?? 'JOURNAL'
  const totalPaise = toPaise(v.total) ?? 0
  const memberLine = v.lines.find(l => l.accountNo && !l.accountNo.startsWith('TL-'))
  const canReverse = can('txn.reverse') && !v.reversedById && !v.reversesId
  const both = (key: string) => i18n.language === 'kn' ? `${t(key, { lng: 'kn' })} / ${t(key, { lng: 'en' })}` : `${t(key, { lng: 'en' })} / ${t(key, { lng: 'kn' })}`

  return (
    <div className="page voucher-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Space wrap>
          {memberLine && <Link to={`/vouchers/${v.id}`}><Button icon={<UserOutlined />}>{t('vouchers.memberReceipt')}</Button></Link>}
          {canReverse && <Button danger icon={<RollbackOutlined />} onClick={() => { setReason(''); setReverseOpen(true) }}>{t('vouchers.reverse')}</Button>}
          <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>

      {v.reversedById && (
        <Alert className="no-print" type="warning" showIcon style={{ marginBottom: 12 }}
          title={<>{t('vouchers.reversedBy')} <Link to={`/books/vouchers/${v.reversedById}`}>{v.reversedByNo}</Link></>} />
      )}

      <article className={`voucher-sheet${v.reversedById ? ' is-reversed' : ''}`}>
        <header className="voucher-head">
          <div>
            <div className="voucher-sangha">{name(auth?.sangha.nameEn, auth?.sangha.nameKn)}</div>
            <div className="muted small">{name(v.branchNameEn, v.branchNameKn)} ({v.branchCode})</div>
          </div>
          <div className="voucher-title">{both(`vouchers.titles.${title}`)}</div>
        </header>

        <dl className="voucher-meta">
          <div><dt>{t('vouchers.no')}</dt><dd className="num">{v.voucherNo}</dd></div>
          <div><dt>{t('common.date')}</dt><dd className="num">{dayjs(v.businessDate).format('DD-MM-YYYY')}</dd></div>
          {v.party && <div className="wide"><dt>{t(`vouchers.party.${v.kind === 'RECEIPT' ? 'RECEIPT' : 'PAYMENT'}`)}</dt><dd>{v.party}</dd></div>}
          {v.referenceNo && <div><dt>{t('vouchers.referenceNo')}</dt><dd>{v.referenceNo}</dd></div>}
          {v.paymentMode && v.paymentMode !== 'CASH' && (
            <div><dt>{t('vouchers.mode')}</dt><dd>{t(`vouchers.modes.${v.paymentMode}`)}{v.instrumentNo ? ` · ${v.instrumentNo}` : ''}</dd></div>
          )}
          {v.reversesId && <div className="wide"><dt>{t('vouchers.reverses')}</dt><dd><Link to={`/books/vouchers/${v.reversesId}`}>{v.reversesNo}</Link></dd></div>}
        </dl>

        <table className="voucher-table">
          <thead><tr><th>{t('vouchers.head')}</th><th className="num">{t('common.debit')} ₹</th><th className="num">{t('common.credit')} ₹</th></tr></thead>
          <tbody>
            {v.lines.map((l, i) => (
              <tr key={i}>
                <td>
                  <div>{name(l.glNameEn, l.glNameKn)} <span className="muted small">{l.glCode}</span></div>
                  {l.accountNo && <div className="muted small">{l.accountNo}{l.ownerName ? ` · ${l.ownerName}` : ''}</div>}
                  {l.note && <div className="muted small">{l.note}</div>}
                </td>
                <td className="num">{Number(l.debit) ? formatMoney(l.debit) : ''}</td>
                <td className="num">{Number(l.credit) ? formatMoney(l.credit) : ''}</td>
              </tr>
            ))}
          </tbody>
          <tfoot><tr><td>{t('common.total')}</td><td className="num">{formatMoney(v.total)}</td><td className="num">{formatMoney(v.total)}</td></tr></tfoot>
        </table>

        <p className="voucher-words">{amountInWords(totalPaise)}</p>
        {v.narration && <p className="voucher-narration"><span className="muted">{t('vouchers.narration')}:</span> {v.narration}</p>}

        <footer className="voucher-signs">
          <div><span>{v.makerName}</span>{t('vouchers.sign.prepared')}</div>
          <div><span>{v.checkerName ?? ''}</span>{t('vouchers.sign.approved')}</div>
          <div><span /> {t('vouchers.sign.secretary')}</div>
          <div><span /> {t(v.kind === 'RECEIPT' ? 'vouchers.sign.payer' : 'vouchers.sign.receiver')}</div>
        </footer>
        <div className="voucher-printed muted small">{t('vouchers.printedAt', { at: dayjs().format('DD-MM-YYYY hh:mm A') })}</div>
      </article>

      <Modal open={reverseOpen} onCancel={() => setReverseOpen(false)} title={t('vouchers.reverseTitle', { no: v.voucherNo })}
        okText={t('vouchers.reverse')} okButtonProps={{ danger: true, disabled: reason.trim().length < 3, loading: reverse.isPending }}
        onOk={() => reverse.mutate()}>
        <p>{t('vouchers.reverseBody')}</p>
        <Input.TextArea rows={2} value={reason} onChange={e => setReason(e.target.value)} placeholder={t('vouchers.reverseReason')} aria-label={t('vouchers.reverseReason')} />
      </Modal>
    </div>
  )
}

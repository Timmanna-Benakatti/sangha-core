import { ArrowLeftOutlined, PrinterOutlined, RedoOutlined, RollbackOutlined, UserOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Input, Modal, Skeleton, Switch, Tag } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../api/client'
import type { Receipt } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'
import { amountInWords, toPaise } from '../lib/money'

type Copies = 'SINGLE' | 'OFFICE_AND_MEMBER'
interface PrintJob { copies: Copies; original: boolean }

/** Paper size for the next print: one receipt on A5, or member + office copies side by side on A4 landscape. */
function usePageSize(copies: Copies | null) {
  useEffect(() => {
    if (!copies) return
    const el = document.createElement('style')
    el.textContent = copies === 'SINGLE' ? '@page { size: A5 portrait; margin: 8mm; }' : '@page { size: A4 landscape; margin: 7mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [copies])
}

export default function ReceiptPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { can } = useSession()
  const [showBalance, setShowBalance] = useState(false)
  const [job, setJob] = useState<PrintJob | null>(null)
  const [reverseOpen, setReverseOpen] = useState(false)
  const [reason, setReason] = useState('')
  usePageSize(job?.copies ?? null)

  const receipt = useQuery({ queryKey: ['receipt', id], queryFn: () => api<Receipt>(`/vouchers/${id}/receipt`) })
  const r = receipt.data

  // Print after the copies are on the page; then clear, so the screen goes back to one receipt
  useEffect(() => {
    if (!job) return
    const done = () => setJob(null)
    window.addEventListener('afterprint', done, { once: true })
    const timer = window.setTimeout(() => window.print(), 50)
    return () => { window.clearTimeout(timer); window.removeEventListener('afterprint', done) }
  }, [job])

  const print = useMutation({
    mutationFn: (copies: Copies) => api<{ printCount: number }>(`/vouchers/${id}/printed`, { body: { copies } }),
    onSuccess: (res, copies) => {
      setJob({ copies, original: res.printCount === 1 })
      void qc.invalidateQueries({ queryKey: ['receipt', id] })
    },
    onError: e => message.error(errorText(e)),
  })

  const reverse = useMutation({
    mutationFn: () => api(`/vouchers/${id}/reverse`, { body: { reason: reason.trim() } }),
    onSuccess: async () => {
      setReverseOpen(false); setReason('')
      message.success(t('receipt.reversed'))
      await qc.invalidateQueries({ queryKey: ['receipt', id] })
      await qc.invalidateQueries({ queryKey: ['passbook'] })
    },
  })

  if (receipt.isLoading) return <div className="page"><Skeleton active /></div>
  if (receipt.isError || !r) return <div className="page"><Alert type="error" showIcon title={errorText(receipt.error)} /></div>

  const sb = r.lines.find(l => l.productKind === 'SAVINGS' && l.accountNo)
  const again = sb && can('txn.post') && !r.reversedByVoucherNo && !r.reversesVoucherNo && r.mode === 'CASH'
    ? `/counter?account=${sb.accountNo}&mode=${sb.side === 'DR' ? 'withdraw' : 'deposit'}`
    : null
  const canReverse = can('txn.reverse') && !r.reversedByVoucherNo && !r.reversesVoucherNo

  return (
    <div className="page receipt-page">
      <div className="receipt-layout">
        <div className={`receipt-sheets${job?.copies === 'OFFICE_AND_MEMBER' ? ' two-copies' : ''}`}>
          {r.reversedByVoucherNo && (
            <Alert className="no-print" type="error" showIcon style={{ marginBottom: 12 }}
              title={t('receipt.cancelledBy', { no: r.reversedByVoucherNo })}
              description={<>{r.reversalReason}{r.reversedByVoucherId && <> · <Link to={`/vouchers/${r.reversedByVoucherId}`}>{t('receipt.openReversal')}</Link></>}</>} />
          )}
          {r.reversesVoucherNo && (
            <Alert className="no-print" type="warning" showIcon style={{ marginBottom: 12 }}
              title={<>{t('receipt.reverses', { no: r.reversesVoucherNo })} · <Link to={`/vouchers/${r.reversesVoucherId}`}>{t('receipt.openOriginal')}</Link></>} />
          )}
          {job?.copies === 'OFFICE_AND_MEMBER'
            ? <>
                <ReceiptSheet r={r} showBalance={showBalance} copy="MEMBER" original={job.original} />
                <div className="cut-line" aria-hidden><span>✂</span></div>
                <ReceiptSheet r={r} showBalance={showBalance} copy="OFFICE" original={job.original} />
              </>
            : <ReceiptSheet r={r} showBalance={showBalance} copy={job ? 'MEMBER' : null} original={job?.original ?? r.printCount === 0} />}
        </div>

        <aside className="receipt-actions no-print">
          <Button type="primary" size="large" block icon={<PrinterOutlined />} loading={print.isPending && print.variables === 'SINGLE'} onClick={() => print.mutate('SINGLE')}>
            {t('receipt.print')}
          </Button>
          <Button size="large" block icon={<PrinterOutlined />} loading={print.isPending && print.variables === 'OFFICE_AND_MEMBER'} onClick={() => print.mutate('OFFICE_AND_MEMBER')}>
            {t('receipt.printTwo')}
          </Button>
          <div className="muted small">{t('receipt.pdfHint')}</div>
          {r.printCount > 0 && <Tag color="orange" style={{ alignSelf: 'flex-start' }}>{t('receipt.printedTimes', { count: r.printCount })}</Tag>}

          <label className="receipt-toggle">
            <Switch size="small" checked={showBalance} onChange={setShowBalance} /> {t('receipt.showBalance')}
          </label>

          <div className="receipt-actions-group">
            {r.member && (
              <Button block icon={<UserOutlined />} onClick={() => nav(`/members/${r.member!.id}?tab=passbook`)}>{t('receipt.memberPassbook')}</Button>
            )}
            {again && <Button block icon={<RedoOutlined />} onClick={() => nav(again)}>{sb!.side === 'DR' ? t('receipt.withdrawAgain') : t('receipt.depositAgain')}</Button>}
            <Button block icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
          </div>

          {canReverse && (
            <Button danger block icon={<RollbackOutlined />} onClick={() => setReverseOpen(true)}>{t('receipt.reverse')}</Button>
          )}
          <div className="muted small">{t('receipt.recorded', { at: dayjs(r.postedAt).format('DD MMM YYYY, h:mm a'), by: r.makerName })}</div>
        </aside>
      </div>

      <Modal
        open={reverseOpen} title={t('receipt.reverseTitle', { no: r.voucherNo })}
        okText={t('receipt.reverse')} okButtonProps={{ danger: true, disabled: reason.trim().length < 3, loading: reverse.isPending }}
        onOk={() => reverse.mutate()} onCancel={() => { setReverseOpen(false); reverse.reset() }} cancelText={t('common.cancel')}
      >
        <p>{t('receipt.reverseBody')}</p>
        <Input.TextArea value={reason} onChange={e => setReason(e.target.value)} maxLength={200} showCount autoSize={{ minRows: 2 }}
          placeholder={t('receipt.reasonPlaceholder')} />
        {reverse.isError && <Alert type="error" showIcon style={{ marginTop: 12 }} title={errorText(reverse.error)} />}
      </Modal>
    </div>
  )
}

function ReceiptSheet({ r, showBalance, copy, original }: { r: Receipt; showBalance: boolean; copy: 'MEMBER' | 'OFFICE' | null; original: boolean }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const kind = r.voucherType === 'RECEIPT' ? 'receipt' : r.voucherType === 'PAYMENT' ? 'payment' : 'transfer'
  const cancelled = !!r.reversedByVoucherNo

  return (
    <article className={`receipt-sheet${cancelled ? ' is-cancelled' : ''}`}>
      {cancelled && <div className="receipt-stamp" aria-hidden>{t('receipt.cancelled')}</div>}
      <header className="receipt-head">
        <div className="receipt-sangha-kn" lang="kn">{r.sangha.nameKn}</div>
        <div className="receipt-sangha-en">{r.sangha.nameEn}</div>
        <div className="receipt-sangha-meta">
          {r.sangha.registrationNo && <span>{t('receipt.regNo')} {r.sangha.registrationNo}</span>}
          <span>{name(r.sangha.branchNameEn, r.sangha.branchNameKn)}</span>
          {(r.sangha.addressEn || r.sangha.addressKn) && <span>{name(r.sangha.addressEn ?? '', r.sangha.addressKn ?? '')}</span>}
          {r.sangha.phone && <span>☎ {r.sangha.phone}</span>}
        </div>
      </header>

      {copy && (
        // Both languages, and a different look per copy, so the two can be told apart at a glance even on a black-and-white printer
        <div className={`copy-banner copy-${copy.toLowerCase()}`}>
          <span lang="kn">{copy === 'MEMBER' ? 'ಸದಸ್ಯರ ಪ್ರತಿ' : 'ಕಚೇರಿ ಪ್ರತಿ'}</span>
          <span className="copy-banner-dot" aria-hidden>·</span>
          <span>{copy === 'MEMBER' ? 'MEMBER COPY' : 'OFFICE COPY'}</span>
        </div>
      )}

      <div className="receipt-title-row">
        <h1 className="receipt-title">{t(`receipt.kind.${kind}`)}</h1>
        <span className={`receipt-original${original ? '' : ' dup'}`}>{original ? t('receipt.original') : t('receipt.duplicate')}</span>
      </div>

      <dl className="receipt-facts">
        <div><dt>{r.voucherType === 'RECEIPT' ? t('receipt.no') : t('receipt.voucherNo')}</dt><dd className="num">{r.voucherNo}</dd></div>
        <div><dt>{t('receipt.date')}</dt><dd>{dayjs(r.businessDate).format('DD MMM YYYY')}, {dayjs(r.postedAt).format('h:mm a')}</dd></div>
        {r.member && <>
          <div><dt>{t('receipt.member')}</dt><dd><span className="num">{r.member.memberNo}</span> · {name(r.member.nameEn, r.member.nameKn)}</dd></div>
          <div><dt>{t('members.fatherOrSpouse')}</dt><dd>{r.member.fatherOrSpouse ?? '—'}</dd></div>
        </>}
      </dl>

      <table className="receipt-table">
        <thead>
          <tr>
            <th className="c">#</th>
            <th>{t('receipt.particulars')}</th>
            {showBalance && <th className="r">{t('receipt.balanceAfter')}</th>}
            <th className="r">{t('common.amount')}</th>
          </tr>
        </thead>
        <tbody>
          {r.lines.map((l, i) => (
            <tr key={i}>
              <td className="c">{i + 1}</td>
              <td>
                {name(l.nameEn, l.nameKn)}
                {l.accountNo && <span className="num muted"> · {l.accountNo}</span>}
                {r.voucherType === 'TRANSFER' && <span className="muted"> ({l.side === 'CR' ? t('member.pb.credit') : t('member.pb.debit')})</span>}
              </td>
              {showBalance && <td className="r">{l.balanceAfter !== null ? <Money value={l.balanceAfter} /> : ''}</td>}
              <td className="r"><Money value={l.amount} /></td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <td />
            <td><strong>{t('common.total')}</strong></td>
            {showBalance && <td />}
            <td className="r"><strong><Money value={r.total} /></strong></td>
          </tr>
        </tfoot>
      </table>

      <p className="receipt-words">{amountInWords(toPaise(r.total) ?? 0)}</p>

      <dl className="receipt-facts receipt-facts-small">
        <div><dt>{t('receipt.mode')}</dt><dd>{r.mode === 'CASH' ? t('member.pb.cash') : t('member.pb.transfer')}</dd></div>
        {r.narration && <div><dt>{t('common.narration')}</dt><dd>{r.narration}</dd></div>}
        {r.reversesVoucherNo && <div><dt>{t('receipt.reversesLabel')}</dt><dd className="num">{r.reversesVoucherNo}</dd></div>}
      </dl>

      <footer className="receipt-signs">
        <div><span className="sign-line" />{r.voucherType === 'PAYMENT' ? t('receipt.receivedBy') : t('receipt.memberSign')}</div>
        <div>
          <span className="sign-line" />
          {t('receipt.cashier')}: {r.makerName}
          {r.checkerName && <div className="small">{t('receipt.approvedBy')}: {r.checkerName}</div>}
        </div>
      </footer>
      <div className="receipt-foot muted small">{copy === 'OFFICE' ? t('receipt.officeFoot') : t('receipt.computerMade')}</div>
    </article>
  )
}

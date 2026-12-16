import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { GoldLoanView, GoldPhoto, MemberDetail } from '../../api/types'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'
import { addressText } from '../member/shared'
import { useGoldPhotoUrls } from './photos'

function PhotoSet({ loanId, photos, label }: { loanId: number; photos: GoldPhoto[]; label: React.ReactNode }) {
  const urls = useGoldPhotoUrls(loanId, photos)
  return (
    <div className="gold-rn-photoset">
      <div className="gold-rn-photolabel">{label}</div>
      <div className="gold-rn-photos">
        {photos.map((p, i) => (
          <figure key={p.seq}>
            {urls[i] ? <img src={urls[i]} alt="" /> : <div className="gold-photo-loading" />}
            <figcaption className="num">{dayjs(p.takenAt).format('DD-MM-YYYY')}</figcaption>
          </figure>
        ))}
      </div>
    </div>
  )
}

/**
 * The note given when the ornaments go back: what was pledged, how the loan was settled, photos at pledge and
 * at handover side by side, and the member's acknowledgement, on one A4 sheet in Kannada and English.
 */
export default function GoldReturnNote() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const loan = useQuery({ queryKey: ['gold', id], queryFn: () => api<GoldLoanView>(`/gold/${id}`) })
  const l = loan.data
  const member = useQuery({ queryKey: ['member', String(l?.memberId)], queryFn: () => api<MemberDetail>(`/members/${l!.memberId}`), enabled: !!l })
  const m = member.data

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A4 portrait; margin: 0; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  if (loan.isLoading || member.isLoading) return <div className="page"><Skeleton active /></div>
  if (!l) return <div className="page"><Alert type="error" showIcon title={errorText(loan.error)} /></div>
  if (l.status !== 'CLOSED') return <div className="page"><Alert type="info" showIcon title={t('gold.rn.notClosed')} /></div>

  const kn = (k: string, o?: object) => t(k, { ...o, lng: 'kn' })
  const en = (k: string, o?: object) => t(k, { ...o, lng: 'en' })
  const L = (k: string) => i18n.language === 'kn'
    ? <>{kn(k)} <span className="bond-en">/ {en(k)}</span></>
    : <>{en(k)} <span className="bond-en">/ {kn(k)}</span></>
  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : ''
  const money = (v: string | number) => `₹ ${formatMoney(typeof v === 'number' ? v.toFixed(2) : v)}`

  // How the loan was settled, from its vouchers (reversed ones left out)
  const live = l.transactions.filter(x => !x.reversed)
  const closing = live.find(x => x.kind === 'CLOSURE')
  // Repayments reduce the loan, so their principal is a negative movement on the loan account
  const paidIn = (x: { principal: string; interest: string; penal: string }) => Math.abs(Number(x.principal)) + Math.abs(Number(x.interest)) + Math.abs(Number(x.penal))
  const repaidBefore = live.filter(x => x.kind === 'PAYMENT').reduce((s, x) => s + Math.abs(Number(x.principal)), 0)
  const atClose = closing ? paidIn(closing) : 0
  const totalPaid = live.filter(x => x.kind === 'PAYMENT' || x.kind === 'CLOSURE').reduce((s, x) => s + paidIn(x), 0)
  const pledge = l.photos.filter(p => p.stage === 'PLEDGE').slice(0, 2)
  const handover = l.photos.filter(p => p.stage === 'RELEASE').slice(0, 2)
  const pieces = l.items.reduce((s, i) => s + i.pieces, 0)
  const ack = {
    name: l.releasedTo ?? l.memberName, count: l.items.length, pieces, grams: Number(l.netWeight).toFixed(3), packet: l.packetNo,
    date: date(l.closedOn), time: l.releasedAt ? dayjs(l.releasedAt).format('h:mm a') : '',
  }

  return (
    <div className="page bond-page gold-receipt-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Space>
          <span className="muted small">{t('gold.r.paperHint')}</span>
          <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('gold.rn.print')}</Button>
        </Space>
      </div>

      <article className="fd-bond gold-receipt gold-return-note">
        <div className="fd-bond-frame">
          <Letterhead branch={{ code: l.branchCode }} />
          <div className="fd-bond-title">
            <div className="kn" lang="kn">{kn('gold.rn.title')}</div>
            <div className="en">{en('gold.rn.title')}</div>
          </div>
          <div className="fd-bond-refs gold-receipt-refs">
            <span>{L('gold.loanNo')}: <strong className="num">{l.accountNo}</strong></span>
            <span>{L('gold.rn.returnedOn')}: <strong className="num">{date(l.closedOn)}</strong>{ack.time && <span className="num small"> {ack.time}</span>}</span>
            <div className="gold-receipt-packet"><span>{L('gold.packetNo')}</span><strong className="num">{l.packetNo}</strong></div>
          </div>

          <table className="fd-bond-table">
            <tbody>
              <tr>
                <th>{L('gold.r.borrower')}</th><td><strong>{m?.nameKn ? `${m.nameKn} (${l.memberName})` : l.memberName}</strong></td>
                <th>{L('fd.memberNo')}</th><td className="num">{l.memberNo}</td>
              </tr>
              <tr>
                <th>{L('gold.rn.receivedBy')}</th><td><strong>{l.releasedTo ?? l.memberName}</strong></td>
                <th>{L('fd.d.mobile')}</th><td className="num">{m?.phone ?? ''}</td>
              </tr>
              <tr><th>{L('fd.d.address')}</th><td colSpan={3}>{addressText(m?.addresses[0]) || m?.addressKn || m?.addressEn || ''}</td></tr>
            </tbody>
          </table>

          <div className="fd-bond-section">{L('gold.rn.ornaments')}</div>
          <table className="fd-bond-table gold-receipt-items">
            <thead>
              <tr>
                <th>#</th><th>{L('gold.kind')}</th><th>{L('gold.pieces')}</th><th>{L('gold.gross')}</th><th>{L('gold.deduction')}</th>
                <th>{L('gold.net')}</th><th>{L('gold.carat')}</th><th>{L('gold.rn.checked')}</th>
              </tr>
            </thead>
            <tbody>
              {l.items.map(i => (
                <tr key={i.seq}>
                  <td className="num">{i.seq}</td>
                  <td>{i18n.language === 'kn' ? kn(`gold.kinds.${i.kind}`) : en(`gold.kinds.${i.kind}`)}{i.description ? ` – ${i.description}` : ''}</td>
                  <td className="num">{i.pieces}</td>
                  <td className="num">{Number(i.grossWeight).toFixed(3)}</td>
                  <td className="num">{Number(i.deduction).toFixed(3)}</td>
                  <td className="num"><strong>{Number(i.netWeight).toFixed(3)}</strong></td>
                  <td className="num">{Number(i.carat)} ct</td>
                  <td className="gold-rn-tick">✓</td>
                </tr>
              ))}
              <tr className="is-total">
                <td colSpan={2}><strong>{L('gold.total')}</strong></td>
                <td className="num">{pieces}</td>
                <td className="num">{Number(l.grossWeight).toFixed(3)}</td>
                <td className="num">{(Number(l.grossWeight) - Number(l.netWeight)).toFixed(3)}</td>
                <td className="num"><strong>{Number(l.netWeight).toFixed(3)}</strong></td>
                <td /><td />
              </tr>
            </tbody>
          </table>

          <div className="fd-bond-section">{L('gold.rn.settlement')}</div>
          <table className="fd-bond-table">
            <tbody>
              <tr>
                <th>{L('gold.loanAmount')}</th><td className="num">{money(l.principal)} <span className="muted small">({date(l.sanctionedOn)})</span></td>
                <th>{L('gold.rn.repaidBefore')}</th><td className="num">{money(repaidBefore)}</td>
              </tr>
              <tr>
                <th>{L('gold.rn.interestPaid')}</th><td className="num">{money(l.interestPaid)}</td>
                <th>{L('gold.rn.penalPaid')}</th><td className="num">{money(l.penalPaid)}</td>
              </tr>
              <tr>
                <th>{L('gold.rn.paidAtClose')}</th>
                <td className="num"><strong>{money(atClose)}</strong> {closing && <span className="small">({closing.via === 'CASH' ? en('fd.viaCash') : closing.viaAccountNo} · {closing.voucherNo})</span>}</td>
                <th>{L('gold.rn.totalPaid')}</th><td className="num"><strong>{money(totalPaid)}</strong></td>
              </tr>
              <tr><th>{L('gold.rn.outstanding')}</th><td className="num" colSpan={3}><strong>₹ 0.00</strong> · {L('gold.rn.fullyRepaid')}</td></tr>
            </tbody>
          </table>
          <p className="gold-receipt-words">{amountInWords(toPaise(totalPaid.toFixed(2)) ?? 0)}</p>

          {(pledge.length > 0 || handover.length > 0) && (
            <div className="gold-rn-compare">
              {pledge.length > 0 && <PhotoSet loanId={l.id} photos={pledge} label={L('gold.rn.atPledge')} />}
              {handover.length > 0 && <PhotoSet loanId={l.id} photos={handover} label={L('gold.rn.atReturn')} />}
            </div>
          )}

          <p className="fd-bond-cert" lang="kn">{kn('gold.rn.ack', ack)}</p>
          <p className="fd-bond-cert en">{en('gold.rn.ack', ack)}</p>

          <footer className="fd-bond-signs">
            <div><span />{L('gold.rn.memberSign')}</div>
            <div className="fd-bond-seal" aria-hidden="true"><span>{kn('fd.bond.seal')}<br />{en('fd.bond.seal')}</span></div>
            <div><span />{L('gold.rn.handedBy')}{closing ? `: ${closing.by}` : ''}</div>
            <div><span />{L('gold.r.manager')}</div>
          </footer>
          <div className="fd-bond-ref muted">{l.closeVoucherNo ? t('fd.receiptRef', { no: l.closeVoucherNo }) : ''}</div>
        </div>
      </article>
    </div>
  )
}

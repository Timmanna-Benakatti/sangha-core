import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { GoldLoanView, MemberDetail } from '../../api/types'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'
import { addressText } from '../member/shared'
import { useGoldPhotoUrls } from './photos'

/**
 * The pledge receipt handed to the borrower: the ornaments as weighed and valued, the loan's terms, and
 * signatures, on one A4 sheet in Kannada and English. It is shown again when the gold is returned.
 */
export default function GoldReceipt() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const loan = useQuery({ queryKey: ['gold', id], queryFn: () => api<GoldLoanView>(`/gold/${id}`) })
  const l = loan.data
  const member = useQuery({ queryKey: ['member', String(l?.memberId)], queryFn: () => api<MemberDetail>(`/members/${l!.memberId}`), enabled: !!l })
  const m = member.data
  // Up to four photos fit on the sheet; the rest stay on the loan page
  const shown = (l?.photos ?? []).filter(p => p.stage === 'PLEDGE').slice(0, 4)
  const urls = useGoldPhotoUrls(l?.id ?? 0, shown)

  useEffect(() => {
    // No page margins, so the browser prints nothing outside the frame
    const el = document.createElement('style')
    el.textContent = '@page { size: A4 portrait; margin: 0; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  if (loan.isLoading || member.isLoading) return <div className="page"><Skeleton active /></div>
  if (!l) return <div className="page"><Alert type="error" showIcon title={errorText(loan.error)} /></div>

  const kn = (k: string, o?: object) => t(k, { ...o, lng: 'kn' })
  const en = (k: string, o?: object) => t(k, { ...o, lng: 'en' })
  const L = (k: string) => i18n.language === 'kn'
    ? <>{kn(k)} <span className="bond-en">/ {en(k)}</span></>
    : <>{en(k)} <span className="bond-en">/ {kn(k)}</span></>
  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : ''
  const money = (v: string | number) => `₹ ${formatMoney(typeof v === 'number' ? v.toFixed(2) : v)}`
  const net = Number(l.principal) - Number(l.processingFee) - Number(l.appraisalFee)
  const terms = {
    amount: formatMoney(l.principal), rate: Number(l.rate).toFixed(2), penal: Number(l.penalRate).toFixed(2), due: date(l.dueDate ?? l.appliedOn),
    days: l.minInterestDays,
  }

  return (
    <div className="page bond-page gold-receipt-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Space>
          <span className="muted small">{t('gold.r.paperHint')}</span>
          <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('gold.r.print')}</Button>
        </Space>
      </div>

      <article className={`fd-bond gold-receipt${l.status === 'CLOSED' ? ' is-closed' : ''}`} data-closed={`${kn('gold.r.returnedMark')} / ${en('gold.r.returnedMark')}`}>
        <div className="fd-bond-frame">
          <Letterhead branch={{ code: l.branchCode }} />
          <div className="fd-bond-title">
            <div className="kn" lang="kn">{kn('gold.r.title')}</div>
            <div className="en">{en('gold.r.title')}</div>
          </div>
          <div className="fd-bond-refs gold-receipt-refs">
            <span>{L('gold.loanNo')}: <strong className="num">{l.accountNo ?? `#${l.id}`}</strong></span>
            <span>{L('gold.sanctionedOn')}: <strong className="num">{date(l.sanctionedOn ?? l.appliedOn)}</strong></span>
            <div className="gold-receipt-packet">
              <span>{L('gold.packetNo')}</span>
              <strong className="num">{l.packetNo}</strong>
            </div>
          </div>

          <table className="fd-bond-table">
            <tbody>
              <tr>
                <th>{L('gold.r.borrower')}</th><td><strong>{m?.nameKn ? `${m.nameKn} (${l.memberName})` : l.memberName}</strong></td>
                <th>{L('fd.memberNo')}</th><td className="num">{l.memberNo}</td>
              </tr>
              <tr>
                <th>{L('fd.d.fatherOrSpouse')}</th><td>{m?.fatherOrSpouse ?? ''}</td>
                <th>{L('fd.d.mobile')}</th><td className="num">{m?.phone ?? ''}</td>
              </tr>
              <tr><th>{L('fd.d.address')}</th><td colSpan={3}>{addressText(m?.addresses[0]) || m?.addressKn || m?.addressEn || ''}</td></tr>
            </tbody>
          </table>

          <div className="fd-bond-section">{L('gold.ornaments')}</div>
          <table className="fd-bond-table gold-receipt-items">
            <thead>
              <tr>
                <th>#</th><th>{L('gold.kind')}</th><th>{L('gold.pieces')}</th><th>{L('gold.gross')}</th><th>{L('gold.deduction')}</th>
                <th>{L('gold.net')}</th><th>{L('gold.carat')}</th><th>{L('gold.value')}</th>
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
                  <td className="num">{money(i.value)}</td>
                </tr>
              ))}
              <tr className="gold-receipt-total">
                <td colSpan={2}><strong>{L('gold.total')}</strong></td>
                <td className="num">{l.items.reduce((a, i) => a + i.pieces, 0)}</td>
                <td className="num">{Number(l.grossWeight).toFixed(3)}</td>
                <td className="num">{(Number(l.grossWeight) - Number(l.netWeight)).toFixed(3)}</td>
                <td className="num"><strong>{Number(l.netWeight).toFixed(3)}</strong></td>
                <td />
                <td className="num"><strong>{money(l.goldValue)}</strong></td>
              </tr>
            </tbody>
          </table>

          <table className="fd-bond-table" style={{ marginTop: 8 }}>
            <tbody>
              <tr>
                <th>{L('gold.goldRateUsed')}</th><td className="num">{money(l.goldRate)} / g (22 ct)</td>
                <th>{L('gold.loanAmount')}</th><td className="num"><strong>{money(l.principal)}</strong></td>
              </tr>
              <tr>
                <th>{L('gold.rate')}</th><td className="num">{Number(l.rate).toFixed(2)}% {i18n.language === 'kn' ? kn('fd.perYear') : en('fd.perYear')}</td>
                <th>{L('gold.r.fees')}</th><td className="num">{money(Number(l.processingFee) + Number(l.appraisalFee))}</td>
              </tr>
              <tr>
                <th>{L('gold.dueOn')}</th><td className="num"><strong>{date(l.dueDate)}</strong></td>
                <th>{L('gold.netPayout')}</th><td className="num"><strong>{money(net)}</strong> ({l.disburseTo === 'CASH' ? en('fd.viaCash') : l.disburseAccountNo})</td>
              </tr>
            </tbody>
          </table>
          <p className="gold-receipt-words">{amountInWords(toPaise(l.principal) ?? 0)}</p>

          {shown.length > 0 && <>
            <div className="fd-bond-section">{L('gold.p.title')}</div>
            <div className="gold-receipt-photos">
              {shown.map((p, i) => (
                <figure key={p.seq}>
                  {urls[i] ? <img src={urls[i]} alt="" /> : <div className="gold-photo-loading" />}
                  <figcaption className="num">{p.seq}</figcaption>
                </figure>
              ))}
            </div>
          </>}

          <p className="fd-bond-cert" lang="kn">{kn('gold.r.terms', terms)}</p>
          <p className="fd-bond-cert en">{en('gold.r.terms', terms)}</p>
          <p className="fd-bond-cert" lang="kn">{kn('gold.r.declaration')}</p>
          <p className="fd-bond-cert en">{en('gold.r.declaration')}</p>

          <footer className="fd-bond-signs">
            <div><span />{L('gold.r.borrowerSign')}</div>
            <div className="fd-bond-seal" aria-hidden="true"><span>{kn('fd.bond.seal')}<br />{en('fd.bond.seal')}</span></div>
            <div><span />{L('gold.appraiser')}{l.appraiser ? `: ${l.appraiser}` : ''}</div>
            <div><span />{L('gold.r.manager')}</div>
          </footer>

          {l.status === 'CLOSED' && (
            <p className="gold-receipt-returned">
              {kn('gold.r.returned', { date: date(l.closedOn), name: l.releasedTo })}<br />
              <span className="bond-en">{en('gold.r.returned', { date: date(l.closedOn), name: l.releasedTo })}</span>
            </p>
          )}
          <div className="fd-bond-ref muted">{l.openVoucherNo ? t('fd.receiptRef', { no: l.openVoucherNo }) : ''}{l.createdBy ? ` · ${l.createdBy}` : ''}</div>
        </div>
      </article>
    </div>
  )
}

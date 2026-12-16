import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useSanghaProfile } from '../../api/queries'
import type { FdView, MemberDetail } from '../../api/types'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText } from '../../i18n'
import { amountInWords, formatMoney, toPaise } from '../../lib/money'
import { addressText } from '../member/shared'
import { periodText } from './fdText'

/**
 * The FD bond handed to the depositor: one A4 landscape page in Kannada and English, with the deposit's terms,
 * nominees, the society's undertaking to repay, and places for signatures and the society's seal.
 */
export default function FdBond() {
  const { accountNo = '' } = useParams()
  const { t, i18n } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const profile = useSanghaProfile()
  const fd = useQuery({ queryKey: ['fd', accountNo], queryFn: () => api<FdView>(`/fd/${accountNo}`) })
  const f = fd.data
  const member = useQuery({ queryKey: ['member', String(f?.memberId)], queryFn: () => api<MemberDetail>(`/members/${f!.memberId}`), enabled: !!f })
  const m = member.data

  useEffect(() => {
    const el = document.createElement('style')
    // No page margins: Chrome then has no room for its date, title and address lines; the sheet keeps its own white space
    el.textContent = '@page { size: A4 landscape; margin: 0; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  if (fd.isLoading || member.isLoading) return <div className="page"><Skeleton active /></div>
  if (!f) return <div className="page"><Alert type="error" showIcon title={errorText(fd.error)} /></div>

  // Every label in both languages, the reader's language first
  const kn = (k: string, o?: object) => t(k, { ...o, lng: 'kn' })
  const en = (k: string, o?: object) => t(k, { ...o, lng: 'en' })
  const L = (k: string) => i18n.language === 'kn'
    ? <>{kn(k)} <span className="bond-en">/ {en(k)}</span></>
    : <>{en(k)} <span className="bond-en">/ {kn(k)}</span></>
  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : ''
  const money = (v: string) => `₹ ${formatMoney(v)}`
  const payout = f.interestMode !== 'CUMULATIVE'
  const nominees = (m?.family ?? []).filter(x => x.isNominee)
  const sangha = profile.data
  const terms = {
    name: m?.nameKn ? `${m.nameKn} (${f.memberName})` : f.memberName,
    memberNo: f.memberNo, amount: formatMoney(f.principal), words: amountInWords(toPaise(f.principal) ?? 0),
    period: periodText(f.tenureDays, t), from: date(f.openedOn), to: date(f.maturityDate),
    rate: Number(f.rate).toFixed(2), maturity: formatMoney(f.maturityAmount),
  }

  return (
    <div className="page bond-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Space>
          <span className="muted small">{t('fd.bond.paperHint')}</span>
          <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('fd.bond.print')}</Button>
        </Space>
      </div>

      <article className={`fd-bond${f.status === 'CLOSED' ? ' is-closed' : ''}`} data-closed={`${kn('fd.bond.closedMark')} / ${en('fd.bond.closedMark')}`}>
        <div className="fd-bond-frame">
          <Letterhead branch={{ code: f.branchCode }} />

          <div className="fd-bond-title">
            <div className="kn" lang="kn">{kn('fd.bond.title')}</div>
            <div className="en">{en('fd.bond.title')}</div>
          </div>

          <div className="fd-bond-refs">
            <span>{L('fd.bond.certNo')}: <strong className="num">{f.accountNo}</strong></span>
            <span>{L('fd.bond.issuedOn')}: <strong className="num">{date(f.openedOn)}</strong></span>
          </div>

          <table className="fd-bond-table">
            <tbody>
              <tr>
                <th>{L('fd.bond.memberName')}</th><td><strong>{terms.name}</strong></td>
                <th>{L('fd.memberNo')}</th><td className="num">{f.memberNo}</td>
              </tr>
              <tr>
                <th>{L('fd.d.fatherOrSpouse')}</th><td>{m?.fatherOrSpouse ?? f.fatherOrSpouse ?? ''}</td>
                <th>{L('fd.d.mobile')}</th><td className="num">{m?.phone ?? ''}</td>
              </tr>
              <tr>
                <th>{L('fd.d.address')}</th><td colSpan={3}>{addressText(m?.addresses[0]) || m?.addressKn || m?.addressEn || ''}</td>
              </tr>
              <tr>
                <th>{L('fd.fdNo')}</th><td className="num"><strong>{f.accountNo}</strong></td>
                <th>{L('fd.principal')}</th><td className="num"><strong>{money(f.principal)}</strong></td>
              </tr>
              <tr>
                <th>{L('fd.scheme')}</th><td>{i18n.language === 'kn' ? f.schemeNameKn : f.schemeNameEn}</td>
                <th>{L('fd.bond.rate')}</th><td className="num">{terms.rate}%{f.premiumKind ? ` (${t(`fd.premium.${f.premiumKind}`, { rate: Number(f.premium).toFixed(2) })})` : ''}</td>
              </tr>
              <tr>
                <th>{L('fd.period')}</th><td>{terms.period}{terms.period !== t('fd.days', { count: f.tenureDays }) && <span className="num"> ({t('fd.days', { count: f.tenureDays })})</span>}</td>
                <th>{L('fd.d.payoutFrequency')}</th><td>{t(`fd.modesShort.${f.interestMode}`)}{payout && f.payoutAccountNo ? ` → ${f.payoutAccountNo}` : ''}</td>
              </tr>
              <tr>
                <th>{L('fd.opens')}</th><td className="num">{date(f.openedOn)}</td>
                <th>{L('fd.matures')}</th><td className="num"><strong>{date(f.maturityDate)}</strong></td>
              </tr>
              <tr className="fd-bond-maturity">
                <th>{L('fd.maturityAmount')}</th>
                <td colSpan={3}>
                  <strong className="num">{money(f.maturityAmount)}</strong>
                  {payout && f.schedule[0] && <span className="small"> · {t(`fd.every.${f.interestMode}`)} {money(f.schedule[0].interest)}</span>}
                </td>
              </tr>
            </tbody>
          </table>

          <div className="fd-bond-section">{L('fd.d.nominees')}</div>
          <table className="fd-bond-table">
            <tbody>
              {nominees.length === 0
                ? <tr><td colSpan={4} className="muted">{t('fd.bond.noNominee')}</td></tr>
                : nominees.map(n => (
                  <tr key={n.seq}>
                    <th>{L('fd.bond.nomineeName')}</th><td><strong>{n.name}</strong></td>
                    <th>{L('fd.d.relation')}</th><td>{n.relationship}{n.age !== null ? `, ${t('fd.d.age')} ${n.age}` : ''} · <span className="num">{Number(n.nomineePercent).toFixed(0)}%</span></td>
                  </tr>
                ))}
            </tbody>
          </table>

          <p className="fd-bond-cert" lang="kn">{kn(payout ? 'fd.bond.certifyPayout' : 'fd.bond.certify', { ...terms, sangha: sangha?.nameKn ?? '', every: kn(`fd.modesShort.${f.interestMode}`) })}</p>
          <p className="fd-bond-cert en">{en(payout ? 'fd.bond.certifyPayout' : 'fd.bond.certify', { ...terms, sangha: sangha?.nameEn ?? '', every: en(`fd.modesShort.${f.interestMode}`).toLowerCase() })}</p>

          <footer className="fd-bond-signs">
            <div><span />{L('fd.sign.depositor')}</div>
            <div className="fd-bond-seal" aria-hidden="true"><span>{kn('fd.bond.seal')}<br />{en('fd.bond.seal')}</span></div>
            <div><span />{L('vouchers.sign.secretary')}</div>
            <div><span />{L('fd.bond.president')}</div>
          </footer>

          <p className="fd-bond-note">
            {kn('fd.bond.note')}<br />
            <span className="bond-en">{en('fd.bond.note')}</span>
          </p>
          {f.openVoucherNo && <div className="fd-bond-ref muted">{t('fd.receiptRef', { no: f.openVoucherNo })}{f.openedBy ? ` · ${f.openedBy}` : ''}</div>}
        </div>
      </article>
    </div>
  )
}

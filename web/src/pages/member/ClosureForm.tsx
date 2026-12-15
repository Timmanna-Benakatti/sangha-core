import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { ClosurePreview, MemberDetail, Receipt } from '../../api/types'
import { Money } from '../../components/Money'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, toPaise } from '../../lib/money'

/**
 * Application for closure of membership, filled in from the record: what will be paid back
 * (shares and savings) and what is not (admission fee and funds). Signed by the member before
 * the closure is sent for approval; the acknowledgement is signed when the cash is received.
 */
export default function ClosureForm() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const session = useBranchSession()
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<MemberDetail>(`/members/${id}`) })
  const preview = useQuery({ queryKey: ['closure', id], queryFn: () => api<ClosurePreview>(`/members/${id}/closure`) })
  const letterhead = useQuery({
    queryKey: ['receipt', String(member.data?.admissionVoucherId)],
    queryFn: () => api<Receipt>(`/vouchers/${member.data!.admissionVoucherId}/receipt`),
    enabled: !!member.data?.admissionVoucherId,
  })

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A4 portrait; margin: 12mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  const m = member.data
  const p = preview.data
  if (member.isLoading || preview.isLoading) return <div className="page"><Skeleton active /></div>
  if (!m || !p) return <div className="page"><Alert type="error" showIcon title={errorText(member.error ?? preview.error)} /></div>

  const sangha = letterhead.data?.sangha ?? (session.data ? { ...session.data.sangha, registrationNo: null, addressEn: null, addressKn: null, phone: null } : undefined)
  const blank = <span className="form-blank" />
  const Field = ({ label, children, wide }: { label: string; children: ReactNode; wide?: boolean }) => (
    <div className={`form-field${wide ? ' wide' : ''}`}><span className="form-label">{label}</span><span className="form-value">{children ?? blank}</span></div>
  )
  const total = p.status === 'CLOSED' ? null : p.total

  return (
    <div className="page form-page">
      <Space className="no-print" style={{ marginBottom: 16 }} wrap>
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('mform.print')}</Button>
        <span className="muted small">{t('closure.formHint')}</span>
      </Space>

      <article className="form-sheet">
        <header className="receipt-head">
          <div className="receipt-sangha-kn" lang="kn">{sangha?.nameKn}</div>
          <div className="receipt-sangha-en">{sangha?.nameEn}</div>
          <div className="receipt-sangha-meta">
            {sangha?.registrationNo && <span>{t('receipt.regNo')} {sangha.registrationNo}</span>}
            <span>{name(m.homeBranchNameEn, m.homeBranchNameKn)}</span>
          </div>
        </header>

        <h1 className="form-title" style={{ marginTop: 16 }}><span lang="kn">ಸದಸ್ಯತ್ವ ಮುಕ್ತಾಯ ಅರ್ಜಿ</span> · Application for Closure of Membership</h1>
        <p className="form-to">{t('mform.to')}</p>
        <p className="form-letter">{t('closure.letter', { name: m.nameEn, no: m.memberNo })}</p>

        <section>
          <h2>{t('mform.membership')}</h2>
          <div className="form-grid">
            <Field label={t('members.memberNo')}><span className="num">{m.memberNo}</span></Field>
            <Field label={t('member.summary.memberSince')}>{dayjs(m.joinedOn).format('DD-MM-YYYY')}</Field>
            <Field label={t('wizard.member.nameEn')}>{m.nameEn}</Field>
            <Field label={t('members.fatherOrSpouse')}>{m.fatherOrSpouse}</Field>
            <Field label={t('members.phone')}><span className="num">{m.phone}</span></Field>
            <Field label={t('closure.applicationDate')}>{p.applicationOn ? dayjs(p.applicationOn).format('DD-MM-YYYY') : null}</Field>
            <Field label={t('closure.reason')} wide>{p.closureReason}</Field>
          </div>
        </section>

        <section className="form-avoid-break">
          <h2>{t('closure.refund')}</h2>
          <table className="form-table">
            <thead><tr><th>{t('member.pb.account')}</th><th className="r">{t('common.amount')}</th></tr></thead>
            <tbody>
              {p.refund.map(l => (
                <tr key={l.accountNo}><td>{name(l.nameEn, l.nameKn)} <span className="num muted">· {l.accountNo}</span></td><td className="r"><Money value={l.balance} /></td></tr>
              ))}
              <tr className="form-total">
                <td>{t('closure.payInCash')}{total && <span className="muted small"> ({amountInWords(toPaise(total) ?? 0)})</span>}</td>
                <td className="r">{total ? <Money value={total} /> : ''}</td>
              </tr>
            </tbody>
          </table>
          {p.notRefunded.length > 0 && (
            <p className="small" style={{ marginTop: 6 }}>
              {t('closure.keptLine')}: {p.notRefunded.map(k => `${name(k.nameEn, k.nameKn)} ₹${Number(k.amount).toFixed(2)}`).join(', ')}
            </p>
          )}
        </section>

        <section className="form-avoid-break">
          <h2>{t('mform.declarationTitle')}</h2>
          <p className="form-declaration" lang="kn">
            ನನ್ನ ಸದಸ್ಯತ್ವವನ್ನು ಮುಕ್ತಾಯಗೊಳಿಸಲು ಕೋರುತ್ತೇನೆ. ಮೇಲಿನ ಷೇರು ಮತ್ತು ಉಳಿತಾಯ ಮೊತ್ತವನ್ನು ಪಡೆದ ನಂತರ ಸಂಘದಿಂದ ನನಗೆ ಯಾವುದೇ ಬಾಕಿ ಇರುವುದಿಲ್ಲ.
            ಪ್ರವೇಶ ಶುಲ್ಕ ಮತ್ತು ನಿಧಿಗಳು ಹಿಂತಿರುಗುವುದಿಲ್ಲ ಎಂದು ನನಗೆ ತಿಳಿದಿದೆ. ನನ್ನ ಪಾಸ್‌ಬುಕ್ ಮತ್ತು ಷೇರು ಪ್ರಮಾಣಪತ್ರವನ್ನು ಹಿಂತಿರುಗಿಸುತ್ತೇನೆ.
          </p>
          <p className="form-declaration">
            I request the closure of my membership. On receiving the share and savings amounts above, I will have no further claim on
            the Society. I understand that the admission fee and funds are not refunded. I return my passbook and share certificate.
          </p>
        </section>

        <div className="form-signs">
          <div><div className="form-sign-box" />{t('mform.applicantSign')}<div className="small muted">{t('mform.place')}: ________ {t('receipt.date')}: ________</div></div>
          <div><div className="form-sign-box" />{t('closure.witness')}</div>
        </div>

        <section className="form-office form-avoid-break">
          <h2>{t('mform.officeUse')}</h2>
          <div className="form-grid">
            <Field label={t('closure.preparedBy')}>{null}</Field>
            <Field label={t('closure.approvedBy')}>{null}</Field>
            <Field label={t('closure.payoutVoucher')}>{null}</Field>
            <Field label={t('receipt.date')}>{p.closedOn ? dayjs(p.closedOn).format('DD-MM-YYYY') : null}</Field>
          </div>
          <div className="form-signs form-signs-office">
            <div><div className="form-sign-box" />{t('mform.secretary')}</div>
            <div><div className="form-sign-box" />{t('mform.president')}</div>
          </div>
        </section>

        <section className="form-avoid-break closure-ack">
          <h2>{t('closure.ackTitle')}</h2>
          <p className="form-declaration">{t('closure.ack', { no: m.memberNo })}</p>
          <div className="form-signs"><div /><div><div className="form-sign-box" />{t('closure.receivedBy')}</div></div>
        </section>
      </article>
    </div>
  )
}

import { ArrowLeftOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Space } from 'antd'
import dayjs from 'dayjs'
import { useEffect, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { AddressDto, MemberDetail, Receipt } from '../../api/types'
import { Money } from '../../components/Money'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, toPaise } from '../../lib/money'
import { useDocUrl } from './shared'

/**
 * The membership application form, filled in from the member's record, for the member to sign
 * and the office to file. Anything not yet recorded prints as a blank line to fill by hand.
 */
export default function MembershipForm() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<MemberDetail>(`/members/${id}`) })
  const m = member.data
  const admission = useQuery({
    queryKey: ['receipt', String(m?.admissionVoucherId)],
    queryFn: () => api<Receipt>(`/vouchers/${m!.admissionVoucherId}/receipt`),
    enabled: !!m?.admissionVoucherId,
  })
  const session = useBranchSession()
  const photo = useDocUrl(id, 'PHOTO', !!m?.documents.includes('PHOTO'))
  const signature = useDocUrl(id, 'SIGNATURE', !!m?.documents.includes('SIGNATURE'))

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A4 portrait; margin: 12mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  if (member.isLoading) return <div className="page"><Skeleton active /></div>
  if (member.isError || !m) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>

  // The letterhead comes with the admission receipt; members brought over from old books have none, so fall back to the session
  const sangha = admission.data?.sangha ?? (session.data ? { ...session.data.sangha, registrationNo: null, addressEn: null, addressKn: null, phone: null } : undefined)
  const blank = <span className="form-blank" />
  const v = (x: ReactNode) => (x === null || x === undefined || x === '' ? blank : x)
  const addr = (a?: AddressDto) => a && (a.line || a.villageCity)
    ? [a.line, a.villageCity, a.taluk, a.district, a.state, a.pin].filter(Boolean).join(', ') : null
  const current = m.addresses.find(a => a.kind === 'CURRENT')
  const permanent = m.addresses.find(a => a.kind === 'PERMANENT')
  const gender = m.gender === 'M' ? t('admit.male') : m.gender === 'F' ? t('admit.female') : m.gender === 'O' ? t('admit.other') : null
  const marital = m.maritalStatus ? t(`wizard.member.${m.maritalStatus.toLowerCase()}`) : null
  const Field = ({ label, children, wide }: { label: string; children: ReactNode; wide?: boolean }) => (
    <div className={`form-field${wide ? ' wide' : ''}`}><span className="form-label">{label}</span><span className="form-value">{v(children)}</span></div>
  )
  // Family table: always at least three rows, so more can be written in by hand
  const familyRows = [...m.family.map(f => f as typeof f | null), ...Array(Math.max(0, 3 - m.family.length)).fill(null)]

  return (
    <div className="page form-page">
      <Space className="no-print" style={{ marginBottom: 16 }} wrap>
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('mform.print')}</Button>
        <span className="muted small">{t('mform.hint')}</span>
      </Space>

      <article className="form-sheet">
        <header className="receipt-head">
          <div className="receipt-sangha-kn" lang="kn">{sangha?.nameKn}</div>
          <div className="receipt-sangha-en">{sangha?.nameEn}</div>
          <div className="receipt-sangha-meta">
            {sangha?.registrationNo && <span>{t('receipt.regNo')} {sangha.registrationNo}</span>}
            <span>{name(m.homeBranchNameEn, m.homeBranchNameKn)}</span>
            {sangha && (sangha.addressEn || sangha.addressKn) && <span>{name(sangha.addressEn ?? '', sangha.addressKn ?? '')}</span>}
            {sangha?.phone && <span>☎ {sangha.phone}</span>}
          </div>
        </header>

        <div className="form-title-row">
          <div>
            <h1 className="form-title"><span lang="kn">ಸದಸ್ಯತ್ವ ಅರ್ಜಿ</span> · Membership Application</h1>
            <p className="form-to">{t('mform.to')}</p>
            <p className="form-letter">{t('mform.letter', { name: m.nameEn })}</p>
          </div>
          <div className="form-photo">{photo.data ? <img src={photo.data} alt="" /> : <span>{t('mform.photo')}</span>}</div>
        </div>

        <section>
          <h2>{t('mform.membership')}</h2>
          <div className="form-grid">
            <Field label={t('members.memberNo')}><span className="num">{m.memberNo}</span></Field>
            <Field label={t('member.summary.memberSince')}>{dayjs(m.joinedOn).format('DD-MM-YYYY')}</Field>
            <Field label={t('members.homeBranch')}>{name(m.homeBranchNameEn, m.homeBranchNameKn)}</Field>
            <Field label={t('mform.receiptNo')}>{admission.data && <span className="num">{admission.data.voucherNo}</span>}</Field>
            <Field label={t('member.summary.oldNo')}>{m.oldAccountNo}</Field>
            <Field label={t('member.profile.referredBy')}>{m.referrerMemberNo && `${m.referrerMemberNo}${m.referrerName ? ` ${m.referrerName}` : ''}`}</Field>
          </div>
        </section>

        <section>
          <h2>{t('member.profile.personal')}</h2>
          <div className="form-grid">
            <Field label={t('wizard.member.nameEn')} wide>{m.nameEn}</Field>
            <Field label={t('wizard.member.nameKn')} wide>{m.nameKn}</Field>
            <Field label={t('members.fatherOrSpouse')}>{m.fatherOrSpouse}</Field>
            <Field label={t('wizard.member.motherName')}>{m.motherName}</Field>
            <Field label={t('admit.gender')}>{gender}</Field>
            <Field label={t('wizard.member.dob')}>{m.dateOfBirth && `${dayjs(m.dateOfBirth).format('DD-MM-YYYY')} (${t('member.summary.age', { n: dayjs(m.joinedOn).diff(m.dateOfBirth, 'year') })})`}</Field>
            <Field label={t('wizard.member.marital')}>{marital}</Field>
            <Field label={t('wizard.member.occupation')}>{m.occupation}</Field>
            <Field label={t('wizard.member.income')}>{m.monthlyIncome && <Money value={m.monthlyIncome} />}</Field>
            <Field label={t('members.phone')}><span className="num">{m.phone}</span></Field>
            <Field label={t('wizard.member.whatsapp')}><span className="num">{m.whatsapp}</span></Field>
            <Field label={t('wizard.member.email')}>{m.email}</Field>
          </div>
        </section>

        <section>
          <h2>{t('member.profile.address')}</h2>
          <div className="form-grid">
            <Field label={t('wizard.address.current')} wide>{addr(current)}</Field>
            <Field label={t('wizard.address.permanent')} wide>{permanent?.sameAsCurrent ? t('member.profile.sameAsCurrent') : addr(permanent)}</Field>
          </div>
        </section>

        <section>
          <h2>{t('mform.kyc')}</h2>
          <div className="form-grid">
            <Field label={t('members.aadhaar')}>{m.aadhaarLast4 && <span className="num">XXXX XXXX {m.aadhaarLast4}</span>}</Field>
            <Field label={t('wizard.docs.panNo')}><span className="num">{m.pan}</span></Field>
            <Field label={t('wizard.docs.voterNo')}><span className="num">{m.voterId}</span></Field>
            <Field label={t('wizard.refs.bank')}>{m.bank && `${m.bank.bankName}, ${m.bank.accountNoMasked}, ${m.bank.ifsc}`}</Field>
          </div>
        </section>

        <section className="form-avoid-break">
          <h2>{t('member.profile.family')}</h2>
          <table className="form-table">
            <thead><tr>
              <th>#</th><th>{t('wizard.family.name')}</th><th>{t('wizard.family.relation')}</th><th>{t('wizard.family.age')}</th>
              <th>{t('wizard.family.nominee')} %</th><th>{t('mform.nomineeSign')}</th>
            </tr></thead>
            <tbody>
              {familyRows.map((f, i) => (
                <tr key={i}>
                  <td>{i + 1}</td><td>{f?.name}</td><td>{f?.relationship}</td><td>{f?.age ?? ''}</td>
                  <td>{f?.isNominee ? `${Number(f.nomineePercent)}%` : ''}</td><td />
                </tr>
              ))}
            </tbody>
          </table>
        </section>

        {admission.data && (
          <section className="form-avoid-break">
            <h2>{t('mform.paid')}</h2>
            <table className="form-table">
              <tbody>
                {admission.data.lines.map((l, i) => (
                  <tr key={i}><td>{name(l.nameEn, l.nameKn)}{l.accountNo && <span className="num muted"> · {l.accountNo}</span>}</td><td className="r"><Money value={l.amount} /></td></tr>
                ))}
                <tr className="form-total"><td>{t('common.total')} <span className="muted small">({amountInWords(toPaise(admission.data.total) ?? 0)})</span></td><td className="r"><Money value={admission.data.total} /></td></tr>
              </tbody>
            </table>
          </section>
        )}

        <section className="form-avoid-break">
          <h2>{t('mform.declarationTitle')}</h2>
          <p className="form-declaration" lang="kn">
            ನಾನು ಮೇಲೆ ನೀಡಿರುವ ಮಾಹಿತಿ ನನಗೆ ತಿಳಿದಮಟ್ಟಿಗೆ ಸತ್ಯವಾಗಿದೆ. ಕರ್ನಾಟಕ ಸಹಕಾರ ಸಂಘಗಳ ಕಾಯ್ದೆ 1959, ನಿಯಮಗಳು 1960 ಮತ್ತು ಸಂಘದ ಉಪನಿಯಮಗಳಿಗೆ
            ಬದ್ಧನಾಗಿರುತ್ತೇನೆ. ನನ್ನ ವಿಳಾಸ ಅಥವಾ ವಿವರಗಳು ಬದಲಾದರೆ ಸಂಘಕ್ಕೆ ತಿಳಿಸುತ್ತೇನೆ.
          </p>
          <p className="form-declaration">
            I declare that the information given above is true to the best of my knowledge. I agree to abide by the Karnataka
            Co-operative Societies Act, 1959, the Rules, 1960 and the bye-laws of the Society, and to inform the Society of any change
            in my address or details.
          </p>
        </section>

        <div className="form-signs">
          <div>
            <div className="form-sign-box">{signature.data && <img src={signature.data} alt="" />}</div>
            {t('mform.applicantSign')}<div className="small muted">{t('mform.place')}: ________ {t('receipt.date')}: ________</div>
          </div>
          <div>
            <div className="form-sign-box" />
            {t('mform.introducerSign')}<div className="small muted">{t('members.memberNo')}: ________</div>
          </div>
        </div>

        <section className="form-office form-avoid-break">
          <h2>{t('mform.officeUse')}</h2>
          <div className="form-grid">
            <Field label={t('mform.resolution')}>{null}</Field>
            <Field label={t('receipt.date')}>{null}</Field>
            <Field label={t('member.summary.admittedBy')}>{m.admittedBy}</Field>
            <Field label={t('mform.checkedBy')}>{null}</Field>
          </div>
          <div className="form-signs form-signs-office">
            <div><div className="form-sign-box" />{t('mform.secretary')}</div>
            <div><div className="form-sign-box" />{t('mform.president')}</div>
          </div>
        </section>
      </article>
    </div>
  )
}

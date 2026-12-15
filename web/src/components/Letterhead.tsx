import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useLogoUrl, useSanghaProfile } from '../api/queries'
import { useLocalName } from '../i18n'

interface Props {
  /** The branch the paper is issued from; matched by code, or by English name when the code is not at hand. */
  branch?: { code?: string | null; nameEn?: string | null }
  className?: string
}

/**
 * The sangha's letterhead for every printed paper: receipts, vouchers and forms.
 * Name in Kannada and English, the Act and registration, head office address and contacts, and the issuing branch.
 */
export function Letterhead({ branch, className }: Props) {
  const { t } = useTranslation()
  const name = useLocalName()
  const profile = useSanghaProfile()
  const p = profile.data
  const logo = useLogoUrl(p)
  if (!p) return <header className={`receipt-head letterhead ${className ?? ''}`} />

  const issuing = p.branches.find(b => (branch?.code && b.code === branch.code) || (!branch?.code && branch?.nameEn && b.nameEn === branch.nameEn))
  const head = p.branches.find(b => b.isHeadOffice)
  const address = [name(p.addressEn ?? '', p.addressKn ?? '') || null, p.pinCode].filter(Boolean).join(' - ')
  const showBranch = issuing && !issuing.isHeadOffice
  const branchAddress = issuing ? [name(issuing.addressEn ?? '', issuing.addressKn ?? '') || null, issuing.pinCode].filter(Boolean).join(' - ') : ''
  const phone = (showBranch ? issuing.phone : null) ?? p.phone ?? head?.phone

  return (
    <header className={`receipt-head letterhead${logo.data ? ' has-logo' : ''} ${className ?? ''}`}>
      {logo.data && <img className="letterhead-logo" src={logo.data} alt="" />}
      <div className="letterhead-text">
        <div className="receipt-sangha-kn" lang="kn">{p.nameKn}</div>
        <div className="receipt-sangha-en">{p.nameEn}</div>
        <div className="letterhead-act">
          {t(`profile.acts.${p.registeredAct}`)}
          {p.registrationNo && <> · {t('receipt.regNo')} {p.registrationNo}{p.registeredOn && `, ${dayjs(p.registeredOn).format('DD-MM-YYYY')}`}</>}
        </div>
        <div className="receipt-sangha-meta">
          {address && <span>{showBranch ? `${t('profile.headOffice')}: ` : ''}{address}</span>}
          {showBranch && <span>{name(issuing.nameEn, issuing.nameKn)}{branchAddress ? `: ${branchAddress}` : ''}</span>}
          {!showBranch && issuing && !address && <span>{name(issuing.nameEn, issuing.nameKn)}</span>}
          {phone && <span>☎ {phone}</span>}
          {p.email && <span>{p.email}</span>}
        </div>
      </div>
    </header>
  )
}

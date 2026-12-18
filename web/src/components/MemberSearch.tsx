import { Tag } from 'antd'
import { useTranslation } from 'react-i18next'
import type { MemberSummary } from '../api/types'
import { useLocalName } from '../i18n'

/** One suggestion: name, number, father or spouse, village, mobile, and why it matched when not by name. */
export function MemberHitLine({ m }: { m: MemberSummary }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const bits = [m.fatherOrSpouse, m.village, m.phone].filter(Boolean)
  return (
    <div className="member-hit">
      <div className="member-hit-name">
        <strong>{name(m.nameEn, m.nameKn)}</strong> <span className="num muted">{m.memberNo}</span>
        {m.status !== 'ACTIVE' && <Tag style={{ marginLeft: 6 }}>{t(`members.tabs.${m.status}`)}</Tag>}
      </div>
      <div className="member-hit-meta muted small">
        {bits.join(' · ')}
        {m.matchedOn && (
          <Tag color="gold" className="member-hit-why">
            {m.matchedOn === 'AADHAAR' ? t('msearch.aadhaar', { last4: m.aadhaarLast4 }) : t(`msearch.why.${m.matchedOn}`)}
          </Tag>
        )}
      </div>
    </div>
  )
}

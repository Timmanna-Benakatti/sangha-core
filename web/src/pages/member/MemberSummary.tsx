import { EditOutlined, UserOutlined } from '@ant-design/icons'
import { Avatar, Button, Image, Progress, Tag } from 'antd'
import dayjs from 'dayjs'
import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import type { DuplicateMatch, MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { useLocalName } from '../../i18n'

/** The member at a glance: who they are, how to reach them, and the office record. Always visible beside the tabs. */
export function MemberSummary({ m, photoUrl, sameMobile, onProfile, onEdit }: {
  m: MemberDetail; photoUrl?: string; sameMobile: DuplicateMatch[]; onProfile: () => void; onEdit: () => void
}) {
  const { t } = useTranslation()
  const { can } = useSession()
  const name = useLocalName()
  const gender = m.gender === 'M' ? t('admit.male') : m.gender === 'F' ? t('admit.female') : m.gender === 'O' ? t('admit.other') : null
  const missing = <span className="summary-missing">{t('member.profile.none')}</span>
  const Row = ({ label, children }: { label: string; children: ReactNode }) => (
    <div className="summary-row"><dt>{label}</dt><dd>{children ?? missing}</dd></div>
  )

  return (
    <aside className="member-summary">
      <div className="summary-id">
        {photoUrl
          ? <Image src={photoUrl} width={96} height={96} style={{ objectFit: 'cover', borderRadius: 12 }} alt={m.nameEn} />
          : <Avatar size={96} shape="square" icon={<UserOutlined />} />}
        <h1 className="summary-name">{name(m.nameEn, m.nameKn)}</h1>
        {m.nameKn && <div className="muted">{name(m.nameEn, m.nameKn) === m.nameEn ? m.nameKn : m.nameEn}</div>}
        <div className="summary-no">
          <span className="num">{m.memberNo}</span>
          <Tag color={m.status === 'ACTIVE' ? 'green' : 'default'}>{t(`member.status.${m.status}`, { defaultValue: m.status })}</Tag>
        </div>
      </div>

      <section>
        <div className="summary-section-head">
          <h2>{t('member.summary.member')}</h2>
          {can('member.edit') && m.status !== 'CLOSED' &&
            <Button type="link" size="small" icon={<EditOutlined />} onClick={onEdit} className="no-print">{t('member.edit.edit')}</Button>}
        </div>
        <dl>
          <Row label={t('members.memberNo')}><span className="num">{m.memberNo}</span></Row>
          <Row label={t('member.summary.oldNo')}>{m.oldAccountNo && <span className="num">{m.oldAccountNo}</span>}</Row>
          <Row label={t('admit.gender')}>{gender}</Row>
          <Row label={t('wizard.member.dob')}>
            {m.dateOfBirth && <>{dayjs(m.dateOfBirth).format('DD MMM YYYY')} <span className="muted">({t('member.summary.age', { n: dayjs().diff(m.dateOfBirth, 'year') })})</span></>}
          </Row>
          <Row label={t('members.fatherOrSpouse')}>{m.fatherOrSpouse}</Row>
          <Row label={t('wizard.member.motherName')}>{m.motherName}</Row>
        </dl>
      </section>

      <section>
        <h2>{t('member.summary.contact')}</h2>
        <dl>
          <Row label={t('members.phone')}>
            {m.phone && <a className="num" href={`tel:+91${m.phone}`}>{m.phone}</a>}
            {sameMobile.length > 0 && <Tag color="orange" style={{ marginLeft: 6 }}>{t('member.summary.shared', { count: sameMobile.length })}</Tag>}
          </Row>
          <Row label={t('wizard.member.whatsapp')}>{m.whatsapp && <span className="num">{m.whatsapp}</span>}</Row>
          <Row label={t('wizard.member.email')}>{m.email && <a href={`mailto:${m.email}`}>{m.email}</a>}</Row>
        </dl>
      </section>

      <section>
        <h2>{t('member.summary.office')}</h2>
        <dl>
          <Row label={t('member.summary.memberSince')}>{dayjs(m.joinedOn).format('DD MMM YYYY')}</Row>
          <Row label={t('members.homeBranch')}>{name(m.homeBranchNameEn, m.homeBranchNameKn)}</Row>
          <Row label={t('member.summary.admittedBy')}>{m.admittedBy}</Row>
          <Row label={t('member.profile.referredBy')}>
            {m.referrerMemberNo && <><span className="num">{m.referrerMemberNo}</span>{m.referrerName ? ` ${m.referrerName}` : ''}</>}
          </Row>
        </dl>
      </section>

      <button type="button" className="summary-meter" onClick={onProfile}>
        <span className="stat-label">{t('members.profile')}</span>
        <Progress percent={m.profilePercent} size="small" strokeColor="#1E5B4F" />
        {m.profilePercent < 100 && <span className="small">{t('member.summary.complete')}</span>}
      </button>
    </aside>
  )
}


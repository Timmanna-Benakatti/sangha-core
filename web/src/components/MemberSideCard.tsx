import { UserOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Avatar, Button, Card, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import type { Account, MemberDetail } from '../api/types'
import { useLocalName } from '../i18n'
import { addressText, useDocUrl } from '../pages/member/shared'

/**
 * The depositor or borrower beside an account page: photo, personal details, contact, and how long they have
 * been with the sangha. The last row counts the member's other running accounts of the kind the page is about.
 */
export function MemberSideCard({ memberId, memberNo, nameEn, nameKn, today, otherLabel, countOther }: {
  memberId: number; memberNo: string; nameEn: string; nameKn: string | null; today?: string
  otherLabel: string; countOther: (accounts: Account[]) => number
}) {
  const { t } = useTranslation()
  const name = useLocalName()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const m = member.data
  const photo = useDocUrl(memberId, 'PHOTO', !!m?.documents.includes('PHOTO'))
  const date = (d: string | null | undefined) => d ? dayjs(d).format('DD-MM-YYYY') : '—'
  return (
    <aside className="fd-member">
      <Card>
        <div className="fd-member-head">
          {photo.data
            ? <img src={photo.data} alt="" className="fd-member-photo" />
            : <Avatar size={88} icon={<UserOutlined />} style={{ background: '#E3EBE6', color: '#1E5B4F' }} />}
          <div className="fd-member-name">{name(nameEn, nameKn)}</div>
          <div className="num muted">{memberNo}</div>
          <Link to={`/members/${memberId}`}><Button size="small" style={{ marginTop: 8 }}>{t('fd.d.viewProfile')}</Button></Link>
        </div>
        {member.isLoading ? <Skeleton active paragraph={{ rows: 6 }} /> : m && (
          <>
            <div className="fd-member-part">
              <div className="fd-rows-title">{t('fd.d.personal')}</div>
              <dl className="fd-rows">
                <div><dt>{t('fd.d.gender')}</dt><dd>{m.gender ? t(`fd.d.genders.${m.gender}`) : '—'}</dd></div>
                <div><dt>{t('fd.d.dob')}</dt><dd className="num">{m.dateOfBirth ? `${date(m.dateOfBirth)} (${dayjs(today).diff(dayjs(m.dateOfBirth), 'year')})` : '—'}</dd></div>
                <div><dt>{t('fd.d.fatherOrSpouse')}</dt><dd>{m.fatherOrSpouse || '—'}</dd></div>
                <div><dt>{t('fd.d.mother')}</dt><dd>{m.motherName || '—'}</dd></div>
              </dl>
            </div>
            <div className="fd-member-part">
              <div className="fd-rows-title">{t('fd.d.contact')}</div>
              <dl className="fd-rows">
                <div><dt>{t('fd.d.mobile')}</dt><dd className="num">{m.phone ? <a href={`tel:${m.phone}`}>{m.phone}</a> : '—'}</dd></div>
                <div><dt>{t('fd.d.email')}</dt><dd>{m.email || '—'}</dd></div>
                <div className="stack"><dt>{t('fd.d.address')}</dt><dd>{addressText(m.addresses[0]) || name(m.addressEn ?? '', m.addressKn ?? '') || '—'}</dd></div>
              </dl>
            </div>
            <div className="fd-member-part">
              <div className="fd-rows-title">{t('fd.d.office')}</div>
              <dl className="fd-rows">
                <div><dt>{t('fd.d.memberSince')}</dt><dd className="num">{date(m.joinedOn)}</dd></div>
                <div><dt>{otherLabel}</dt><dd className="num">{countOther(m.accounts)}</dd></div>
              </dl>
            </div>
          </>
        )}
      </Card>
    </aside>
  )
}

import { ArrowLeftOutlined, UserOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Avatar, Button, Image, Progress, Skeleton, Tabs, Tag } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import type { DuplicateMatch, MemberDetail as Detail } from '../api/types'
import { useErrorText, useLocalName } from '../i18n'
import { AccountsTab } from './member/AccountsTab'
import { ActivityPanel } from './member/ActivityPanel'
import { DocumentsTab } from './member/DocumentsTab'
import { PassbookTab } from './member/PassbookTab'
import { ProfileTab } from './member/ProfileTab'
import { useDocUrl } from './member/shared'

const TABS = ['accounts', 'passbook', 'documents', 'profile'] as const
type Tab = typeof TABS[number]

export default function MemberDetail() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const [params, setParams] = useSearchParams()
  const tab: Tab = (TABS as readonly string[]).includes(params.get('tab') ?? '') ? params.get('tab') as Tab : 'accounts'
  const setTab = (k: string) => setParams(p => { p.set('tab', k); return p }, { replace: true })

  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<Detail>(`/members/${id}`) })
  const sameMobile = useQuery({ queryKey: ['same-mobile', id], queryFn: () => api<DuplicateMatch[]>(`/members/${id}/same-mobile`) })
  const m = member.data
  const photo = useDocUrl(id, 'PHOTO', !!m?.documents.includes('PHOTO'))

  if (member.isLoading) return <div className="page"><Skeleton active /></div>
  if (member.isError || !m) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>

  return (
    <div className="page member-page">
      <Button type="link" icon={<ArrowLeftOutlined />} onClick={() => nav(-1)} style={{ paddingLeft: 0 }} className="no-print">{t('common.back')}</Button>

      <header className="member-head">
        {photo.data
          ? <Image src={photo.data} width={76} height={76} style={{ objectFit: 'cover', borderRadius: 12 }} alt={m.nameEn} />
          : <Avatar size={76} shape="square" icon={<UserOutlined />} />}
        <div className="member-head-main">
          <h1 className="page-title" style={{ margin: 0 }}>{name(m.nameEn, m.nameKn)}</h1>
          <div className="member-head-facts">
            <span className="num">{m.memberNo}</span>
            <Tag color={m.status === 'ACTIVE' ? 'green' : 'default'}>{t(`member.status.${m.status}`, { defaultValue: m.status })}</Tag>
            {m.phone && <span className="num">{m.phone}</span>}
            <span className="muted">{t('member.since', { date: dayjs(m.joinedOn).format('DD MMM YYYY') })}</span>
            <span className="muted">{m.homeBranchCode}</span>
          </div>
        </div>
        <button type="button" className="profile-meter no-print" onClick={() => setTab('profile')}>
          <span className="stat-label">{t('members.profile')}</span>
          <Progress percent={m.profilePercent} size="small" strokeColor="#1E5B4F" />
        </button>
      </header>

      <div className="member-layout">
        <div className="member-main">
          <Tabs
            activeKey={tab}
            onChange={setTab}
            className="member-tabs"
            items={[
              { key: 'accounts', label: t('member.tabs.accounts'), children: <AccountsTab m={m} sameMobile={sameMobile.data ?? []} onPassbook={() => setTab('passbook')} /> },
              { key: 'passbook', label: t('member.tabs.passbook'), children: <PassbookTab memberId={id} /> },
              { key: 'documents', label: t('member.tabs.documents'), children: <DocumentsTab m={m} /> },
              { key: 'profile', label: t('member.tabs.profile'), children: <ProfileTab m={m} /> },
            ]}
          />
        </div>
        <ActivityPanel memberId={id} />
      </div>
    </div>
  )
}

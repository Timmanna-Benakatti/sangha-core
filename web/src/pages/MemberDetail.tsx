import { ArrowLeftOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Skeleton, Tabs } from 'antd'
import { useTranslation } from 'react-i18next'
import { useState } from 'react'
import { useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import type { DuplicateMatch, MemberDetail as Detail } from '../api/types'
import { useErrorText } from '../i18n'
import { AccountsTab } from './member/AccountsTab'
import { ActivityPanel } from './member/ActivityPanel'
import { MemberActions } from './member/MemberActions'
import { MemberSummary } from './member/MemberSummary'
import { DocumentsTab } from './member/DocumentsTab'
import { EditSection, type Section } from './member/EditSection'
import { PassbookTab } from './member/PassbookTab'
import { ProfileTab } from './member/ProfileTab'
import { useDocUrl } from './member/shared'

const TABS = ['accounts', 'passbook', 'documents', 'profile'] as const
type Tab = typeof TABS[number]

export default function MemberDetail() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const [params, setParams] = useSearchParams()
  const tab: Tab = (TABS as readonly string[]).includes(params.get('tab') ?? '') ? params.get('tab') as Tab : 'accounts'
  const setTab = (k: string) => setParams(p => { p.set('tab', k); return p }, { replace: true })

  const [editing, setEditing] = useState<Section | null>(null)
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<Detail>(`/members/${id}`) })
  const sameMobile = useQuery({ queryKey: ['same-mobile', id], queryFn: () => api<DuplicateMatch[]>(`/members/${id}/same-mobile`) })
  const m = member.data
  const photo = useDocUrl(id, 'PHOTO', !!m?.documents.includes('PHOTO'))

  if (member.isLoading) return <div className="page"><Skeleton active /></div>
  if (member.isError || !m) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>

  return (
    <div className="page member-page">
      <div className="member-topbar no-print">
        <Button type="link" icon={<ArrowLeftOutlined />} onClick={() => nav(-1)} style={{ paddingLeft: 0 }}>{t('common.back')}</Button>
        <MemberActions m={m} onPassbook={() => setTab('passbook')} />
      </div>

      <div className="member-layout">
        <MemberSummary m={m} photoUrl={photo.data} sameMobile={sameMobile.data ?? []} onProfile={() => setTab('profile')} onEdit={() => setEditing('personal')} />
        <div className="member-main">
          <Tabs
            activeKey={tab}
            onChange={setTab}
            className="member-tabs"
            items={[
              { key: 'accounts', label: t('member.tabs.accounts'), children: <AccountsTab m={m} sameMobile={sameMobile.data ?? []} onPassbook={() => setTab('passbook')} /> },
              { key: 'passbook', label: t('member.tabs.passbook'), children: <PassbookTab memberId={id} /> },
              { key: 'documents', label: t('member.tabs.documents'), children: <DocumentsTab m={m} /> },
              { key: 'profile', label: t('member.tabs.profile'), children: <ProfileTab m={m} onEdit={setEditing} /> },
            ]}
          />
        </div>
        <ActivityPanel memberId={id} />
      </div>
      <EditSection m={m} section={editing} onClose={() => setEditing(null)} />
    </div>
  )
}

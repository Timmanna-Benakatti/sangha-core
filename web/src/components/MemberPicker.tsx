import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Empty, Input, List } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../api/client'
import type { MemberListResult } from '../api/types'
import { useErrorText, useLocalName } from '../i18n'

/** A page that starts by finding the member: used where a menu opens a form without a member chosen yet. */
export function MemberPicker({ title, intro, onPick }: { title: string; intro: string; onPick: (id: number) => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')
  const found = useQuery({
    queryKey: ['members', 'pick', term],
    queryFn: () => api<MemberListResult>(`/members?q=${encodeURIComponent(term)}&pageSize=10`),
    enabled: term.length > 0,
  })
  const items = (found.data?.items ?? []).filter(m => m.status === 'ACTIVE')
  return (
    <div className="page" style={{ maxWidth: 720 }}>
      <h1 className="page-title">{title}</h1>
      <p className="muted" style={{ marginTop: 0 }}>{intro}</p>
      <Input.Search autoFocus size="large" placeholder={t('fd.pickSearch')} value={q} onChange={e => setQ(e.target.value)}
        onSearch={v => setTerm(v.trim())} enterButton={t('common.search')} aria-label={t('fd.pickSearch')} />
      {found.isError && <Alert type="error" showIcon title={errorText(found.error)} style={{ marginTop: 12 }} />}
      {term && !found.isLoading && items.length === 0 && <Empty style={{ marginTop: 24 }} description={t('fd.noMemberFound')} />}
      {items.length > 0 && (
        <Card styles={{ body: { padding: 0 } }} style={{ marginTop: 12 }}>
          <List dataSource={items} renderItem={m => (
            <List.Item style={{ padding: '12px 16px', cursor: 'pointer' }} onClick={() => onPick(m.id)}
              actions={[<Button key="pick" type="primary" onClick={e => { e.stopPropagation(); onPick(m.id) }}>{t('fd.choose')}</Button>]}>
              <List.Item.Meta title={name(m.nameEn, m.nameKn)}
                description={<span><span className="num">{m.memberNo}</span>{m.fatherOrSpouse ? ` · ${m.fatherOrSpouse}` : ''}{m.village ? ` · ${m.village}` : ''}{m.phone ? ` · ${m.phone}` : ''}</span>} />
            </List.Item>
          )} />
        </Card>
      )}
    </div>
  )
}

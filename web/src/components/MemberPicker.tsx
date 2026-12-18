import { Alert, Button, Card, Empty, Input, List } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { MEMBER_SEARCH_MIN, useMemberSearch } from '../lib/memberSearch'
import { MemberHitLine } from './MemberSearch'
import { useErrorText } from '../i18n'

/** A page that starts by finding the member: used where a menu opens a form without a member chosen yet. */
export function MemberPicker({ title, intro, onPick }: { title: string; intro: string; onPick: (id: number) => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const [q, setQ] = useState('')
  const found = useMemberSearch(q)
  const term = q.trim().length >= MEMBER_SEARCH_MIN ? q.trim() : ''
  const items = term ? (found.data?.items ?? []).filter(m => m.status === 'ACTIVE') : []
  return (
    <div className="page" style={{ maxWidth: 720 }}>
      <h1 className="page-title">{title}</h1>
      <p className="muted" style={{ marginTop: 0 }}>{intro}</p>
      <Input.Search autoFocus allowClear size="large" placeholder={t('msearch.placeholder')} value={q} onChange={e => setQ(e.target.value)}
        loading={found.isFetching} aria-label={t('msearch.placeholder')} />
      {q.trim() && !term && <div className="muted small" style={{ marginTop: 6 }}>{t('msearch.typeMore')}</div>}
      {found.isError && <Alert type="error" showIcon title={errorText(found.error)} style={{ marginTop: 12 }} />}
      {term && !found.isFetching && items.length === 0 && <Empty style={{ marginTop: 24 }} description={t('fd.noMemberFound')} />}
      {items.length > 0 && (
        <Card className="member-pick" styles={{ body: { padding: 0 } }} style={{ marginTop: 12 }}>
          <List dataSource={items} renderItem={m => (
            <List.Item style={{ padding: '12px 16px', cursor: 'pointer' }} onClick={() => onPick(m.id)}
              actions={[<Button key="pick" type="primary" onClick={e => { e.stopPropagation(); onPick(m.id) }}>{t('fd.choose')}</Button>]}>
              <MemberHitLine m={m} />
            </List.Item>
          )} />
        </Card>
      )}
    </div>
  )
}

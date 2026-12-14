import { UserAddOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Empty, Input, Table, Tag } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import type { MemberSummary, Paged } from '../api/types'
import { useSession } from '../auth/session'
import { useErrorText, useLocalName } from '../i18n'

export default function Members() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const [params, setParams] = useSearchParams()
  const q = params.get('q') ?? ''
  const page = Number(params.get('page') ?? 1)
  const [text, setText] = useState(q)

  const members = useQuery({
    queryKey: ['members', q, page],
    queryFn: () => api<Paged<MemberSummary>>(`/members?q=${encodeURIComponent(q)}&page=${page}&pageSize=20`),
    placeholderData: prev => prev,
  })

  return (
    <div className="page">
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 16, marginBottom: 18 }}>
        <h1 className="page-title" style={{ margin: 0 }}>{t('members.title')}</h1>
        {can('member.create') && <Button type="primary" icon={<UserAddOutlined />} onClick={() => nav('/members/new')}>{t('nav.admit')}</Button>}
      </div>
      <Input.Search
        size="large"
        allowClear
        autoFocus
        placeholder={t('members.searchPlaceholder')}
        value={text}
        onChange={e => setText(e.target.value)}
        onSearch={v => setParams(v ? { q: v } : {})}
        style={{ maxWidth: 560, marginBottom: 18 }}
        enterButton={t('common.search')}
      />
      {members.isError && <Alert type="error" showIcon title={errorText(members.error)} />}
      <Table<MemberSummary>
        rowKey="id"
        loading={members.isFetching}
        dataSource={members.data?.items}
        locale={{ emptyText: <Empty description={t('members.empty')} /> }}
        onRow={r => ({ onClick: () => nav(`/members/${r.id}`), style: { cursor: 'pointer' } })}
        pagination={{
          current: page, pageSize: 20, total: members.data?.total, showSizeChanger: false,
          onChange: p => setParams(q ? { q, page: String(p) } : { page: String(p) }),
        }}
        columns={[
          { title: t('members.memberNo'), dataIndex: 'memberNo', render: v => <span className="num">{v}</span>, width: 150 },
          { title: t('members.name'), render: (_, r) => <strong>{name(r.nameEn, r.nameKn)}</strong> },
          { title: t('members.phone'), dataIndex: 'phone', render: v => <span className="num">{v ?? '—'}</span> },
          { title: t('common.status'), dataIndex: 'status', render: v => <Tag color={v === 'ACTIVE' ? 'green' : 'default'}>{v}</Tag>, width: 110 },
        ]}
      />
    </div>
  )
}

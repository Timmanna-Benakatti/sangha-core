import { DownloadOutlined, EyeOutlined, FilterOutlined, ThunderboltOutlined, UserAddOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, App, Avatar, Button, DatePicker, Empty, Grid, Input, List, Select, Space, Table, Tabs, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { apiBlobUrl, api } from '../api/client'
import { MEMBER_SEARCH_MIN, useDebounced } from '../lib/memberSearch'
import type { FilterOption, MemberListItem, MemberListResult } from '../api/types'
import { useSession } from '../auth/session'
import { useErrorText, useLocalName } from '../i18n'

const STATUS_TABS = ['ACTIVE', 'CLOSED', 'DECEASED', 'ALL'] as const
const PAGE = 20

export default function Members() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { message } = App.useApp()
  const { can } = useSession()
  const [params, setParams] = useSearchParams()
  const get = (k: string) => params.get(k) ?? ''
  const status = (STATUS_TABS as readonly string[]).includes(get('status')) ? get('status') : 'ACTIVE'
  const page = Number(get('page') || 1)
  const [text, setText] = useState(get('q'))
  const [exporting, setExporting] = useState(false)
  const screens = Grid.useBreakpoint()
  const phone = !screens.md
  const [showFilters, setShowFilters] = useState(false)

  /** Change filters in the address bar, so a filtered list can be bookmarked or shared; any change goes back to page 1. */
  const set = (changes: Record<string, string | undefined>) => setParams(p => {
    for (const [k, v] of Object.entries(changes)) { if (v) p.set(k, v); else p.delete(k) }
    if (!('page' in changes)) p.delete('page')
    return p
  })

  // Filter as you type once there are 3 letters or digits (or the box is cleared); Enter still searches at once
  const settled = useDebounced(text.trim(), 350)
  useEffect(() => {
    if ((settled.length === 0 || settled.length >= MEMBER_SEARCH_MIN) && settled !== get('q')) set({ q: settled || undefined })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settled])

  const filter = new URLSearchParams()
  for (const k of ['q', 'branchId', 'joinedFrom', 'joinedTo', 'addedBy']) if (get(k)) filter.set(k, get(k))
  filter.set('status', status)

  const list = useQuery({
    queryKey: ['members', filter.toString(), page],
    queryFn: () => api<MemberListResult>(`/members/list?${filter}&page=${page}&pageSize=${PAGE}`),
    placeholderData: prev => prev,
  })
  const options = useQuery({
    queryKey: ['member-filters'],
    queryFn: () => api<{ branches: FilterOption[]; staff: FilterOption[] }>('/members/filters'),
    staleTime: 5 * 60_000,
  })
  const multiBranch = (options.data?.branches.length ?? 0) > 1
  const counts = list.data?.statusCounts
  const filtered = ['q', 'branchId', 'joinedFrom', 'joinedTo', 'addedBy'].some(k => get(k))

  const exportCsv = async () => {
    setExporting(true)
    try {
      const url = await apiBlobUrl(`/members/export?${filter}`)
      const a = document.createElement('a')
      a.href = url; a.download = `members-${dayjs().format('YYYYMMDD-HHmm')}.csv`; a.click()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setExporting(false)
    }
  }

  return (
    <div className="page page-wide">
      <div className="members-head">
        <h1 className="page-title" style={{ margin: 0 }}>{t('members.title')}</h1>
        <Space wrap>
          {can('member.export') && <Button icon={<DownloadOutlined />} loading={exporting} onClick={exportCsv}>{t('members.export')}</Button>}
          {can('member.create') && <Button icon={<ThunderboltOutlined />} onClick={() => nav('/members/quick')}>{t('members.quickAdmit')}</Button>}
          {can('member.create') && <Button type="primary" icon={<UserAddOutlined />} onClick={() => nav('/members/new')}>{t('members.fullAdmit')}</Button>}
        </Space>
      </div>

      <Tabs
        activeKey={status}
        onChange={k => set({ status: k === 'ACTIVE' ? undefined : k })}
        items={STATUS_TABS.map(s => ({
          key: s,
          label: <span>{t(`members.tabs.${s}`)}{counts && s !== 'ALL' && <span className="tab-count">{counts[s]}</span>}
            {counts && s === 'ALL' && <span className="tab-count">{counts.ACTIVE + counts.CLOSED + counts.DECEASED}</span>}</span>,
        }))}
      />

      <div className="members-filters">
        <Input.Search
          allowClear autoFocus size="large" className="members-search"
          placeholder={t('members.searchPlaceholder')}
          value={text} onChange={e => setText(e.target.value)}
          onSearch={v => set({ q: v.trim() || undefined })}
          enterButton={t('common.search')}
        />
        {phone && (
          <Button icon={<FilterOutlined />} onClick={() => setShowFilters(v => !v)} type={showFilters ? 'primary' : 'default'}>{t('members.filters')}</Button>
        )}
        {(!phone || showFilters) && multiBranch && (
          <Select allowClear placeholder={t('members.allBranches')} style={{ minWidth: 190 }} value={get('branchId') ? Number(get('branchId')) : undefined}
            onChange={v => set({ branchId: v ? String(v) : undefined })}
            options={options.data?.branches.map(b => ({ value: b.id, label: name(b.nameEn, b.nameKn) }))} />
        )}
        {(!phone || showFilters) && <DatePicker.RangePicker
          format="DD-MM-YYYY" allowEmpty={[true, true]} placeholder={[t('members.joinedFrom'), t('members.joinedTo')]}
          value={[get('joinedFrom') ? dayjs(get('joinedFrom')) : null, get('joinedTo') ? dayjs(get('joinedTo')) : null]}
          onChange={v => set({ joinedFrom: v?.[0]?.format('YYYY-MM-DD'), joinedTo: v?.[1]?.format('YYYY-MM-DD') })}
        />}
        {(!phone || showFilters) && <Select allowClear placeholder={t('members.anyStaff')} style={{ minWidth: 160 }} value={get('addedBy') ? Number(get('addedBy')) : undefined}
          onChange={v => set({ addedBy: v ? String(v) : undefined })}
          options={options.data?.staff.map(s => ({ value: s.id, label: s.nameEn }))} />}
        {filtered && <Button type="link" onClick={() => { setText(''); setParams(status === 'ACTIVE' ? {} : { status }) }}>{t('members.clearFilters')}</Button>}
      </div>

      {list.isError && <Alert type="error" showIcon title={errorText(list.error)} style={{ marginBottom: 12 }} />}
      <div className="muted members-total">{list.data && t('members.found', { count: list.data.total })}</div>

      {phone ? (
        <List<MemberListItem>
          className="member-cards"
          loading={list.isFetching}
          dataSource={list.data?.items}
          locale={{ emptyText: <Empty description={filtered ? t('members.emptyFiltered') : t('members.empty')} /> }}
          pagination={list.data && list.data.total > PAGE ? { current: page, pageSize: PAGE, total: list.data.total, size: 'small', onChange: p => set({ page: String(p) }) } : false}
          renderItem={r => (
            <List.Item onClick={() => nav(`/members/${r.id}`)} className="member-card">
              <div className="member-cell">
                <Avatar className={r.hasPhoto ? 'has-photo' : undefined}>{r.nameEn.slice(0, 1).toUpperCase()}</Avatar>
                <div>
                  <strong>{name(r.nameEn, r.nameKn)}</strong>
                  <div className="small muted"><span className="num">{r.memberNo}</span>{r.village && ` · ${r.village}`}</div>
                  <div className="small">{r.fatherOrSpouse}{r.phone && <> · <span className="num">{r.phone}</span></>}</div>
                </div>
              </div>
              {r.status !== 'ACTIVE' && <Tag color={r.status === 'CLOSED' ? 'red' : 'default'}>{t(`member.status.${r.status}`)}</Tag>}
            </List.Item>
          )}
        />
      ) : (
      <Table<MemberListItem>
        rowKey="id"
        loading={list.isFetching}
        dataSource={list.data?.items}
        scroll={{ x: 900 }}
        locale={{ emptyText: <Empty description={filtered ? t('members.emptyFiltered') : t('members.empty')} /> }}
        onRow={r => ({ onClick: () => nav(`/members/${r.id}`), style: { cursor: 'pointer' } })}
        pagination={{
          current: page, pageSize: PAGE, total: list.data?.total, showSizeChanger: false,
          onChange: p => set({ page: String(p) }),
        }}
        columns={[
          {
            title: t('members.member'), fixed: 'left', width: 250,
            render: (_, r) => (
              <div className="member-cell">
                <Avatar className={r.hasPhoto ? 'has-photo' : undefined}>{r.nameEn.slice(0, 1).toUpperCase()}</Avatar>
                <div>
                  <strong>{name(r.nameEn, r.nameKn)}</strong>
                  <div className="num muted small">{r.memberNo}</div>
                </div>
              </div>
            ),
          },
          { title: t('members.fatherOrSpouse'), dataIndex: 'fatherOrSpouse', render: v => v ?? <span className="muted">—</span> },
          { title: t('members.phone'), dataIndex: 'phone', render: v => <span className="num">{v ?? '—'}</span> },
          { title: t('members.village'), dataIndex: 'village', render: v => v ?? <span className="muted">—</span> },
          { title: t('members.joined'), dataIndex: 'joinedOn', render: v => dayjs(v).format('DD MMM YYYY'), width: 120 },
          ...(multiBranch ? [{ title: t('members.homeBranch'), render: (_: unknown, r: MemberListItem) => name(r.branchNameEn, r.branchNameKn) }] : []),
          { title: t('members.addedBy'), dataIndex: 'addedBy', render: v => v ?? '—' },
          {
            title: t('common.status'), dataIndex: 'status', width: 110,
            render: v => <Tag color={v === 'ACTIVE' ? 'green' : v === 'CLOSED' ? 'red' : 'default'}>{t(`member.status.${v}`)}</Tag>,
          },
          {
            title: '', width: 56, align: 'center',
            render: (_, r) => <Tooltip title={t('members.open')}><Button shape="circle" icon={<EyeOutlined />} aria-label={`${t('members.open')} ${r.memberNo}`} onClick={e => { e.stopPropagation(); nav(`/members/${r.id}`) }} /></Tooltip>,
          },
        ]}
      />
      )}
    </div>
  )
}

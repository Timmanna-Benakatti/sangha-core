import { CheckCircleFilled, DownloadOutlined, EyeOutlined, SafetyCertificateOutlined, WarningFilled } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, App, Button, DatePicker, Empty, Grid, Input, List, Segmented, Select, Space, Table, Tabs, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api, apiBlobUrl } from '../api/client'
import type { AuditCategory, AuditEntry, AuditPage } from '../api/types'
import { useSession } from '../auth/session'
import { useErrorText, useLocalName } from '../i18n'
import { activityDetails, shortDevice } from '../lib/activityText'
import { formatMoney } from '../lib/money'

const CATS: (AuditCategory | 'ALL')[] = ['ALL', 'MONEY', 'MEMBER', 'APPROVAL', 'DAY', 'SECURITY', 'USERS', 'SETTINGS', 'PRINT']
const TAG: Record<AuditCategory, string> = {
  MONEY: 'green', MEMBER: 'blue', APPROVAL: 'gold', DAY: 'cyan', SECURITY: 'volcano', USERS: 'magenta', SETTINGS: 'purple', PRINT: 'default', OTHER: 'default',
}
const PAGE = 50
// Routine sign-ins stay grey so the eye goes to failed passwords and to money
const tagColor = (e: AuditEntry) => e.action === 'LOGIN' ? 'default' : e.action === 'LOGIN_FAILED' ? 'red' : TAG[e.category]

/**
 * Who did what, when, to which member, and from which device. Every action that touches money or
 * a member's record is here; nothing in it can be edited, and the chain check proves it.
 */
export default function ActivityLog() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { message } = App.useApp()
  const { branch, auth } = useSession()
  const screens = Grid.useBreakpoint()
  const [params, setParams] = useSearchParams()
  const get = (k: string) => params.get(k) ?? ''
  const category = CATS.includes(get('category') as AuditCategory) ? get('category') : 'ALL'
  const page = Number(get('page') || 1)
  const [text, setText] = useState(get('q'))
  const [exporting, setExporting] = useState(false)
  const canAll = ['ADMIN', 'MANAGER', 'AUDITOR'].includes(branch?.role ?? '') && (auth?.branches.length ?? 0) > 1

  const set = (changes: Record<string, string | undefined>) => setParams(p => {
    for (const [k, v] of Object.entries(changes)) { if (v) p.set(k, v); else p.delete(k) }
    if (!('page' in changes)) p.delete('page')
    return p
  })

  const from = get('from') || dayjs().subtract(6, 'day').format('YYYY-MM-DD')
  const to = get('to') || dayjs().format('YYYY-MM-DD')
  const filter = new URLSearchParams({ from, to })
  for (const k of ['userId', 'memberId', 'q', 'allBranches']) if (get(k)) filter.set(k, get(k))
  if (category !== 'ALL') filter.set('category', category)

  const log = useQuery({
    queryKey: ['audit', filter.toString(), page],
    queryFn: () => api<AuditPage>(`/audit?${filter}&page=${page}&pageSize=${PAGE}`),
    placeholderData: prev => prev,
    refetchInterval: 60_000,
  })
  const staff = useQuery({ queryKey: ['audit-staff'], queryFn: () => api<{ id: number; name: string }[]>('/audit/staff'), staleTime: 300_000 })
  const check = useQuery({ queryKey: ['audit-verify'], queryFn: () => api<{ checked: number; firstBrokenId: number | null }>('/audit/verify'), staleTime: 60_000 })
  const counts = log.data?.categoryCounts

  const exportCsv = async () => {
    setExporting(true)
    try {
      const url = await apiBlobUrl(`/audit/export?${filter}`)
      const a = document.createElement('a'); a.href = url; a.download = `activity-${from}-to-${to}.csv`; a.click()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) { message.error(errorText(e)) } finally { setExporting(false) }
  }

  const open = (e: AuditEntry) => {
    if (e.memberId) nav(`/members/${e.memberId}`)
    else if (e.voucherId) nav(`/vouchers/${e.voucherId}`)
  }
  const who = (e: AuditEntry) => (
    <>
      <div>{e.userName ?? <span className="muted">{t('activity.unknownUser')}</span>}</div>
      <div className="small muted">{e.role && t(`roles.${e.role}`)}{get('allBranches') && e.branchNameEn && ` · ${name(e.branchNameEn, e.branchNameKn ?? '')}`}</div>
    </>
  )
  const member = (e: AuditEntry) => e.memberId
    ? <Link to={`/members/${e.memberId}`} onClick={ev => ev.stopPropagation()}>{e.memberName}<div className="num small muted">{e.memberNo}</div></Link>
    : e.voucherNo ? <span className="num muted small">{e.voucherNo}</span> : <span className="muted">—</span>

  return (
    <div className="page page-wide">
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('activity.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t('activity.intro')}</p>
        </div>
        <Space wrap>
          {check.data && (check.data.firstBrokenId === null
            ? <Tooltip title={t('activity.chainOkHint')}><Tag icon={<CheckCircleFilled />} color="success" className="chain-tag">{t('activity.chainOk', { count: check.data.checked })}</Tag></Tooltip>
            : <Tag icon={<WarningFilled />} color="error" className="chain-tag">{t('activity.chainBroken', { id: check.data.firstBrokenId })}</Tag>)}
          <Button icon={<SafetyCertificateOutlined />} loading={check.isFetching} onClick={() => check.refetch()}>{t('activity.checkChain')}</Button>
          <Button icon={<DownloadOutlined />} loading={exporting} onClick={exportCsv}>{t('activity.export')}</Button>
        </Space>
      </div>

      {check.data?.firstBrokenId != null && <Alert type="error" showIcon style={{ margin: '12px 0' }} title={t('activity.chainBrokenTitle')} description={t('activity.chainBrokenBody')} />}

      <Tabs
        activeKey={category}
        onChange={k => set({ category: k === 'ALL' ? undefined : k })}
        items={CATS.map(c => ({
          key: c,
          label: <span>{t(`activity.cat.${c}`)}{counts && <span className="tab-count">{c === 'ALL' ? Object.values(counts).reduce((a, b) => a + b, 0) : counts[c]}</span>}</span>,
        }))}
      />

      <div className="members-filters">
        <Input.Search allowClear size="large" className="members-search" placeholder={t('activity.search')}
          value={text} onChange={e => setText(e.target.value)} onSearch={v => set({ q: v.trim() || undefined })} enterButton={t('common.search')} />
        <DatePicker.RangePicker format="DD-MM-YYYY" allowClear={false} value={[dayjs(from), dayjs(to)]}
          disabledDate={d => d.isAfter(dayjs())}
          onChange={v => set({ from: v?.[0]?.format('YYYY-MM-DD'), to: v?.[1]?.format('YYYY-MM-DD') })}
          presets={[
            { label: t('activity.today'), value: [dayjs(), dayjs()] },
            { label: t('activity.last7'), value: [dayjs().subtract(6, 'day'), dayjs()] },
            { label: t('activity.last30'), value: [dayjs().subtract(29, 'day'), dayjs()] },
          ]} />
        <Select allowClear showSearch optionFilterProp="label" placeholder={t('activity.anyStaff')} style={{ minWidth: 170 }}
          value={get('userId') ? Number(get('userId')) : undefined} onChange={v => set({ userId: v ? String(v) : undefined })}
          options={staff.data?.map(s => ({ value: s.id, label: s.name }))} />
        {canAll && (
          <Segmented value={get('allBranches') ? 'all' : 'branch'} onChange={v => set({ allBranches: v === 'all' ? 'true' : undefined })}
            options={[{ value: 'branch', label: t('dash.thisBranch') }, { value: 'all', label: t('dash.allBranches') }]} />
        )}
        {get('memberId') && <Tag closable onClose={() => set({ memberId: undefined })}>{t('activity.oneMember')}</Tag>}
      </div>

      {log.isError && <Alert type="error" showIcon title={errorText(log.error)} style={{ marginBottom: 12 }} />}
      <div className="muted members-total">{log.data && t('activity.found', { count: log.data.total })}</div>

      {!screens.md ? (
        <List<AuditEntry>
          className="member-cards" loading={log.isFetching} dataSource={log.data?.items}
          locale={{ emptyText: <Empty description={t('activity.empty')} /> }}
          pagination={log.data && log.data.total > PAGE ? { current: page, pageSize: PAGE, total: log.data.total, size: 'small', onChange: p => set({ page: String(p) }) } : false}
          renderItem={e => (
            <List.Item className="member-card" onClick={() => open(e)}>
              <div style={{ width: '100%' }}>
                <div className="dash-row">
                  <span><Tag color={tagColor(e)}>{t(`member.actions.${e.action}`, { defaultValue: t(`activity.actions.${e.action}`, { defaultValue: e.action }) })}</Tag></span>
                  <span className="small muted">{dayjs(e.at).format('DD MMM, h:mm a')}</span>
                </div>
                <div className="small" style={{ marginTop: 4 }}>
                  {e.memberName && <strong>{e.memberName} </strong>}{e.amount && <span className="num">₹ {formatMoney(e.amount)} </span>}
                  <span className="muted">{(e.memberName || e.amount) && '· '}{e.userName}</span>
                </div>
                <div className="small">{activityDetails(e.action, e.details, t)}</div>
              </div>
            </List.Item>
          )}
        />
      ) : (
        <Table<AuditEntry>
          rowKey="id" size="middle" loading={log.isFetching} dataSource={log.data?.items} scroll={{ x: 1280 }}
          locale={{ emptyText: <Empty description={t('activity.empty')} /> }}
          onRow={e => ({ onClick: () => open(e), style: { cursor: e.memberId || e.voucherId ? 'pointer' : 'default' } })}
          pagination={{ current: page, pageSize: PAGE, total: log.data?.total, showSizeChanger: false, onChange: p => set({ page: String(p) }) }}
          columns={[
            { title: '#', dataIndex: 'id', width: 60, render: v => <span className="num muted small">{v}</span> },
            { title: t('activity.when'), dataIndex: 'at', width: 120, render: v => <><div>{dayjs(v).format('DD MMM YYYY')}</div><div className="small muted">{dayjs(v).format('h:mm:ss a')}</div></> },
            {
              title: t('activity.what'), width: 170,
              render: (_, e) => <Tag color={tagColor(e)} className="activity-tag">{t(`member.actions.${e.action}`, { defaultValue: t(`activity.actions.${e.action}`, { defaultValue: e.action }) })}</Tag>,
            },
            { title: t('activity.member'), width: 170, render: (_, e) => member(e) },
            { title: t('common.amount'), dataIndex: 'amount', width: 110, align: 'right', render: v => v ? <span className="num">₹ {formatMoney(v)}</span> : '' },
            { title: t('activity.by'), width: 120, render: (_, e) => who(e) },
            {
              title: t('activity.details'), width: 300,
              render: (_, e) => (
                <div className="activity-details">
                  {e.voucherId && <Link className="num" to={`/vouchers/${e.voucherId}`} onClick={ev => ev.stopPropagation()}>{e.voucherNo}</Link>}
                  {e.voucherId && activityDetails(e.action, e.details, t) && <span className="muted"> · </span>}
                  {activityDetails(e.action, e.details, t)}
                </div>
              ),
            },
            {
              title: t('activity.device'), width: 140,
              render: (_, e) => e.clientIp || e.device
                ? <Tooltip title={e.device}><div className="small muted"><div className="num">{e.clientIp}</div><div>{shortDevice(e.device)}</div></div></Tooltip>
                : <span className="muted">—</span>,
            },
            {
              title: '', width: 56, align: 'center', fixed: 'right',
              render: (_, e) => (e.memberId || e.voucherId) && (
                <Tooltip title={e.memberId ? t('members.open') : t('receipt.view')}>
                  <Button shape="circle" icon={<EyeOutlined />} aria-label={e.memberId ? t('members.open') : t('receipt.view')} onClick={ev => { ev.stopPropagation(); open(e) }} />
                </Tooltip>
              ),
            },
          ]}
        />
      )}
    </div>
  )
}

import { DownloadOutlined, LockOutlined, UnlockOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Empty, Grid, Input, List, Select, Space, Table, Tabs, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import { api, apiBlobUrl } from '../api/client'
import type { AccessCategory, AuditEntry, AuditPage, StaffAccount } from '../api/types'
import { useSession } from '../auth/session'
import { useErrorText } from '../i18n'
import { activityDetails, shortDevice } from '../lib/activityText'
import { ActivitySectionTabs } from './activity-sections'

const CATS: (AccessCategory | 'ALL')[] = ['ALL', 'SIGNIN', 'FAILED', 'PASSWORD', 'USERS']
const PAGE = 50
// Ordinary sign-ins stay quiet so failed attempts and lockouts stand out
const EVENT_COLOR: Record<string, string> = {
  LOGIN: 'green', LOGOUT: 'default', LOGIN_FAILED: 'red', ACCOUNT_LOCKED: 'red', PASSWORD_CHANGED: 'gold', PASSWORD_RESET: 'orange',
}
const reasonOf = (e: AuditEntry) => { try { return (JSON.parse(e.details ?? '{}') as { reason?: string; username?: string }) } catch { return {} } }

/**
 * Who signed in, who failed and why, who changed or reset a password, and changes to staff accounts —
 * kept apart from the money and member log so a manager can check access at a glance.
 */
export default function LoginLog() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { can } = useSession()
  const screens = Grid.useBreakpoint()
  const [params, setParams] = useSearchParams()
  const get = (k: string) => params.get(k) ?? ''
  const category = CATS.includes(get('category') as AccessCategory) ? get('category') : 'ALL'
  const page = Number(get('page') || 1)
  const [text, setText] = useState(get('q'))
  const [exporting, setExporting] = useState(false)

  const set = (changes: Record<string, string | undefined>) => setParams(p => {
    for (const [k, v] of Object.entries(changes)) { if (v) p.set(k, v); else p.delete(k) }
    if (!('page' in changes)) p.delete('page')
    return p
  })

  const from = get('from') || dayjs().subtract(6, 'day').format('YYYY-MM-DD')
  const to = get('to') || dayjs().format('YYYY-MM-DD')
  const filter = new URLSearchParams({ log: 'ACCESS', from, to })
  for (const k of ['userId', 'q']) if (get(k)) filter.set(k, get(k))
  if (category !== 'ALL') filter.set('category', category)

  const log = useQuery({
    queryKey: ['audit', filter.toString(), page],
    queryFn: () => api<AuditPage>(`/audit?${filter}&page=${page}&pageSize=${PAGE}`),
    placeholderData: prev => prev,
    refetchInterval: 60_000,
  })
  const accounts = useQuery({ queryKey: ['audit-accounts'], queryFn: () => api<StaffAccount[]>('/audit/accounts'), refetchInterval: 60_000 })
  const counts = log.data?.categoryCounts
  const locked = (accounts.data ?? []).filter(a => a.status === 'LOCKED')

  const exportCsv = async () => {
    setExporting(true)
    try {
      const url = await apiBlobUrl(`/audit/export?${filter}`)
      const a = document.createElement('a'); a.href = url; a.download = `logins-${from}-to-${to}.csv`; a.click()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) { message.error(errorText(e)) } finally { setExporting(false) }
  }

  const event = (e: AuditEntry) => (
    <Tag color={EVENT_COLOR[e.action] ?? 'purple'} icon={e.action === 'ACCOUNT_LOCKED' ? <LockOutlined /> : undefined}>
      {t(`activity.actions.${e.action}`, { defaultValue: e.action })}
    </Tag>
  )
  const who = (e: AuditEntry) => e.userName
    ? <><div>{e.userName}</div>{e.role && <div className="small muted">{t(`roles.${e.role}`)}</div>}</>
    : <><div className="login-unknown">{reasonOf(e).username ?? t('activity.unknownUser')}</div><div className="small muted">{t('logins.noSuchUser')}</div></>
  const when = (v: string) => <><div>{dayjs(v).format('DD MMM YYYY')}</div><div className="small muted num">{dayjs(v).format('h:mm:ss a')}</div></>
  const ago = (v: string | null) => v ? <Tooltip title={dayjs(v).format('DD-MM-YYYY h:mm a')}><span>{dayjs(v).format('DD MMM, h:mm a')}</span></Tooltip> : <span className="muted">{t('logins.never')}</span>

  return (
    <div className="page page-wide">
      <ActivitySectionTabs />
      <div className="members-head">
        <div>
          <h1 className="page-title" style={{ margin: 0 }}>{t('logins.title')}</h1>
          <p className="muted" style={{ margin: '4px 0 0' }}>{t('logins.intro')} <Link to="/activity">{t('logins.seeTxns')}</Link></p>
        </div>
        <Button icon={<DownloadOutlined />} loading={exporting} onClick={exportCsv}>{t('activity.export')}</Button>
      </div>

      {locked.length > 0 && (
        <Alert type="error" showIcon icon={<LockOutlined />} style={{ marginTop: 12 }}
          title={t('logins.lockedNow', { count: locked.length, names: locked.map(a => a.name).join(', ') })}
          action={can('user.manage') ? <Link to="/settings/users"><Button size="small" icon={<UnlockOutlined />}>{t('logins.unlockThere')}</Button></Link> : undefined} />
      )}

      <Card size="small" title={t('logins.accounts')} style={{ marginTop: 12 }} styles={{ body: { padding: 0 } }}
        extra={can('user.manage') && <Link to="/settings/users">{t('logins.manageStaff')}</Link>}>
        <Table<StaffAccount> rowKey="id" size="small" pagination={false} loading={accounts.isLoading} dataSource={accounts.data} scroll={{ x: 760 }}
          onRow={a => ({ onClick: () => set({ userId: String(a.id) }), style: { cursor: 'pointer' } })}
          columns={[
            { title: t('logins.staff'), render: (_, a) => <><div>{a.name}</div><div className="small muted">{a.username}{a.roles ? ` · ${a.roles.split(',').map(r => t(`roles.${r}`, { defaultValue: r })).join(', ')}` : ''}</div></> },
            {
              title: t('logins.state'), render: (_, a) => a.status === 'LOCKED' ? <Tag color="red" icon={<LockOutlined />}>{t('logins.locked')}</Tag>
                : a.status === 'ACTIVE' ? <Tag color="green">{t('logins.active')}</Tag> : <Tag>{t('logins.disabled')}</Tag>,
            },
            { title: t('logins.lastSignIn'), render: (_, a) => ago(a.lastLoginAt) },
            { title: t('logins.failedNow'), align: 'right', render: (_, a) => a.failedLogins > 0 ? <Tag color={a.failedLogins >= 3 ? 'red' : 'orange'} className="num">{a.failedLogins}</Tag> : <span className="muted num">0</span> },
            { title: t('logins.passwordSet'), render: (_, a) => <>{ago(a.passwordChangedAt)}{a.mustChangePassword && <div><Tag color="gold">{t('logins.mustChange')}</Tag></div>}</> },
          ]} />
      </Card>

      <Tabs style={{ marginTop: 8 }}
        activeKey={category}
        onChange={k => set({ category: k === 'ALL' ? undefined : k })}
        items={CATS.map(c => ({
          key: c,
          label: <span>{t(`logins.cat.${c}`)}{counts && <span className={`tab-count${c === 'FAILED' && (counts.FAILED ?? 0) > 0 ? ' is-alert' : ''}`}>{c === 'ALL' ? Object.values(counts).reduce((a, b) => a + b, 0) : counts[c] ?? 0}</span>}</span>,
        }))}
      />

      <div className="members-filters">
        <Input.Search allowClear size="large" className="members-search" placeholder={t('logins.search')}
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
          options={accounts.data?.map(s => ({ value: s.id, label: s.name }))} />
      </div>

      {log.isError && <Alert type="error" showIcon title={errorText(log.error)} style={{ marginBottom: 12 }} />}
      <div className="muted members-total">{log.data && t('activity.found', { count: log.data.total })}</div>

      {!screens.md ? (
        <List<AuditEntry>
          className="member-cards" loading={log.isFetching} dataSource={log.data?.items}
          locale={{ emptyText: <Empty description={t('activity.empty')} /> }}
          pagination={log.data && log.data.total > PAGE ? { current: page, pageSize: PAGE, total: log.data.total, size: 'small', onChange: p => set({ page: String(p) }) } : false}
          renderItem={e => (
            <List.Item className="member-card">
              <div style={{ width: '100%' }}>
                <div className="dash-row">
                  <span>{event(e)}</span>
                  <span className="small muted">{dayjs(e.at).format('DD MMM, h:mm a')}</span>
                </div>
                <div className="small" style={{ marginTop: 4 }}><strong>{e.userName ?? reasonOf(e).username ?? t('activity.unknownUser')}</strong></div>
                <div className="small">{activityDetails(e.action, e.details, t)}</div>
                <div className="small muted num">{[e.clientIp, shortDevice(e.device)].filter(Boolean).join(' · ')}</div>
              </div>
            </List.Item>
          )}
        />
      ) : (
        <Table<AuditEntry>
          rowKey="id" size="middle" loading={log.isFetching} dataSource={log.data?.items} scroll={{ x: 860 }}
          rowClassName={e => e.action === 'LOGIN_FAILED' || e.action === 'ACCOUNT_LOCKED' ? 'row-alert' : ''}
          locale={{ emptyText: <Empty description={t('activity.empty')} /> }}
          pagination={{ current: page, pageSize: PAGE, total: log.data?.total, showSizeChanger: false, onChange: p => set({ page: String(p) }) }}
          columns={[
            { title: t('activity.when'), dataIndex: 'at', width: 130, render: when },
            { title: t('logins.event'), width: 170, render: (_, e) => event(e) },
            { title: t('logins.staff'), width: 170, render: (_, e) => who(e) },
            { title: t('activity.details'), render: (_, e) => <div className="activity-details">{activityDetails(e.action, e.details, t)}</div> },
            { title: t('logins.ip'), width: 130, responsive: ['xl'], render: (_, e) => <span className="num">{e.clientIp ?? '—'}</span> },
            {
              title: t('logins.device'), width: 170,
              render: (_, e) => e.device ? <Tooltip title={e.device}><span className="small">{shortDevice(e.device)}</span></Tooltip> : <span className="muted">—</span>,
            },
          ]}
        />
      )}
      <Space style={{ marginTop: 8 }}><span className="muted small">{t('logins.footnote')}</span></Space>
    </div>
  )
}

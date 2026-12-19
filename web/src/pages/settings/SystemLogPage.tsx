import { ReloadOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Empty, Input, Segmented, Table, Tag, Typography } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'

interface Entry { at: string; level: string; category: string; message: string; exception: string | null; ref: string | null; sangha: string | null; user: string | null }

const LEVEL_COLOR: Record<string, string> = { Warning: 'gold', Error: 'red', Critical: 'magenta' }

/** Where it came from, in staff words: the screen in the browser, a request, SMS, backups, the service itself. */
function source(category: string): string {
  if (category === 'Browser') return 'browser'
  if (category.includes('RequestLog')) return 'request'
  if (category.includes('Sms')) return 'sms'
  if (category.includes('Backup')) return 'backup'
  if (category.includes('ErrorMiddleware')) return 'server'
  return 'service'
}

/**
 * Recent warnings and errors (since the service last started), for the administrator: what failed, when, for whom,
 * and the reference a user saw on screen. The full history is in the log files and Application Insights.
 */
export default function SystemLogPage() {
  const { t } = useTranslation()
  const [level, setLevel] = useState<'all' | 'error'>('all')
  const [q, setQ] = useState('')
  const log = useQuery({
    queryKey: ['system-log', level, q],
    queryFn: () => api<{ since: string; items: Entry[] }>(`/system/log?level=${level}&q=${encodeURIComponent(q)}`),
    refetchInterval: 30_000,
  })
  return (
    <div>
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('syslog.title')}</h1>
        <Button icon={<ReloadOutlined />} loading={log.isFetching} onClick={() => void log.refetch()}>{t('syslog.refresh')}</Button>
      </div>
      <p className="muted" style={{ marginTop: 0 }}>{t('syslog.intro')}</p>
      {log.data && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('syslog.since', { at: dayjs(log.data.since).format('DD-MM-YYYY hh:mm A') })} />}
      <div className="fd-filters">
        <Segmented value={level} onChange={v => setLevel(v as typeof level)}
          options={[{ value: 'all', label: t('syslog.all') }, { value: 'error', label: t('syslog.errors') }]} />
        <Input.Search allowClear placeholder={t('syslog.find')} onSearch={v => setQ(v.trim())} style={{ maxWidth: 320 }} />
      </div>
      <Table<Entry> rowKey={(e, i) => `${e.at}-${i}`} size="small" loading={log.isLoading} dataSource={log.data?.items ?? []}
        pagination={{ pageSize: 50, hideOnSinglePage: true }} scroll={{ x: 760 }}
        locale={{ emptyText: <Empty description={t('syslog.none')} /> }}
        expandable={{
          rowExpandable: e => !!e.exception || e.message.length > 160 || e.message.includes('\n'),
          expandedRowRender: e => <pre className="syslog-detail">{e.message}{e.exception ? `\n\n${e.exception}` : ''}</pre>,
        }}
        columns={[
          { title: t('syslog.when'), width: 120, render: (_, e) => <span className="num small">{dayjs(e.at).format('DD-MM hh:mm:ss A')}</span> },
          { title: t('syslog.level'), width: 90, render: (_, e) => <Tag color={LEVEL_COLOR[e.level] ?? 'default'}>{t(`syslog.lv.${e.level}`, { defaultValue: e.level })}</Tag> },
          { title: t('syslog.source'), width: 100, responsive: ['lg'], render: (_, e) => <span className="small">{t(`syslog.src.${source(e.category)}`)}</span> },
          { title: t('syslog.what'), render: (_, e) => <span className="syslog-msg">{e.message.split('\n')[0]}</span> },
          { title: t('syslog.user'), width: 110, responsive: ['md'], render: (_, e) => <span className="small">{e.user ?? '—'}</span> },
          {
            title: t('syslog.ref'), width: 100,
            render: (_, e) => e.ref ? <Typography.Text className="num small" copyable={{ text: e.ref }}>{e.ref}</Typography.Text> : '—',
          },
        ]} />
      <p className="muted small" style={{ marginTop: 12 }}>{t('syslog.where')}</p>
    </div>
  )
}

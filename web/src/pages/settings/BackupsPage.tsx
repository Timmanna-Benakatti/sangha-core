import { CloudDownloadOutlined, DatabaseOutlined, LockOutlined, UnlockOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Descriptions, Skeleton, Table, Tag, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { api, apiBlobUrl } from '../../api/client'
import { useErrorText } from '../../i18n'
import { SettingsNav } from './SettingsNav'
import type { BackupStatus, BackupRun } from './backups'

const size = (b: number | null) => b === null ? '' : b < 1024 * 1024 ? `${(b / 1024).toFixed(0)} KB` : `${(b / 1024 / 1024).toFixed(1)} MB`
const when = (v: string | null) => v ? dayjs(v).format('DD-MM-YYYY HH:mm') : ''

export default function BackupsPage() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const status = useQuery({ queryKey: ['backups'], queryFn: () => api<BackupStatus>('/backups') })
  const now = useMutation({
    mutationFn: () => api<BackupRun>('/backups', { method: 'POST' }),
    onSuccess: r => {
      qc.invalidateQueries({ queryKey: ['backups'] })
      if (r.status === 'OK') message.success(t('bk.done', { size: size(r.sizeBytes) }))
      else message.error(t('bk.failed'))
    },
  })
  const download = async (r: BackupRun) => {
    try {
      const url = await apiBlobUrl(`/backups/${r.id}/file`)
      const a = document.createElement('a')
      a.href = url; a.download = r.fileName?.split('/').pop() ?? 'backup.dump'
      document.body.appendChild(a); a.click(); a.remove()
      setTimeout(() => URL.revokeObjectURL(url), 10_000)
    } catch (e) { message.error(errorText(e)) }
  }
  const s = status.data
  const kindLabel = (k: string) => t(`bk.kind.${k}`, { defaultValue: k })

  return (
    <div className="page page-wide">
      <SettingsNav />
      <h1 className="page-title">{t('bk.title')}</h1>
      <p className="muted" style={{ marginTop: -6 }}>{t('bk.intro')}</p>
      {status.isError && <Alert type="error" showIcon title={errorText(status.error)} />}
      {status.isLoading && <Skeleton active />}
      {s && (
        <>
          {s.stale && <Alert type="error" showIcon style={{ marginBottom: 12 }}
            title={s.lastOkAt ? t('bk.staleSince', { when: when(s.lastOkAt) }) : t('bk.never')} />}
          {s.lastFailed && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('bk.lastFailed', { when: when(s.lastFailed.startedAt) })}
            description={s.lastFailed.error} />}
          {!s.encrypted && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('bk.notEncrypted')} />}

          <Card style={{ marginBottom: 16 }}>
            <div className="bk-head">
              <Descriptions size="small" column={{ xs: 1, sm: 2, lg: 3 }} items={[
                { key: 'last', label: t('bk.last'), children: s.lastOkAt ? when(s.lastOkAt) : t('bk.none') },
                { key: 'when', label: t('bk.schedule'), children: s.enabled ? t('bk.nightly', { time: s.schedule }) : t('bk.off') },
                { key: 'enc', label: t('bk.protection'), children: s.encrypted ? <><LockOutlined /> {t('bk.encrypted')}</> : <><UnlockOutlined /> {t('bk.plain')}</> },
                { key: 'keep', label: t('bk.keep'), children: t('bk.keepRule', { days: s.keepDays, weeks: s.keepWeeks, months: s.keepMonths }) },
              ]} />
              <Button type="primary" icon={<DatabaseOutlined />} loading={now.isPending} onClick={() => now.mutate()}>{t('bk.now')}</Button>
            </div>
          </Card>

          <Card title={t('bk.history')}>
            <Table rowKey="id" size="middle" pagination={{ pageSize: 15, hideOnSinglePage: true }} dataSource={s.runs} scroll={{ x: 'max-content' }}
              columns={[
                { title: t('bk.taken'), render: (_, r) => <span className="num">{when(r.startedAt)}</span> },
                { title: t('bk.how'), responsive: ['sm'], render: (_, r) => <>{kindLabel(r.kind)}{r.requestedBy && <div className="muted small">{r.requestedBy}</div>}</> },
                { title: t('bk.result'), render: (_, r) => r.status === 'OK' ? <Tag color="green">{t('bk.ok')}</Tag>
                  : r.status === 'FAILED' ? <Tooltip title={r.error}><Tag color="red">{t('bk.fail')}</Tag></Tooltip> : <Tag>{t('bk.running')}</Tag> },
                { title: t('bk.size'), align: 'right', responsive: ['sm'], render: (_, r) => <span className="num">{size(r.sizeBytes)}</span> },
                { title: '', align: 'right', render: (_, r) => r.status !== 'OK' ? null : r.prunedAt
                  ? <span className="muted small">{t('bk.pruned')}</span>
                  : <Button size="small" icon={<CloudDownloadOutlined />} onClick={() => download(r)}>{t('bk.download')}</Button> },
              ]} />
            <p className="muted small" style={{ marginTop: 12 }}>{t('bk.downloadNote')}</p>
          </Card>
        </>
      )}
    </div>
  )
}

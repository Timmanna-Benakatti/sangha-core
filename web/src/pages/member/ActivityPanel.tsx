import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Avatar, Button, Empty, Input, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { ActivityItem } from '../../api/types'
import { Money } from '../../components/Money'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { Link } from 'react-router-dom'

const MAX = 500

const show = (field: string, v: string | null) =>
  !v ? '—' : field === 'dateOfBirth' ? dayjs(v).format('DD-MM-YYYY') : v

export function ActivityPanel({ memberId }: { memberId: string }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const { can } = useSession()
  const [text, setText] = useState('')
  const items = useQuery({ queryKey: ['activity', memberId], queryFn: () => api<ActivityItem[]>(`/members/${memberId}/activity`) })

  const add = useMutation({
    mutationFn: () => api<ActivityItem>(`/members/${memberId}/notes`, { body: { text } }),
    onSuccess: async () => { setText(''); await qc.invalidateQueries({ queryKey: ['activity', memberId] }) },
    onError: e => message.error(errorText(e)),
  })

  return (
    <aside className="activity no-print">
      <div className="activity-title-row">
        <h2 className="activity-title">{t('member.activity')}</h2>
        {can('audit.view') && <Link to={`/activity?memberId=${memberId}&from=2000-01-01`} className="small">{t('activity.fullLog')}</Link>}
      </div>
      <Input.TextArea
        value={text} onChange={e => setText(e.target.value)} maxLength={MAX} showCount autoSize={{ minRows: 2, maxRows: 5 }}
        placeholder={t('member.notePlaceholder')}
      />
      <Button type="primary" block style={{ marginTop: 22 }} disabled={!text.trim()} loading={add.isPending} onClick={() => add.mutate()}>
        {t('member.addNote')}
      </Button>

      <div className="activity-list">
        {items.isLoading && <Skeleton active />}
        {items.isError && <Alert type="error" showIcon title={errorText(items.error)} />}
        {items.data?.length === 0 && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={t('member.noActivity')} />}
        {items.data?.map(a => (
          <div key={a.id} className={`activity-item${a.action === 'MEMBER_NOTE' ? ' is-note' : ''}`}>
            <Avatar size={30} className="activity-avatar">{(a.userName ?? '?').slice(0, 1).toUpperCase()}</Avatar>
            <div className="activity-body">
              <div className="activity-head">
                <span><strong>{a.userName ?? t('member.system')}</strong>{a.role && t(`roles.${a.role}`, { defaultValue: a.role }) !== a.userName && <span className="muted small"> · {t(`roles.${a.role}`, { defaultValue: a.role })}</span>}</span>
                <time className="muted small" dateTime={a.at}>{dayjs(a.at).format('DD MMM, h:mm a')}</time>
              </div>
              {a.action === 'MEMBER_NOTE'
                ? <div className="activity-note">{a.note}</div>
                : a.action === 'MEMBER_UPDATED'
                  ? (
                    <div>
                      {t(`member.edit.logged.${a.section}`, { defaultValue: t('member.actions.MEMBER_UPDATED') })}
                      {!!a.changes?.length && (
                        <ul className="activity-changes">
                          {a.changes.filter(c => c.from || c.to).map(c => (
                            <li key={c.field}>
                              <span className="muted">{t(`member.fields.${c.field}`, { defaultValue: c.field })}:</span>{' '}
                              <s>{show(c.field, c.from)}</s> → <strong>{show(c.field, c.to)}</strong>
                            </li>
                          ))}
                        </ul>
                      )}
                    </div>
                  )
                : (
                  <div>
                    {t(`member.actions.${a.action}`, { defaultValue: t(`activity.actions.${a.action}`, { defaultValue: a.action }) })}
                    {a.amount && <> <Money value={a.amount} /></>}
                    {a.reference && <span className="num muted small"> · {a.reference}</span>}
                  </div>
                )}
            </div>
          </div>
        ))}
      </div>
    </aside>
  )
}

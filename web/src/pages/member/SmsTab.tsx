import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, Segmented, Skeleton, Switch, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { SMS_STATUS_COLOR, type SmsMemberPrefs } from '../sms/types'

/** On the member's page: the language of their text messages, which ones they get, and the last ones made. */
export function SmsTab({ memberId }: { memberId: number }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { can } = useSession()
  const q = useQuery({ queryKey: ['sms', 'member', memberId], queryFn: () => api<SmsMemberPrefs>(`/members/${memberId}/sms`) })
  const [edit, setEdit] = useState<{ lang: 'kn' | 'en'; stopped: string[] } | null>(null)
  const save = useMutation({
    mutationFn: (body: { lang: string; stopped: string[] }) => api<SmsMemberPrefs>(`/members/${memberId}/sms`, { method: 'PUT', body }),
    onSuccess: () => { message.success(t('sms.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['sms', 'member', memberId] }) },
    onError: e => message.error(errorText(e)),
  })
  const p = q.data
  if (q.isLoading || !p) return <Skeleton active />
  const v = edit ?? { lang: p.lang, stopped: p.stopped }
  const editable = can('member.edit')
  return (
    <>
      {!p.mobileOk && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('sms.memberNoMobile', { phone: p.mobile ?? '—' })} />}
      <Card size="small" title={t('sms.memberTitle')} style={{ marginBottom: 12 }}
        extra={edit && <Button type="primary" size="small" loading={save.isPending} onClick={() => save.mutate(v)}>{t('common.save')}</Button>}>
        <div className="field-heading">{t('sms.language')}</div>
        <Segmented value={v.lang} disabled={!editable} onChange={x => setEdit({ ...v, lang: x as 'kn' | 'en' })}
          options={[{ value: 'kn', label: 'ಕನ್ನಡ' }, { value: 'en', label: 'English' }]} />
        <div className="sms-choices">
          {p.choices.map(c => (
            <label key={c.code} className="sms-choice">
              <Switch size="small" disabled={!editable || !c.memberCanStop} checked={!v.stopped.includes(c.code)}
                onChange={on => setEdit({ ...v, stopped: on ? v.stopped.filter(x => x !== c.code) : [...v.stopped, c.code] })} />
              <span>{t(`sms.code.${c.code}`)}{!c.memberCanStop && <span className="muted small"> · {t('sms.alwaysOn')}</span>}</span>
            </label>
          ))}
        </div>
      </Card>
      <Card size="small" title={t('sms.recent')}>
        {p.recent.length === 0 ? <Empty description={t('sms.none')} /> : (
          <div className="sms-recent">
            {p.recent.map(m => (
              <div key={m.id} className="sms-recent-row">
                <div className="muted small num">{dayjs(m.createdAt).format('DD-MM-YYYY HH:mm')} · <Tag color={SMS_STATUS_COLOR[m.status]}>{t(`sms.st.${m.status}`)}</Tag></div>
                <div lang={m.lang}>{m.text}</div>
                {m.reason && <div className="muted small">{m.reason}</div>}
              </div>
            ))}
          </div>
        )}
      </Card>
    </>
  )
}

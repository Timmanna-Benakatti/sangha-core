import { CopyOutlined, SendOutlined, SyncOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Segmented, Select, Skeleton, Switch, Table, Tag, TimePicker } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import { useErrorText } from '../../i18n'
import { SMS_CODES, type SmsMode, type SmsSettings, type SmsTemplate } from '../sms/types'
import { SettingsNav } from './SettingsNav'

type Form = Omit<SmsSettings, 'activeSince' | 'hasGatewayKey' | 'remindersOn' | 'problems'> & { gatewayKey: string | null }

/** Text messages: how they are sent, the wording registered on DLT, and a test message. */
export default function SmsSettingsPage() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const settings = useQuery({ queryKey: ['sms', 'settings'], queryFn: () => api<SmsSettings>('/sms/settings') })
  const templates = useQuery({ queryKey: ['sms', 'templates'], queryFn: () => api<SmsTemplate[]>('/sms/templates') })
  const [edit, setEdit] = useState<Form | null>(null)
  const s = settings.data
  const f: Form | null = edit ?? (s ? { ...s, gatewayKey: null } : null)
  const set = (p: Partial<Form>) => f && setEdit({ ...f, ...p })
  const save = useMutation({
    mutationFn: (body: Form) => api<SmsSettings>('/sms/settings', { method: 'PUT', body }),
    onSuccess: () => { message.success(t('sms.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['sms'] }) },
    onError: e => message.error(errorText(e)),
  })
  const run = useMutation({
    mutationFn: () => api<{ made: number; reminders: number; sent: number; failed: number }>('/sms/run', { method: 'POST' }),
    onSuccess: r => { message.success(t('sms.ran', r)); void qc.invalidateQueries({ queryKey: ['sms'] }) },
    onError: e => message.error(errorText(e)),
  })
  if (settings.isLoading || !f || !s) return <div className="page page-wide"><SettingsNav /><Skeleton active /></div>
  const text = (k: keyof Form, label: string, extra: { placeholder?: string; maxLength?: number; lang?: string; hint?: string } = {}) => (
    <label className="field"><span>{label}</span>
      <Input value={(f[k] as string | null) ?? ''} placeholder={extra.placeholder} maxLength={extra.maxLength} lang={extra.lang}
        onChange={e => set({ [k]: e.target.value } as Partial<Form>)} />
      {extra.hint && <small className="muted">{extra.hint}</small>}
    </label>
  )
  const num = (k: keyof Form, label: string, min: number, max: number) => (
    <label className="field"><span>{label}</span>
      <InputNumber min={min} max={max} precision={0} value={f[k] as number} onChange={v => set({ [k]: v ?? min } as Partial<Form>)} style={{ width: '100%' }} />
    </label>
  )

  return (
    <div className="page page-wide">
      <SettingsNav />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('sms.title')}</h1>
        <Link to="/sms">{t('sms.outbox')}</Link>
        {s.mode !== 'OFF' && <Button icon={<SyncOutlined />} loading={run.isPending} onClick={() => run.mutate()}>{t('sms.runNow')}</Button>}
      </div>

      <Card size="small" style={{ marginBottom: 12 }}>
        <div className="field-heading">{t('sms.mode')}</div>
        <Segmented<SmsMode> value={f.mode} onChange={v => set({ mode: v })}
          options={(['OFF', 'RECORD', 'SEND'] as SmsMode[]).map(m => ({ value: m, label: t(`sms.m.${m}`) }))} />
        <p className="muted small" style={{ margin: '8px 0 0' }}>{t(`sms.mHint.${f.mode}`)}</p>
        {s.problems.length > 0 && (
          <Alert type={f.mode === 'SEND' ? 'error' : 'info'} showIcon style={{ marginTop: 12 }} title={t('sms.beforeSending')}
            description={<ul className="sms-problems">{s.problems.map(p => <li key={p}>{p}</li>)}</ul>} />
        )}
      </Card>

      <Card size="small" title={t('sms.dlt')} style={{ marginBottom: 12 }}>
        <div className="form-row three">
          {text('entityId', t('sms.entityId'), { placeholder: '1201…' })}
          {text('header', t('sms.header'), { placeholder: 'SDGSAI', maxLength: 6, hint: t('sms.headerHint') })}
          {text('officePhone', t('sms.officePhone'), { placeholder: '08350123456', maxLength: 11, hint: t('sms.officeHint') })}
        </div>
        <div className="form-row">
          {text('shortNameEn', t('sms.shortEn'), { placeholder: 'Sadguru Sai Sangha, Kaladagi', maxLength: 60 })}
          {text('shortNameKn', t('sms.shortKn'), { placeholder: 'ಸದ್ಗುರು ಸಾಯಿ ಸಂಘ, ಕಲಾದಗಿ', maxLength: 60, lang: 'kn' })}
        </div>
      </Card>

      <Card size="small" title={t('sms.company')} style={{ marginBottom: 12 }}>
        {text('gatewayUrl', t('sms.gatewayUrl'), { placeholder: 'https://…?authkey={key}&sender={header}&mobiles={mobile91}&DLT_TE_ID={template}&message={text}', hint: t('sms.gatewayHint') })}
        <label className="field"><span>{t('sms.gatewayKey')}</span>
          <Input.Password value={f.gatewayKey ?? ''} autoComplete="new-password" placeholder={s.hasGatewayKey ? t('sms.keySaved') : ''}
            onChange={e => set({ gatewayKey: e.target.value })} />
        </label>
      </Card>

      <Card size="small" title={t('sms.reminders')} style={{ marginBottom: 12 }}>
        <div className="form-row three">
          <label className="field"><span>{t('sms.reminderTime')}</span>
            <TimePicker format="HH:mm" minuteStep={15} allowClear={false} value={dayjs(f.reminderTime, 'HH:mm')} onChange={v => v && set({ reminderTime: v.format('HH:mm') })} style={{ width: '100%' }} /></label>
          {num('loanDueDays', t('sms.loanDueDays'), 1, 15)}
          {num('rdDueDays', t('sms.rdDueDays'), 1, 15)}
          {num('fdDays', t('sms.fdDays'), 1, 30)}
          {num('overdueAfterDays', t('sms.overdueAfter'), 1, 60)}
          {num('overdueEveryDays', t('sms.overdueEvery'), 7, 90)}
        </div>
        {s.remindersOn && <p className="muted small" style={{ margin: 0 }}>{t('sms.lastReminders', { date: dayjs(s.remindersOn).format('DD-MM-YYYY') })}</p>}
      </Card>

      <div className="sheet-actions" style={{ marginBottom: 20 }}>
        <Button type="primary" disabled={!edit} loading={save.isPending} onClick={() => save.mutate(f)}>{t('common.save')}</Button>
        {edit && <Button onClick={() => setEdit(null)}>{t('common.cancel')}</Button>}
      </div>

      <Templates list={templates.data ?? []} loading={templates.isLoading} />
      {s.mode !== 'OFF' && <TestSend list={templates.data ?? []} />}
    </div>
  )
}

function Templates({ list, loading }: { list: SmsTemplate[]; loading: boolean }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [ids, setIds] = useState<Record<string, string>>({})
  const save = useMutation({
    mutationFn: ({ x, id, active }: { x: SmsTemplate; id: string | null; active: boolean }) =>
      api<SmsTemplate>(`/sms/templates/${x.code}/${x.lang}`, { method: 'PUT', body: { dltTemplateId: id, isActive: active } }),
    onSuccess: () => { message.success(t('sms.saved')); void qc.invalidateQueries({ queryKey: ['sms'] }) },
    onError: e => message.error(errorText(e)),
  })
  const copy = (s: string) => { void navigator.clipboard?.writeText(s).then(() => message.success(t('sms.copied'))) }
  return (
    <Card size="small" title={t('sms.templates')} style={{ marginBottom: 12 }} styles={{ body: { padding: 0 } }}>
      <p className="muted small" style={{ margin: 12 }}>{t('sms.templatesHint')}</p>
      <Table rowKey={x => `${x.code}-${x.lang}`} size="small" loading={loading} dataSource={list} pagination={false} scroll={{ x: 'max-content' }}
        columns={[
          { title: t('sms.message'), render: (_, x) => <><strong>{t(`sms.code.${x.code}`)}</strong><div><Tag>{x.lang === 'kn' ? 'ಕನ್ನಡ' : 'English'}</Tag>{!x.memberCanStop && <Tag color="blue">{t('sms.alwaysOn')}</Tag>}</div></> },
          {
            title: t('sms.toRegister'), render: (_, x) => (
              <div className="sms-text">
                <div lang={x.lang}>{x.toRegister}</div>
                <div className="muted small">{t('sms.sample')}: <span lang={x.lang}>{x.sample}</span> · {t('sms.parts', { count: x.parts, length: x.length })}</div>
                <Button size="small" type="link" icon={<CopyOutlined />} onClick={() => copy(x.toRegister)}>{t('sms.copy')}</Button>
              </div>
            ),
          },
          {
            title: t('sms.templateId'), width: 230, render: (_, x) => {
              const key = `${x.code}-${x.lang}`
              const v = ids[key] ?? x.dltTemplateId ?? ''
              const changed = v !== (x.dltTemplateId ?? '')
              return (
                <span className="sms-id">
                  <Input size="small" value={v} inputMode="numeric" placeholder="1107…" onChange={e => setIds({ ...ids, [key]: e.target.value.replace(/\D/g, '') })} />
                  {changed && <Button size="small" type="primary" onClick={() => save.mutate({ x, id: v || null, active: x.isActive })}>{t('common.save')}</Button>}
                </span>
              )
            },
          },
          { title: t('sms.on'), render: (_, x) => <Switch size="small" checked={x.isActive} onChange={a => save.mutate({ x, id: x.dltTemplateId, active: a })} /> },
        ]} />
    </Card>
  )
}

function TestSend({ list }: { list: SmsTemplate[] }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [mobile, setMobile] = useState('')
  const [code, setCode] = useState<string>(SMS_CODES[0])
  const [lang, setLang] = useState<'kn' | 'en'>('kn')
  const go = useMutation({
    mutationFn: () => api<{ status: string; reason: string | null }>('/sms/test', { body: { mobile, code, lang } }),
    onSuccess: r => { message.info(t(`sms.st.${r.status}`) + (r.reason ? ` · ${r.reason}` : '')); void qc.invalidateQueries({ queryKey: ['sms'] }) },
    onError: e => message.error(errorText(e)),
  })
  const sample = list.find(x => x.code === code && x.lang === lang)?.sample
  return (
    <Card size="small" title={t('sms.test')}>
      <div className="form-row three">
        <label className="field"><span>{t('sms.testMobile')}</span><Input value={mobile} inputMode="tel" maxLength={14} onChange={e => setMobile(e.target.value)} /></label>
        <label className="field"><span>{t('sms.message')}</span>
          <Select value={code} onChange={setCode} options={SMS_CODES.map(c => ({ value: c, label: t(`sms.code.${c}`) }))} /></label>
        <label className="field"><span>{t('sms.language')}</span>
          <Select value={lang} onChange={setLang} options={[{ value: 'kn', label: 'ಕನ್ನಡ' }, { value: 'en', label: 'English' }]} /></label>
      </div>
      {sample && <p className="sms-preview" lang={lang}>{sample}</p>}
      <Button icon={<SendOutlined />} disabled={mobile.replace(/\D/g, '').length < 10} loading={go.isPending} onClick={() => go.mutate()}>{t('sms.sendTest')}</Button>
    </Card>
  )
}

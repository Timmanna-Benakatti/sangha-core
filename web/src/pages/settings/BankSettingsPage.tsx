import { CopyOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Radio, Select, Skeleton, Typography } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useErrorText, useLocalName } from '../../i18n'
import { copyText } from '../../lib/money'
import type { BankSettings } from '../bank/types'

type Form = Omit<BankSettings, 'bankGlName' | 'hookSecret' | 'hasClientSecret' | 'problems'> & { clientSecret: string | null }
interface Head { code: string; nameEn: string; nameKn: string }

/**
 * The sangha's connection to its bank (ICICI or Axis) for payments to members' bank accounts and money from members.
 * Simulation works fully with made-up bank replies; live needs the bank's specifications after onboarding.
 */
export default function BankSettingsPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const settings = useQuery({ queryKey: ['bank', 'settings'], queryFn: () => api<BankSettings>('/bank/settings') })
  const banks = useQuery({ queryKey: ['cheques', 'banks'], queryFn: () => api<Head[]>('/cheques/banks') })
  const [edit, setEdit] = useState<Form | null>(null)
  const s = settings.data
  const f: Form | null = edit ?? (s ? { ...s, clientSecret: null } : null)
  const set = (p: Partial<Form>) => f && setEdit({ ...f, ...p })
  const save = useMutation({
    mutationFn: (body: Form) => api<BankSettings>('/bank/settings', { method: 'PUT', body }),
    onSuccess: d => { qc.setQueryData(['bank', 'settings'], d); void qc.invalidateQueries({ queryKey: ['bank'] }); setEdit(null); message.success(t('bank.set.saved')) },
    onError: e => message.error(errorText(e)),
  })
  if (!s || !f) return <Skeleton active />
  return (
    <div>
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('bank.set.title')}</h1>
        <Button type="primary" disabled={!edit} loading={save.isPending} onClick={() => save.mutate(f)}>{t('common.save')}</Button>
      </div>
      <p className="muted" style={{ marginTop: 0 }}>{t('bank.set.intro')}</p>
      {s.problems.length > 0 && (
        <Alert type={s.mode === 'OFF' ? 'warning' : 'info'} showIcon style={{ marginBottom: 12 }}
          title={<ul className="plain-list">{s.problems.map(p => <li key={p}>{p}</li>)}</ul>} />
      )}
      <Card size="small" title={t('bank.set.connection')} style={{ marginBottom: 12 }}>
        <label className="field"><span>{t('bank.set.mode')}</span>
          <Radio.Group value={f.mode} onChange={e => set({ mode: e.target.value })} optionType="button"
            options={[{ value: 'OFF', label: t('bank.mode.OFF') }, { value: 'SIMULATE', label: t('bank.mode.SIMULATE') }, { value: 'LIVE', label: t('bank.mode.LIVE') }]} /></label>
        {f.mode === 'LIVE' && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('bank.set.liveNotReady', { bank: f.provider })} />}
        <div className="form-row">
          <label className="field"><span>{t('bank.set.provider')}</span>
            <Radio.Group value={f.provider} onChange={e => set({ provider: e.target.value })} optionType="button"
              options={[{ value: 'ICICI', label: 'ICICI Bank' }, { value: 'AXIS', label: 'Axis Bank' }]} /></label>
          <label className="field"><span>{t('bank.set.ledger')}</span>
            <Select value={f.bankGl} onChange={v => set({ bankGl: v })} loading={banks.isLoading}
              options={(banks.data ?? []).map(b => ({ value: b.code, label: `${b.code} · ${name(b.nameEn, b.nameKn)}` }))} /></label>
        </div>
        <div className="form-row">
          <label className="field"><span>{t('bank.set.accountNo')}</span>
            <Input className="num" value={f.accountNo ?? ''} maxLength={18} onChange={e => set({ accountNo: e.target.value.replace(/\D/g, '') || null })} /></label>
          <label className="field"><span>{t('bank.set.ifsc')}</span>
            <Input className="num" value={f.ifsc ?? ''} maxLength={11} onChange={e => set({ ifsc: e.target.value.toUpperCase() || null })} /></label>
          <label className="field"><span>{t('bank.set.vanPrefix')}</span>
            <Input className="num" value={f.vanPrefix} maxLength={8} onChange={e => set({ vanPrefix: e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, '') })} /></label>
        </div>
        <p className="muted small" style={{ marginTop: -4 }}>{t('bank.set.vanHint', { example: `${f.vanPrefix}00000013` })}</p>
      </Card>
      <Card size="small" title={t('bank.set.limits')} style={{ marginBottom: 12 }}>
        <p className="muted small" style={{ marginTop: 0 }}>{t('bank.set.limitsHint')}</p>
        <div className="form-row">
          <label className="field"><span>{t('bank.set.perPayment')}</span>
            <InputNumber min={1} precision={0} prefix="₹" value={f.perPaymentLimit} onChange={v => set({ perPaymentLimit: v ?? 1 })} style={{ width: '100%' }} /></label>
          <label className="field"><span>{t('bank.set.daily')}</span>
            <InputNumber min={1} precision={0} prefix="₹" value={f.dailyLimit} onChange={v => set({ dailyLimit: v ?? 1 })} style={{ width: '100%' }} /></label>
        </div>
      </Card>
      <Card size="small" title={t('bank.set.live')}>
        <p className="muted small" style={{ marginTop: 0 }}>{t('bank.set.liveHint', { bank: f.provider })}</p>
        <div className="form-row">
          <label className="field"><span>{t('bank.set.clientId')}</span>
            <Input value={f.clientId ?? ''} onChange={e => set({ clientId: e.target.value || null })} /></label>
          <label className="field"><span>{t('bank.set.clientSecret')}</span>
            <Input.Password value={f.clientSecret ?? ''} placeholder={s.hasClientSecret ? t('bank.set.secretKept') : ''} onChange={e => set({ clientSecret: e.target.value || null })} /></label>
        </div>
        <label className="field"><span>{t('bank.set.baseUrl')}</span>
          <Input value={f.apiBaseUrl ?? ''} onChange={e => set({ apiBaseUrl: e.target.value || null })} /></label>
        <label className="field"><span>{t('bank.set.hookSecret')}</span>
          <Typography.Text className="num small">
            {s.hookSecret.slice(0, 8)}…{s.hookSecret.slice(-4)}{' '}
            <Button size="small" type="link" icon={<CopyOutlined />} onClick={() => { void copyText(s.hookSecret); message.success(t('bank.set.copied')) }}>{t('bank.set.copy')}</Button>
          </Typography.Text></label>
        <p className="muted small">{t('bank.set.hookHint')}</p>
      </Card>
    </div>
  )
}

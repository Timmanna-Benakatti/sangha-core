import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Skeleton } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { DlSettings } from '../../api/types'
import { useErrorText } from '../../i18n'
import { SettingsNav } from './SettingsNav'

type Num = { ltv: number; margin: number; penal: number; minAmount: number; pigmyLtv: number }

/** Settings › Loans against deposits: how much of a deposit can be lent, and at what rate over it. */
export default function DlSettingsPage() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['dl', 'settings'], queryFn: () => api<DlSettings>('/dl/settings') })
  const [edit, setEdit] = useState<Num | null>(null)
  const s = q.data
  const v: Num | null = edit ?? (s ? { ltv: Number(s.ltv), margin: Number(s.margin), penal: Number(s.penal), minAmount: Number(s.minAmount), pigmyLtv: Number(s.pigmyLtv ?? 75) } : null)
  const save = useMutation({
    mutationFn: () => api<DlSettings>('/dl/settings', { method: 'PUT', body: v }),
    onSuccess: () => { message.success(t('dl.s.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['dl'] }) },
    onError: e => message.error(errorText(e)),
  })
  const set = (p: Partial<Num>) => setEdit({ ...v!, ...p })
  return (
    <div className="page page-wide">
      <SettingsNav />
      <h1 className="page-title">{t('dl.s.title')}</h1>
      {!v ? <Skeleton active /> : (
        <Card style={{ maxWidth: 720 }}>
          <div className="form-row three">
            <label className="field"><span>{t('dl.s.ltv')}</span><InputNumber min={10} max={95} precision={0} suffix="%" value={v.ltv} onChange={x => set({ ltv: x ?? 90 })} style={{ width: '100%' }} /></label>
            <label className="field"><span>{t('dl.s.pigmyLtv')}</span><InputNumber min={10} max={95} precision={0} suffix="%" value={v.pigmyLtv} onChange={x => set({ pigmyLtv: x ?? 75 })} style={{ width: '100%' }} /></label>
            <label className="field"><span>{t('dl.s.margin')}</span><InputNumber min={0} max={6} step={0.25} precision={2} suffix="%" value={v.margin} onChange={x => set({ margin: x ?? 0 })} style={{ width: '100%' }} /></label>
            <label className="field"><span>{t('dl.s.penal')}</span><InputNumber min={0} max={6} step={0.25} precision={2} suffix="%" value={v.penal} onChange={x => set({ penal: x ?? 0 })} style={{ width: '100%' }} /></label>
            <label className="field"><span>{t('dl.s.min')}</span><InputNumber min={100} precision={0} prefix="₹" value={v.minAmount} onChange={x => set({ minAmount: x ?? 1000 })} style={{ width: '100%' }} /></label>
          </div>
          <Alert type="info" showIcon style={{ marginTop: 12 }} title={t('dl.s.how', { ltv: v.ltv, pigmyLtv: v.pigmyLtv, margin: v.margin.toFixed(2), penal: v.penal.toFixed(2) })} />
          <Button type="primary" style={{ marginTop: 16 }} disabled={!edit} loading={save.isPending} onClick={() => save.mutate()}>{t('common.save')}</Button>
        </Card>
      )}
    </div>
  )
}

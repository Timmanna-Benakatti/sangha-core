import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Input, InputNumber, Modal, Switch, Table, Tag } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { RdScheme } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { SettingsNav } from './SettingsNav'

const blank: RdScheme = {
  code: '', nameEn: '', nameKn: '', months: 12, rate: '7.5', seniorExtra: '0.5', womenExtra: '0.25', minInstalment: '100', maxInstalment: null,
  lateFeePer100: '1.5', maxMissed: 3, prematurePenalty: '1', prematureMinMonths: 3, isActive: true, sort: 100,
}

/** Settings › RD schemes: tenure, rate, late fine, the stop after missed months and early-closure terms. */
export default function RdSchemesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const schemes = useQuery({ queryKey: ['rd-schemes'], queryFn: () => api<RdScheme[]>('/rd/schemes') })
  const [edit, setEdit] = useState<{ s: RdScheme; isNew: boolean } | null>(null)
  const save = useMutation({
    mutationFn: () => edit!.isNew ? api<RdScheme>('/rd/schemes', { body: edit!.s }) : api<RdScheme>(`/rd/schemes/${edit!.s.code}`, { method: 'PUT', body: edit!.s }),
    onSuccess: () => { message.success(t('rd.s.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['rd-schemes'] }) },
    onError: e => message.error(errorText(e)),
  })
  const set = (patch: Partial<RdScheme>) => setEdit(e => e && { ...e, s: { ...e.s, ...patch } })
  const num = (k: keyof RdScheme, label: string, opts: { min?: number; max?: number; step?: number; precision?: number; suffix?: string } = {}) => (
    <label className="field"><span>{label}</span>
      <InputNumber {...opts} value={edit!.s[k] === null ? null : Number(edit!.s[k])} onChange={v => set({ [k]: typeof blank[k] === 'number' ? (v ?? 0) : v === null ? null : String(v) } as Partial<RdScheme>)} style={{ width: '100%' }} />
    </label>
  )
  return (
    <div className="page page-wide">
      <SettingsNav />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('rd.s.title')}</h1>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setEdit({ s: blank, isNew: true })}>{t('rd.s.add')}</Button>
      </div>
      <Card styles={{ body: { padding: 0 } }}>
        <Table rowKey="code" loading={schemes.isLoading} dataSource={schemes.data ?? []} pagination={false} scroll={{ x: 900 }}
          columns={[
            { title: t('rd.s.scheme'), render: (_, s) => <><strong>{name(s.nameEn, s.nameKn)}</strong><div className="muted small num">{s.code}</div></> },
            { title: t('rd.s.months'), dataIndex: 'months', align: 'right' },
            { title: t('rd.rate'), align: 'right', render: (_, s) => <span className="num">{Number(s.rate).toFixed(2)}%<div className="muted small">+{Number(s.seniorExtra).toFixed(2)} / +{Number(s.womenExtra).toFixed(2)}</div></span> },
            { title: t('rd.s.minInst'), align: 'right', render: (_, s) => <span className="num">₹ {Number(s.minInstalment).toFixed(0)}</span> },
            { title: t('rd.s.fine'), align: 'right', render: (_, s) => <span className="num">₹ {Number(s.lateFeePer100).toFixed(2)}</span> },
            { title: t('rd.s.maxMissed'), dataIndex: 'maxMissed', align: 'right' },
            { title: t('rd.s.early'), render: (_, s) => <span className="small">{t('rd.s.earlyText', { penalty: Number(s.prematurePenalty).toFixed(2), months: s.prematureMinMonths })}</span> },
            { title: '', render: (_, s) => s.isActive ? <Tag color="green">{t('rd.s.active')}</Tag> : <Tag>{t('rd.s.inactive')}</Tag> },
            { title: '', align: 'right', render: (_, s) => <Button size="small" icon={<EditOutlined />} onClick={() => setEdit({ s, isNew: false })}>{t('rd.s.edit')}</Button> },
          ]} />
      </Card>
      <Modal open={!!edit} onCancel={() => setEdit(null)} title={edit?.isNew ? t('rd.s.add') : t('rd.s.edit')} width={640} destroyOnHidden
        okText={t('common.save')} okButtonProps={{ loading: save.isPending }} onOk={() => save.mutate()}>
        {edit && (
          <>
            <div className="form-row three">
              <label className="field"><span>{t('rd.s.code')}</span><Input value={edit.s.code} disabled={!edit.isNew} maxLength={10} onChange={e => set({ code: e.target.value.toUpperCase() })} /></label>
              <label className="field" style={{ gridColumn: 'span 2' }}><span>{t('rd.s.nameEn')}</span><Input value={edit.s.nameEn} onChange={e => set({ nameEn: e.target.value })} /></label>
            </div>
            <label className="field"><span>{t('rd.s.nameKn')}</span><Input value={edit.s.nameKn} lang="kn" onChange={e => set({ nameKn: e.target.value })} /></label>
            <div className="form-row three">
              {num('months', t('rd.s.months'), { min: 6, max: 120, precision: 0 })}
              {num('rate', t('rd.rate'), { min: 0.25, max: 29, step: 0.25, precision: 2, suffix: '%' })}
              {num('minInstalment', t('rd.s.minInst'), { min: 1, precision: 0 })}
              {num('seniorExtra', t('rd.s.senior'), { min: 0, max: 3, step: 0.25, precision: 2, suffix: '%' })}
              {num('womenExtra', t('rd.s.women'), { min: 0, max: 3, step: 0.25, precision: 2, suffix: '%' })}
              {num('maxInstalment', t('rd.s.maxInst'), { min: 1, precision: 0 })}
              {num('lateFeePer100', t('rd.s.fine'), { min: 0, max: 10, step: 0.25, precision: 2 })}
              {num('maxMissed', t('rd.s.maxMissed'), { min: 1, max: 12, precision: 0 })}
              {num('sort', t('rd.s.sort'), { min: 0, max: 999, precision: 0 })}
              {num('prematurePenalty', t('rd.s.penalty'), { min: 0, max: 5, step: 0.25, precision: 2, suffix: '%' })}
              {num('prematureMinMonths', t('rd.s.minMonths'), { min: 0, max: 24, precision: 0 })}
            </div>
            <label className="sbi-switch"><Switch checked={edit.s.isActive} onChange={v => set({ isActive: v })} /> {t('rd.s.offered')}</label>
          </>
        )}
      </Modal>
    </div>
  )
}

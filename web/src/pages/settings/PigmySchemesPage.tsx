import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Input, InputNumber, Modal, Switch, Table, Tag } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useErrorText, useLocalName } from '../../i18n'
import type { PgScheme } from '../pigmy/types'
import { SettingsNav } from './SettingsNav'

const blank: PgScheme = {
  code: '', nameEn: '', nameKn: '', months: 12, rate: '4', minDaily: '10', prematureMinMonths: 6, prematureDeduction: '3', prematureRateCut: '1', isActive: true, sort: 100, commissionRecoveryMonths: 6,
}

/** Settings › Pigmy schemes: tenure, rate on daily balances, smallest daily amount and early-closure terms. */
export default function PigmySchemesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const schemes = useQuery({ queryKey: ['pg-schemes'], queryFn: () => api<PgScheme[]>('/pigmy/schemes') })
  const [edit, setEdit] = useState<{ s: PgScheme; isNew: boolean } | null>(null)
  const save = useMutation({
    mutationFn: () => edit!.isNew ? api<PgScheme>('/pigmy/schemes', { body: edit!.s }) : api<PgScheme>(`/pigmy/schemes/${edit!.s.code}`, { method: 'PUT', body: edit!.s }),
    onSuccess: () => { message.success(t('rd.s.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['pg-schemes'] }) },
    onError: e => message.error(errorText(e)),
  })
  const set = (patch: Partial<PgScheme>) => setEdit(e => e && { ...e, s: { ...e.s, ...patch } })
  const num = (k: keyof PgScheme, label: string, opts: { min?: number; max?: number; step?: number; precision?: number; suffix?: string } = {}) => (
    <label className="field"><span>{label}</span>
      <InputNumber {...opts} value={Number(edit!.s[k])} onChange={v => set({ [k]: typeof blank[k] === 'number' ? (v ?? 0) : String(v ?? 0) } as Partial<PgScheme>)} style={{ width: '100%' }} />
    </label>
  )
  return (
    <div className="page page-wide">
      <SettingsNav />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('pg.s.title')}</h1>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setEdit({ s: blank, isNew: true })}>{t('rd.s.add')}</Button>
      </div>
      <Card styles={{ body: { padding: 0 } }}>
        <Table rowKey="code" loading={schemes.isLoading} dataSource={schemes.data ?? []} pagination={false} scroll={{ x: 'max-content' }}
          columns={[
            { title: t('rd.s.scheme'), render: (_, s) => <><strong>{name(s.nameEn, s.nameKn)}</strong> {!s.isActive && <Tag>{t('rd.s.inactive')}</Tag>}<div className="muted small num">{s.code}</div></> },
            { title: t('rd.s.months'), dataIndex: 'months', align: 'right' },
            { title: t('rd.rate'), align: 'right', render: (_, s) => <span className="num">{Number(s.rate).toFixed(2)}%</span> },
            { title: t('pg.s.minDaily'), align: 'right', render: (_, s) => <span className="num">₹ {Number(s.minDaily).toFixed(0)}</span> },
            { title: t('rd.s.early'), render: (_, s) => <span className="small">{t('pg.s.earlyText', { months: s.prematureMinMonths, pct: Number(s.prematureDeduction).toFixed(1), cut: Number(s.prematureRateCut).toFixed(1) })}</span> },
            { title: '', align: 'right', render: (_, s) => <Button size="small" icon={<EditOutlined />} aria-label={t('rd.s.edit')} onClick={() => setEdit({ s, isNew: false })} /> },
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
              {num('months', t('rd.s.months'), { min: 3, max: 120, precision: 0 })}
              {num('rate', t('rd.rate'), { min: 0, max: 19, step: 0.25, precision: 2, suffix: '%' })}
              {num('minDaily', t('pg.s.minDaily'), { min: 1, precision: 0 })}
              {num('prematureMinMonths', t('pg.s.minMonths'), { min: 0, max: 24, precision: 0 })}
              {num('prematureDeduction', t('pg.s.deduction'), { min: 0, max: 10, step: 0.5, precision: 2, suffix: '%' })}
              {num('prematureRateCut', t('pg.s.rateCut'), { min: 0, max: 10, step: 0.25, precision: 2, suffix: '%' })}
              {num('commissionRecoveryMonths', t('pg.s.recoveryMonths'), { min: 0, max: 60, precision: 0 })}
              {num('sort', t('rd.s.sort'), { min: 0, max: 999, precision: 0 })}
            </div>
            <label className="sbi-switch"><Switch checked={edit.s.isActive} onChange={v => set({ isActive: v })} /> {t('rd.s.offered')}</label>
          </>
        )}
      </Modal>
    </div>
  )
}

import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Input, InputNumber, Modal, Radio, Switch, Table, Tag } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { LnScheme } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { SettingsNav } from './SettingsNav'

const blank: LnScheme = {
  code: '', nameEn: '', nameKn: '', productCode: 'SL', interestGl: '4102', rate: '12', penalRate: '2', minAmount: '5000', maxAmount: '100000',
  maxMonths: 36, minSureties: 2, maxSureties: 3, processingPct: '0.5', processingMin: '100', isActive: true, sort: 100,
}

/** Settings › Loan schemes: rate, limits, tenure, sureties and fees for member loans. */
export default function LoanSchemesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const schemes = useQuery({ queryKey: ['ln-schemes'], queryFn: () => api<LnScheme[]>('/loans/schemes') })
  const [edit, setEdit] = useState<{ s: LnScheme; isNew: boolean } | null>(null)
  const save = useMutation({
    mutationFn: () => edit!.isNew ? api<LnScheme>('/loans/schemes', { body: edit!.s }) : api<LnScheme>(`/loans/schemes/${edit!.s.code}`, { method: 'PUT', body: edit!.s }),
    onSuccess: () => { message.success(t('ln.s.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['ln-schemes'] }) },
    onError: e => message.error(errorText(e)),
  })
  const set = (patch: Partial<LnScheme>) => setEdit(e => e && { ...e, s: { ...e.s, ...patch } })
  const num = (k: keyof LnScheme, label: string, opts: { min?: number; max?: number; step?: number; precision?: number; suffix?: string; prefix?: string } = {}) => (
    <label className="field"><span>{label}</span>
      <InputNumber {...opts} value={Number(edit!.s[k])} onChange={v => set({ [k]: typeof blank[k] === 'number' ? (v ?? 0) : String(v ?? 0) } as Partial<LnScheme>)} style={{ width: '100%' }} />
    </label>
  )
  return (
    <div className="page page-wide">
      <SettingsNav />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('ln.s.title')}</h1>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => setEdit({ s: blank, isNew: true })}>{t('ln.s.add')}</Button>
      </div>
      <Card styles={{ body: { padding: 0 } }}>
        <Table rowKey="code" loading={schemes.isLoading} dataSource={schemes.data ?? []} pagination={false} scroll={{ x: 900 }}
          columns={[
            { title: t('ln.s.scheme'), render: (_, s) => <><strong>{name(s.nameEn, s.nameKn)}</strong><div className="muted small num">{s.code} · {t(`ln.s.ledger.${s.productCode}`)}</div></> },
            { title: t('ln.rate'), align: 'right', render: (_, s) => <span className="num">{Number(s.rate).toFixed(2)}%<div className="muted small">{t('ln.s.penalShort', { rate: Number(s.penalRate).toFixed(2) })}</div></span> },
            { title: t('ln.s.range'), align: 'right', render: (_, s) => <span className="num">₹ {formatMoney(s.minAmount)} – ₹ {formatMoney(s.maxAmount)}</span> },
            { title: t('ln.s.maxMonths'), dataIndex: 'maxMonths', align: 'right' },
            { title: t('ln.sureties'), align: 'center', render: (_, s) => <span className="num">{s.minSureties}–{s.maxSureties}</span> },
            { title: t('ln.processing'), align: 'right', render: (_, s) => <span className="num small">{Number(s.processingPct).toFixed(2)}% (≥ ₹ {Number(s.processingMin).toFixed(0)})</span> },
            { title: '', render: (_, s) => s.isActive ? <Tag color="green">{t('rd.s.active')}</Tag> : <Tag>{t('rd.s.inactive')}</Tag> },
            { title: '', align: 'right', render: (_, s) => <Button size="small" icon={<EditOutlined />} onClick={() => setEdit({ s, isNew: false })}>{t('rd.s.edit')}</Button> },
          ]} />
      </Card>
      <Modal open={!!edit} onCancel={() => setEdit(null)} title={edit?.isNew ? t('ln.s.add') : t('rd.s.edit')} width={680} destroyOnHidden
        okText={t('common.save')} okButtonProps={{ loading: save.isPending }} onOk={() => save.mutate()}>
        {edit && (
          <>
            <div className="form-row three">
              <label className="field"><span>{t('rd.s.code')}</span><Input value={edit.s.code} disabled={!edit.isNew} maxLength={10} onChange={e => set({ code: e.target.value.toUpperCase() })} /></label>
              <label className="field" style={{ gridColumn: 'span 2' }}><span>{t('rd.s.nameEn')}</span><Input value={edit.s.nameEn} onChange={e => set({ nameEn: e.target.value })} /></label>
            </div>
            <label className="field"><span>{t('rd.s.nameKn')}</span><Input value={edit.s.nameKn} lang="kn" onChange={e => set({ nameKn: e.target.value })} /></label>
            <div className="field-heading">{t('ln.s.ledgerTitle')}</div>
            <Radio.Group value={edit.s.productCode} onChange={e => set({ productCode: e.target.value })} optionType="button"
              options={[{ value: 'SL', label: t('ln.s.ledger.SL') }, { value: 'VL', label: t('ln.s.ledger.VL') }]} />
            <div className="form-row three" style={{ marginTop: 12 }}>
              {num('rate', t('ln.rate'), { min: 1, max: 35, step: 0.25, precision: 2, suffix: '%' })}
              {num('penalRate', t('ln.penal'), { min: 0, max: 12, step: 0.25, precision: 2, suffix: '%' })}
              {num('maxMonths', t('ln.s.maxMonths'), { min: 1, max: 240, precision: 0 })}
              {num('minAmount', t('ln.s.min'), { min: 100, precision: 0, prefix: '₹' })}
              {num('maxAmount', t('ln.s.max'), { min: 100, precision: 0, prefix: '₹' })}
              {num('sort', t('rd.s.sort'), { min: 0, max: 999, precision: 0 })}
              {num('minSureties', t('ln.s.minSureties'), { min: 0, max: 5, precision: 0 })}
              {num('maxSureties', t('ln.s.maxSureties'), { min: 0, max: 5, precision: 0 })}
              <span />
              {num('processingPct', t('ln.s.processingPct'), { min: 0, max: 5, step: 0.25, precision: 2, suffix: '%' })}
              {num('processingMin', t('ln.s.processingMin'), { min: 0, precision: 0, prefix: '₹' })}
            </div>
            <label className="sbi-switch"><Switch checked={edit.s.isActive} onChange={v => set({ isActive: v })} /> {t('rd.s.offered')}</label>
          </>
        )}
      </Modal>
    </div>
  )
}

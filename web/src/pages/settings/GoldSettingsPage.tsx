import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input, InputNumber, Modal, Switch, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useBranchSession, useGoldRates, useGoldSchemes } from '../../api/queries'
import type { GoldRateEntry, GoldScheme } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { SettingsNav } from './SettingsNav'

type NumKeys = 'rate' | 'penalRate' | 'maxLtv' | 'perGramCap' | 'minAmount' | 'maxAmount' | 'processingPct' | 'processingMin' | 'appraisalFee'
type Fields = Omit<GoldScheme, NumKeys> & { [K in NumKeys]: number | null }

/** Settings › Gold loans: the day's gold rate, which values every new loan, and the gold loan schemes. */
export default function GoldSettingsPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const { can } = useSession()
  const rates = useGoldRates()
  const schemes = useGoldSchemes()
  const session = useBranchSession()
  const today = session.data?.day?.businessDate
  const latest = rates.data?.[0]
  const canRate = can('loan.sanction') || can('settings.edit')
  const [rate, setRate] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [editing, setEditing] = useState<GoldScheme | 'new' | null>(null)
  const [form] = Form.useForm<Fields>()

  const saveRate = useMutation({
    mutationFn: () => api<GoldRateEntry>('/gold/rates', { body: { rate22k: rate, note: note || null } }),
    onSuccess: r => { message.success(t('gold.s.rateSaved', { rate: formatMoney(r.rate22k) })); setRate(null); setNote(''); void qc.invalidateQueries({ queryKey: ['gold-rates'] }); void qc.invalidateQueries({ queryKey: ['gold'] }) },
    onError: e => message.error(errorText(e)),
  })
  const save = useMutation({
    mutationFn: (f: Fields) => {
      const s = (v: number | null) => v === null || v === undefined ? null : String(v)
      const body = { ...f, rate: s(f.rate), penalRate: s(f.penalRate ?? 0), maxLtv: s(f.maxLtv), perGramCap: s(f.perGramCap), minAmount: s(f.minAmount),
        maxAmount: s(f.maxAmount), processingPct: s(f.processingPct ?? 0), processingMin: s(f.processingMin ?? 0), appraisalFee: s(f.appraisalFee ?? 0) }
      return editing === 'new' ? api<GoldScheme>('/gold/schemes', { body }) : api<GoldScheme>(`/gold/schemes/${(editing as GoldScheme).code}`, { method: 'PUT', body })
    },
    onSuccess: () => { message.success(t('fd.schemeSaved')); setEditing(null); void qc.invalidateQueries({ queryKey: ['gold-schemes'] }) },
    onError: e => message.error(errorText(e)),
  })
  const open = (s: GoldScheme | 'new') => {
    form.resetFields()
    const n = (v: string | null) => v === null ? null : Number(v)
    form.setFieldsValue(s === 'new'
      ? { isActive: true, sort: 100, maxMonths: 12, maxLtv: 75, perGramCap: 10000, minAmount: 1000, penalRate: 2, processingPct: 0.25, processingMin: 50, appraisalFee: 50, minInterestDays: 15 } as Partial<Fields>
      : { ...s, rate: n(s.rate), penalRate: n(s.penalRate), maxLtv: n(s.maxLtv), perGramCap: n(s.perGramCap), minAmount: n(s.minAmount), maxAmount: n(s.maxAmount),
          processingPct: n(s.processingPct), processingMin: n(s.processingMin), appraisalFee: n(s.appraisalFee) })
    setEditing(s)
  }
  const isToday = !!latest && !!today && latest.effectiveOn === today

  return (
    <div className="page" style={{ maxWidth: 1100 }}>
      <h1 className="page-title">{t('nav.settings')}</h1>
      <SettingsNav />

      <Card title={t('gold.s.rateTitle')} size="small">
        <div className="gold-rate-set">
          <div>
            <div className="muted small">{t('gold.s.current')}</div>
            <div className="gold-rate-big num">{latest ? `₹ ${formatMoney(latest.rate22k)}` : '—'} <span className="small muted">{t('gold.perGram22')}</span></div>
            {latest && <div className="small muted">{t('gold.rateSet', { date: dayjs(latest.effectiveOn).format('DD-MM-YYYY'), by: latest.setBy })}{latest.note ? ` · ${latest.note}` : ''}</div>}
            {latest && !isToday && <Tag color="orange" style={{ marginTop: 6 }}>{t('gold.rateOld')}</Tag>}
          </div>
          {canRate && (
            <div className="gold-rate-form">
              <InputNumber size="large" min={1000} max={100000} precision={2} prefix="₹" value={rate} onChange={setRate} placeholder={latest ? String(Number(latest.rate22k)) : '14200'}
                style={{ width: 200 }} aria-label={t('gold.s.newRate')} />
              <Input value={note} onChange={e => setNote(e.target.value)} placeholder={t('gold.s.notePlaceholder')} maxLength={200} style={{ width: 240 }} />
              <Button type="primary" size="large" disabled={!rate} loading={saveRate.isPending} onClick={() => saveRate.mutate()}>{t('gold.s.setToday')}</Button>
            </div>
          )}
        </div>
        <p className="muted small" style={{ margin: '10px 0 0' }}>{t('gold.s.rateHelp')}</p>
        {(rates.data?.length ?? 0) > 1 && (
          <Table<GoldRateEntry> size="small" rowKey="id" pagination={false} dataSource={rates.data?.slice(0, 10)} style={{ marginTop: 8 }}
            columns={[
              { title: t('common.date'), render: (_, r) => <span className="num">{dayjs(r.effectiveOn).format('DD-MM-YYYY')}</span> },
              { title: t('gold.s.rate22'), align: 'right', render: (_, r) => <span className="num">₹ {formatMoney(r.rate22k)}</span> },
              { title: t('gold.s.setBy'), render: (_, r) => <span className="small">{r.setBy}{r.note ? ` · ${r.note}` : ''}</span> },
            ]} />
        )}
      </Card>

      <div className="page-head" style={{ marginTop: 20 }}>
        <p className="muted" style={{ maxWidth: '72ch', margin: 0 }}>{t('gold.s.schemesIntro')}</p>
        {can('settings.edit') && <Button icon={<PlusOutlined />} onClick={() => open('new')}>{t('fd.addScheme')}</Button>}
      </div>
      {schemes.isError && <Alert type="error" showIcon title={errorText(schemes.error)} />}
      <Card styles={{ body: { padding: 0 } }} style={{ marginTop: 12 }}>
        <Table<GoldScheme> rowKey="code" loading={schemes.isLoading} dataSource={schemes.data} pagination={false} size="middle" scroll={{ x: 900 }}
          rowClassName={s => s.isActive ? '' : 'row-muted'}
          columns={[
            { title: t('gold.scheme'), render: (_, s) => <div><strong>{name(s.nameEn, s.nameKn)}</strong> <span className="num muted small">{s.code}</span>{!s.isActive && <Tag style={{ marginLeft: 6 }}>{t('fd.inactive')}</Tag>}</div> },
            { title: t('gold.rate'), align: 'right', render: (_, s) => <div><strong className="num">{Number(s.rate).toFixed(2)}%</strong><div className="small muted num">+{Number(s.penalRate).toFixed(2)}% {t('gold.afterDue')}</div></div> },
            { title: t('gold.months'), align: 'right', render: (_, s) => <span className="num">{s.maxMonths}</span> },
            { title: t('gold.s.lending'), render: (_, s) => <span className="small">{t('gold.ltvShort', { ltv: Number(s.maxLtv) })}{s.perGramCap ? ` · ₹ ${formatMoney(s.perGramCap)}/g` : ''}</span> },
            { title: t('fd.amounts'), render: (_, s) => <span className="num small">₹ {formatMoney(s.minAmount)}{s.maxAmount ? ` – ₹ ${formatMoney(s.maxAmount)}` : '+'}</span> },
            { title: t('gold.fees'), render: (_, s) => <span className="small">{Number(s.processingPct) > 0 ? t('gold.s.processingShort', { pct: Number(s.processingPct), min: formatMoney(s.processingMin) }) : t('gold.s.noProcessing')} · {t('gold.s.appraisalShort', { fee: formatMoney(s.appraisalFee) })}</span> },
            { title: t('gold.minInterest'), render: (_, s) => <span className="small">{t('fd.days', { count: s.minInterestDays })}</span> },
            { title: '', width: 60, render: (_, s) => can('settings.edit') && <Button size="small" type="text" icon={<EditOutlined />} onClick={() => open(s)} aria-label={t('common.save')} /> },
          ]} />
      </Card>

      <Modal open={editing !== null} onCancel={() => setEditing(null)} onOk={() => form.submit()} confirmLoading={save.isPending} width={680} destroyOnHidden
        title={editing === 'new' ? t('fd.addScheme') : t('fd.editScheme')} okText={t('common.save')}>
        <Alert type="info" showIcon title={t('gold.s.changeNote')} style={{ marginBottom: 16 }} />
        <Form<Fields> form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
          <div className="form-row">
            <Form.Item name="nameKn" label={t('heads.nameKn')} rules={[{ required: true }]}><Input lang="kn" /></Form.Item>
            <Form.Item name="nameEn" label={t('heads.nameEn')} rules={[{ required: true }]}><Input /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="code" label={t('fd.code')} rules={[{ required: true, pattern: /^[A-Z0-9]{2,10}$/, message: t('profile.branchCodeHelp') }]}
              normalize={(v?: string) => v?.toUpperCase()}><Input disabled={editing !== 'new'} maxLength={10} /></Form.Item>
            <Form.Item name="rate" label={t('fd.ratePercent')} rules={[{ required: true }]}><InputNumber min={0.01} max={35.99} step={0.25} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="penalRate" label={t('gold.s.penalPercent')}><InputNumber min={0} max={11.99} step={0.5} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="maxMonths" label={t('gold.s.maxMonths')} rules={[{ required: true }]}><InputNumber min={1} max={36} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="maxLtv" label={t('gold.s.maxLtv')} rules={[{ required: true }]}><InputNumber min={1} max={90} step={5} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="perGramCap" label={t('gold.s.perGramCap')}><InputNumber min={1} step={100} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="minAmount" label={t('fd.minAmount')} rules={[{ required: true }]}><InputNumber min={1} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="maxAmount" label={t('fd.maxAmount')}><InputNumber min={1} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="minInterestDays" label={t('gold.s.minDays')}><InputNumber min={0} max={90} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="processingPct" label={t('gold.s.processingPct')}><InputNumber min={0} max={5} step={0.05} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="processingMin" label={t('gold.s.processingMin')}><InputNumber min={0} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="appraisalFee" label={t('gold.appraisalFee')}><InputNumber min={0} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row">
            <Form.Item name="sort" label={t('fd.sort')}><InputNumber min={0} max={999} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="isActive" label={t('fd.offered')} valuePropName="checked"><Switch /></Form.Item>
          </div>
        </Form>
      </Modal>
    </div>
  )
}

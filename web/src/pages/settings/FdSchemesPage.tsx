import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input, InputNumber, Modal, Select, Switch, Table, Tag } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useFdSchemes } from '../../api/queries'
import type { FdScheme } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { tenureText } from '../fd/fdText'
import { SettingsNav } from './SettingsNav'

type Fields = Omit<FdScheme, 'rate' | 'seniorExtra' | 'womenExtra' | 'minAmount' | 'maxAmount' | 'prematurePenalty'> &
  { rate: number; seniorExtra: number; womenExtra: number; minAmount: number; maxAmount: number | null; prematurePenalty: number }

/** Settings › FD schemes: the sangha's deposit rate card. A change applies to new FDs only. */
export default function FdSchemesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const schemes = useFdSchemes()
  const [editing, setEditing] = useState<FdScheme | 'new' | null>(null)
  const [form] = Form.useForm<Fields>()

  const save = useMutation({
    mutationFn: (f: Fields) => {
      const body = { ...f, rate: String(f.rate), seniorExtra: String(f.seniorExtra ?? 0), womenExtra: String(f.womenExtra ?? 0),
        minAmount: String(f.minAmount), maxAmount: f.maxAmount ? String(f.maxAmount) : null, prematurePenalty: String(f.prematurePenalty ?? 0) }
      return editing === 'new' ? api<FdScheme>('/fd/schemes', { body }) : api<FdScheme>(`/fd/schemes/${(editing as FdScheme).code}`, { method: 'PUT', body })
    },
    onSuccess: () => { message.success(t('fd.schemeSaved')); setEditing(null); void qc.invalidateQueries({ queryKey: ['fd-schemes'] }) },
    onError: e => message.error(errorText(e)),
  })

  const open = (s: FdScheme | 'new') => {
    form.resetFields()
    form.setFieldsValue(s === 'new'
      ? { interestMode: 'CUMULATIVE', isActive: true, sort: 100, minAmount: 1000, seniorExtra: 0.5, womenExtra: 0.25, prematurePenalty: 1, prematureMinDays: 90 } as Partial<Fields>
      : { ...s, rate: Number(s.rate), seniorExtra: Number(s.seniorExtra), womenExtra: Number(s.womenExtra), minAmount: Number(s.minAmount),
          maxAmount: s.maxAmount ? Number(s.maxAmount) : null, prematurePenalty: Number(s.prematurePenalty) })
    setEditing(s)
  }

  return (
    <div className="page" style={{ maxWidth: 1100 }}>
      <h1 className="page-title">{t('nav.settings')}</h1>
      <SettingsNav />
      <div className="page-head">
        <p className="muted" style={{ maxWidth: '72ch', margin: 0 }}>{t('fd.schemesIntro')}</p>
        <Button icon={<PlusOutlined />} onClick={() => open('new')}>{t('fd.addScheme')}</Button>
      </div>
      {schemes.isError && <Alert type="error" showIcon title={errorText(schemes.error)} />}
      <Card styles={{ body: { padding: 0 } }} style={{ marginTop: 16 }}>
        <Table<FdScheme> rowKey="code" loading={schemes.isLoading} dataSource={schemes.data} pagination={false} size="middle" scroll={{ x: 900 }}
          rowClassName={s => s.isActive ? '' : 'row-muted'}
          columns={[
            { title: t('fd.scheme'), render: (_, s) => <div><strong>{name(s.nameEn, s.nameKn)}</strong> <span className="num muted small">{s.code}</span>{!s.isActive && <Tag style={{ marginLeft: 6 }}>{t('fd.inactive')}</Tag>}</div> },
            { title: t('fd.period'), render: (_, s) => tenureText(s, t) },
            { title: t('fd.rate'), align: 'right', render: (_, s) => <strong className="num">{Number(s.rate).toFixed(2)}%</strong> },
            { title: t('fd.extras'), render: (_, s) => <span className="small">{t('fd.seniorShort', { rate: Number(s.seniorExtra).toFixed(2) })} · {t('fd.womenShort', { rate: Number(s.womenExtra).toFixed(2) })}</span> },
            { title: t('fd.interestPaid'), render: (_, s) => t(`fd.modes.${s.interestMode}`) },
            { title: t('fd.amounts'), render: (_, s) => <span className="num small">₹ {formatMoney(s.minAmount)}{s.maxAmount ? ` – ₹ ${formatMoney(s.maxAmount)}` : '+'}</span> },
            { title: t('fd.early'), render: (_, s) => <span className="small">{t('fd.earlyShort', { days: s.prematureMinDays, penalty: Number(s.prematurePenalty).toFixed(2) })}</span> },
            { title: '', width: 60, render: (_, s) => <Button size="small" type="text" icon={<EditOutlined />} onClick={() => open(s)} aria-label={t('common.save')} /> },
          ]} />
      </Card>

      <Modal open={editing !== null} onCancel={() => setEditing(null)} onOk={() => form.submit()} confirmLoading={save.isPending} width={640} destroyOnHidden
        title={editing === 'new' ? t('fd.addScheme') : t('fd.editScheme')} okText={t('common.save')}>
        <Alert type="info" showIcon title={t('fd.rateChangeNote')} style={{ marginBottom: 16 }} />
        <Form<Fields> form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
          <div className="form-row">
            <Form.Item name="nameKn" label={t('heads.nameKn')} rules={[{ required: true }]}><Input lang="kn" /></Form.Item>
            <Form.Item name="nameEn" label={t('heads.nameEn')} rules={[{ required: true }]}><Input /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="code" label={t('fd.code')} rules={[{ required: true, pattern: /^[A-Z0-9]{2,10}$/, message: t('profile.branchCodeHelp') }]}
              normalize={(v?: string) => v?.toUpperCase()}><Input disabled={editing !== 'new'} maxLength={10} /></Form.Item>
            <Form.Item name="minDays" label={t('fd.minDays')} rules={[{ required: true }]}><InputNumber min={7} max={3660} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="maxDays" label={t('fd.maxDays')} rules={[{ required: true }]}><InputNumber min={7} max={3660} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="rate" label={t('fd.ratePercent')} rules={[{ required: true }]}><InputNumber min={0.01} max={29.99} step={0.05} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="seniorExtra" label={t('fd.seniorExtra')}><InputNumber min={0} max={3} step={0.05} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="womenExtra" label={t('fd.womenExtra')}><InputNumber min={0} max={3} step={0.05} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="interestMode" label={t('fd.interestPaid')}>
              <Select options={(['CUMULATIVE', 'MONTHLY', 'QUARTERLY'] as const).map(m => ({ value: m, label: t(`fd.modes.${m}`) }))} />
            </Form.Item>
            <Form.Item name="minAmount" label={t('fd.minAmount')} rules={[{ required: true }]}><InputNumber min={1} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="maxAmount" label={t('fd.maxAmount')}><InputNumber min={1} style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="prematureMinDays" label={t('fd.earlyMinDays')}><InputNumber min={0} max={3660} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="prematurePenalty" label={t('fd.earlyPenalty')}><InputNumber min={0} max={5} step={0.25} style={{ width: '100%' }} /></Form.Item>
            <Form.Item name="sort" label={t('fd.sort')}><InputNumber min={0} max={999} style={{ width: '100%' }} /></Form.Item>
          </div>
          <Form.Item name="isActive" label={t('fd.offered')} valuePropName="checked"><Switch /></Form.Item>
        </Form>
      </Modal>
    </div>
  )
}

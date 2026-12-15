import { PrinterOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Checkbox, DatePicker, Drawer, Form, Grid, Input, Radio, Skeleton, Space, Table } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useRef } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession } from '../../api/queries'
import type { ClosurePreview, MemberDetail } from '../../api/types'
import { Money } from '../../components/Money'
import { useErrorText, useLocalName } from '../../i18n'
import { newKey } from '../../lib/money'

const REASONS = ['moving', 'ownRequest', 'notUsing', 'other'] as const

/**
 * Closing a membership. Print the closure application, have the member sign it, then send the
 * closure for a manager's approval. On approval the shares and savings are paid out in cash.
 */
export function ClosePanel({ m, open, onClose }: { m: MemberDetail; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const screens = Grid.useBreakpoint()
  const session = useBranchSession()
  const day = session.data?.day
  const [form] = Form.useForm<{ applicationDate: Dayjs; reasonKind: string; reasonText?: string; formReceived: boolean }>()
  const reasonKind = Form.useWatch('reasonKind', form)
  const key = useRef(newKey('close'))

  const preview = useQuery({ queryKey: ['closure', String(m.id)], queryFn: () => api<ClosurePreview>(`/members/${m.id}/closure`), enabled: open })
  const p = preview.data

  const send = useMutation({
    mutationFn: async () => {
      const v = await form.validateFields()
      const reason = v.reasonKind === 'other' ? v.reasonText!.trim() : t(`closure.reasons.${v.reasonKind}`)
      return api<{ requestId: number; total: string }>(`/members/${m.id}/closure`, {
        body: { applicationDate: v.applicationDate.format('YYYY-MM-DD'), reason, formReceived: v.formReceived, idempotencyKey: key.current },
      })
    },
    onSuccess: async () => {
      message.success(t('closure.sent'))
      await Promise.all([
        qc.invalidateQueries({ queryKey: ['closure', String(m.id)] }),
        qc.invalidateQueries({ queryKey: ['approvals'] }),
        qc.invalidateQueries({ queryKey: ['activity', String(m.id)] }),
      ])
      key.current = newKey('close')
    },
  })

  return (
    <Drawer open={open} onClose={onClose} title={t('closure.title', { name: name(m.nameEn, m.nameKn) })} width={screens.md ? 640 : '100%'} destroyOnHidden
      footer={p && !p.pendingRequestId && p.blockers.length === 0 && (
        <div className="edit-footer">
          <Button icon={<PrinterOutlined />} onClick={() => nav(`/members/${m.id}/closure-form`)}>{t('closure.printForm')}</Button>
          <Space>
            <Button size="large" onClick={onClose}>{t('common.cancel')}</Button>
            <Button size="large" type="primary" danger loading={send.isPending} onClick={() => send.mutate()} disabled={day?.state !== 'OPEN'}>
              {t('closure.send')}
            </Button>
          </Space>
        </div>
      )}>
      {preview.isLoading && <Skeleton active />}
      {preview.isError && <Alert type="error" showIcon title={errorText(preview.error)} />}
      {p && (
        <>
          {p.pendingRequestId && (
            <Alert type="info" showIcon style={{ marginBottom: 16 }} title={t('closure.pending')} description={t('closure.pendingHint')}
              action={<Button size="small" onClick={() => nav(`/members/${m.id}/closure-form`)}>{t('closure.printForm')}</Button>} />
          )}
          {!p.pendingRequestId && p.blockers.length > 0 && (
            <Alert type="error" showIcon style={{ marginBottom: 16 }} title={t('closure.blocked')}
              description={<ul className="plain-list">{p.blockers.map((b, i) => <li key={i}>{t(`errors.${b.code}`, { defaultValue: b.message })}</li>)}</ul>} />
          )}

          <h3 className="closure-h">{t('closure.refund')}</h3>
          <Table size="small" pagination={false} rowKey="accountNo" dataSource={p.refund}
            columns={[
              { title: t('member.pb.account'), render: (_, l) => <>{name(l.nameEn, l.nameKn)} <span className="num muted">{l.accountNo}</span></> },
              { title: t('common.amount'), dataIndex: 'balance', align: 'right', render: v => <Money value={v} /> },
            ]}
            summary={() => (
              <Table.Summary.Row>
                <Table.Summary.Cell index={0}><strong>{t('closure.payInCash')}</strong></Table.Summary.Cell>
                <Table.Summary.Cell index={1} align="right"><strong><Money value={p.total} /></strong></Table.Summary.Cell>
              </Table.Summary.Row>
            )} />

          {p.notRefunded.length > 0 && <>
            <h3 className="closure-h">{t('closure.kept')}</h3>
            <ul className="plain-list muted">
              {p.notRefunded.map((k, i) => <li key={i}>{name(k.nameEn, k.nameKn)} · <Money value={k.amount} /></li>)}
            </ul>
          </>}

          {!p.pendingRequestId && p.blockers.length === 0 && (
            <Form form={form} layout="vertical" style={{ marginTop: 20 }}
              initialValues={{ applicationDate: day ? dayjs(day.businessDate) : dayjs(), reasonKind: 'ownRequest', formReceived: false }}>
              <Form.Item name="applicationDate" label={t('closure.applicationDate')} rules={[{ required: true, message: t('wizard.required') }]}>
                <DatePicker format="DD-MM-YYYY" style={{ width: 200 }}
                  disabledDate={d => d.isAfter(dayjs(day?.businessDate)) || d.isBefore(dayjs(m.joinedOn))} />
              </Form.Item>
              <Form.Item name="reasonKind" label={t('closure.reason')}>
                <Radio.Group options={REASONS.map(r => ({ value: r, label: t(`closure.reasons.${r}`) }))} />
              </Form.Item>
              {reasonKind === 'other' && (
                <Form.Item name="reasonText" rules={[{ required: true, min: 3, message: t('wizard.required') }]}>
                  <Input.TextArea maxLength={200} showCount autoSize={{ minRows: 2 }} />
                </Form.Item>
              )}
              <Form.Item name="formReceived" valuePropName="checked"
                rules={[{ validator: (_, v) => v ? Promise.resolve() : Promise.reject(new Error(t('closure.formNeeded'))) }]}>
                <Checkbox>{t('closure.formReceived')}</Checkbox>
              </Form.Item>
              <Alert type="warning" showIcon title={t('closure.whatHappens')} />
              {send.isError && <Alert type="error" showIcon style={{ marginTop: 12 }} title={errorText(send.error)} />}
            </Form>
          )}
        </>
      )}
    </Drawer>
  )
}

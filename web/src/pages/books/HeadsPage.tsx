import { EditOutlined, PlusOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input, Modal, Segmented, Space, Switch, Table, Tag, Tooltip } from 'antd'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { Head } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { SidedAmount } from '../../components/SidedAmount'

type Node = Head & { children?: Node[] }

/** Books › Account heads: the chart of accounts with balances, opening into each head's ledger. */
export default function HeadsPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { branch, can } = useSession()
  const qc = useQueryClient()
  const canAll = branch?.role === 'ADMIN' || branch?.role === 'MANAGER' || branch?.role === 'AUDITOR'
  const canEdit = can('settings.edit')
  const [scope, setScope] = useState<'branch' | 'all'>('branch')
  const [q, setQ] = useState('')
  const [usedOnly, setUsedOnly] = useState(false)
  const [expanded, setExpanded] = useState<readonly React.Key[]>(['1', '2', '3', '4', '5'])
  const [editing, setEditing] = useState<{ mode: 'add'; parent: Head } | { mode: 'edit'; head: Head } | null>(null)
  const [form] = Form.useForm<{ nameEn: string; nameKn?: string; isActive?: boolean }>()

  const heads = useQuery({ queryKey: ['heads', branch?.id, scope], queryFn: () => api<Head[]>(`/heads?allBranches=${scope === 'all'}`) })

  const tree = useMemo(() => {
    const term = q.trim().toLowerCase()
    const list = heads.data ?? []
    const matches = (h: Head) => !term || h.code.startsWith(term) || h.nameEn.toLowerCase().includes(term) || h.nameKn.includes(q.trim())
    const used = (h: Head) => Number(h.debit) !== 0 || Number(h.credit) !== 0
    const byParent = new Map<string | null, Head[]>()
    for (const h of list) byParent.set(h.parentCode, [...(byParent.get(h.parentCode) ?? []), h])
    const build = (parent: string | null): Node[] => (byParent.get(parent) ?? []).flatMap(h => {
      const kids = build(h.code)
      const keep = h.level === 3 ? matches(h) && (!usedOnly || used(h)) : kids.length > 0 || (matches(h) && !usedOnly)
      return keep ? [{ ...h, children: h.level < 3 ? kids : undefined }] : []
    })
    return build(null)
  }, [heads.data, q, usedOnly])

  const save = useMutation({
    mutationFn: (f: { nameEn: string; nameKn?: string; isActive?: boolean }) => editing?.mode === 'add'
      ? api<Head>('/heads', { body: { parentCode: editing.parent.code, nameEn: f.nameEn, nameKn: f.nameKn } })
      : api<Head>(`/heads/${editing!.mode === 'edit' ? editing!.head.code : ''}`, { method: 'PUT', body: { nameEn: f.nameEn, nameKn: f.nameKn, isActive: f.isActive ?? true } }),
    onSuccess: h => {
      message.success(editing?.mode === 'add' ? t('heads.added', { code: h.code }) : t('heads.saved'))
      setEditing(null)
      void qc.invalidateQueries({ queryKey: ['heads'] })
      void qc.invalidateQueries({ queryKey: ['voucher-options'] })
    },
    onError: e => message.error(errorText(e)),
  })

  const openAdd = (parent: Head) => { form.resetFields(); setEditing({ mode: 'add', parent }) }
  const openEdit = (head: Head) => { form.setFieldsValue({ nameEn: head.nameEn, nameKn: head.nameKn, isActive: head.isActive }); setEditing({ mode: 'edit', head }) }

  return (
    <div className="page" style={{ maxWidth: 1100 }}>
      <div className="page-head">
        <div>
          <h1 className="page-title">{t('heads.title')}</h1>
          <p className="muted" style={{ maxWidth: '72ch', margin: 0 }}>{t('heads.intro')}</p>
        </div>
        {canAll && (
          <Segmented value={scope} onChange={v => setScope(v as 'branch' | 'all')}
            options={[{ value: 'branch', label: t('reports.thisBranch') }, { value: 'all', label: t('reports.consolidated') }]} />
        )}
      </div>
      <Space wrap style={{ margin: '16px 0' }}>
        <Input.Search allowClear placeholder={t('heads.search')} value={q} onChange={e => { setQ(e.target.value); if (e.target.value) setExpanded((heads.data ?? []).map(h => h.code)) }} style={{ width: 300 }} />
        <Space><Switch checked={usedOnly} onChange={setUsedOnly} aria-label={t('heads.usedOnly')} />{t('heads.usedOnly')}</Space>
      </Space>
      {heads.isError && <Alert type="error" showIcon title={errorText(heads.error)} />}
      <Card styles={{ body: { padding: 0 } }}>
        <Table<Node>
          rowKey="code" dataSource={tree} loading={heads.isLoading} pagination={false} size="small" scroll={{ x: 760 }}
          expandable={{ expandedRowKeys: expanded, onExpandedRowsChange: setExpanded, indentSize: 18 }}
          rowClassName={h => `head-level-${h.level}${h.isActive ? '' : ' row-muted'}`}
          columns={[
            {
              title: t('heads.head'), render: (_, h) => (
                <span className="head-name">
                  <span className="num muted">{h.code}</span>
                  {h.level === 3
                    ? <Link to={`/books/ledger/${h.code}`}>{name(h.nameEn, h.nameKn)}</Link>
                    : <span>{name(h.nameEn, h.nameKn)}</span>}
                  {h.isControl && <Tooltip title={t('heads.controlHelp')}><Tag>{t('heads.control')}</Tag></Tooltip>}
                  {!h.isSystem && <Tag color="blue">{t('heads.own')}</Tag>}
                  {!h.isActive && <Tag>{t('heads.closed')}</Tag>}
                </span>
              ),
            },
            { title: t('common.debit'), align: 'right', width: 150, render: (_, h) => Number(h.debit) ? <span className="num">{formatMoney(h.debit)}</span> : null },
            { title: t('common.credit'), align: 'right', width: 150, render: (_, h) => Number(h.credit) ? <span className="num">{formatMoney(h.credit)}</span> : null },
            { title: t('common.balance'), align: 'right', width: 180, render: (_, h) => <SidedAmount value={h.balance} normal={h.normalBalance} /> },
            {
              title: '', width: 110, align: 'right', render: (_, h) => canEdit && (
                h.level === 2 && h.canAddUnder
                  ? <Button size="small" type="text" icon={<PlusOutlined />} onClick={() => openAdd(h)}>{t('heads.add')}</Button>
                  : h.level === 3 && !h.isSystem
                    ? <Button size="small" type="text" icon={<EditOutlined />} onClick={() => openEdit(h)} aria-label={t('heads.edit')} />
                    : null
              ),
            },
          ]}
        />
      </Card>

      <Modal
        open={editing !== null} onCancel={() => setEditing(null)} onOk={() => form.submit()} confirmLoading={save.isPending}
        okText={editing?.mode === 'add' ? t('heads.add') : t('common.save')} destroyOnHidden
        title={editing?.mode === 'add' ? t('heads.addTitle', { group: name(editing.parent.nameEn, editing.parent.nameKn) }) : t('heads.edit')}
      >
        {editing?.mode === 'add' && editing.parent.code === '3200' && <Alert type="info" showIcon title={t('heads.bankHint')} style={{ marginBottom: 16 }} />}
        <Form form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
          <Form.Item name="nameEn" label={t('heads.nameEn')} rules={[{ required: true, min: 3, max: 120 }]}><Input /></Form.Item>
          <Form.Item name="nameKn" label={t('heads.nameKn')} extra={t('heads.nameKnHelp')}><Input /></Form.Item>
          {editing?.mode === 'edit' && (
            <Form.Item name="isActive" label={t('heads.inUse')} valuePropName="checked" extra={t('heads.closeHelp')}><Switch /></Form.Item>
          )}
        </Form>
      </Modal>
    </div>
  )
}

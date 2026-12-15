import {
  CopyOutlined, KeyOutlined, LockOutlined, MoreOutlined, PlusOutlined, StopOutlined, UnlockOutlined, UserAddOutlined, WalletOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Alert, App, Button, Card, Drawer, Dropdown, Form, Grid, Input, Modal, Segmented, Select, Skeleton, Space, Table, Tag, Tooltip,
} from 'antd'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { StaffUser, UserAdminOptions, UserStatus, UserWithPassword } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'

const STATUS_COLOR: Record<UserStatus, string> = { ACTIVE: 'green', LOCKED: 'orange', DISABLED: 'default' }

interface EditFields { username?: string; fullName: string; phone?: string; preferredLang: 'kn' | 'en'; roles: { branchId: number; role: string }[] }

/** Settings › Staff users: who can sign in, what each person may do at each branch, and their cash drawers. */
export default function UsersPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const { auth } = useSession()
  const qc = useQueryClient()
  const users = useQuery({ queryKey: ['users'], queryFn: () => api<StaffUser[]>('/users') })
  const options = useQuery({ queryKey: ['users', 'options'], queryFn: () => api<UserAdminOptions>('/users/options') })
  const [show, setShow] = useState<'ACTIVE' | 'ALL'>('ACTIVE')
  const [editing, setEditing] = useState<StaffUser | 'new' | null>(null)
  const [password, setPassword] = useState<UserWithPassword | null>(null)
  const [disabling, setDisabling] = useState<StaffUser | null>(null)
  const [reason, setReason] = useState('')
  const [form] = Form.useForm<EditFields>()
  const screens = Grid.useBreakpoint()

  const refresh = () => qc.invalidateQueries({ queryKey: ['users'] })
  const onError = (e: unknown) => message.error(errorText(e))

  const save = useMutation<StaffUser | UserWithPassword, Error, EditFields>({
    mutationFn: (f: EditFields) => editing === 'new'
      ? api<UserWithPassword>('/users', { body: f })
      : api<StaffUser>(`/users/${(editing as StaffUser).id}`, {
        method: 'PUT',
        body: { fullName: f.fullName, phone: f.phone, preferredLang: f.preferredLang, roles: (editing as StaffUser).id === auth?.user.id ? null : f.roles },
      }),
    onSuccess: async res => {
      if ('temporaryPassword' in res) setPassword(res as UserWithPassword)
      else message.success(t('users.saved'))
      setEditing(null)
      await refresh()
    },
    onError,
  })

  const act = useMutation({
    mutationFn: ({ user, action, body }: { user: StaffUser; action: string; body?: unknown }) =>
      api<StaffUser | UserWithPassword>(`/users/${user.id}/${action}`, { body: body ?? {} }),
    onSuccess: async (res, v) => {
      if ('temporaryPassword' in res) setPassword(res as UserWithPassword)
      else message.success(t(`users.done.${v.action}`))
      setDisabling(null)
      await refresh()
    },
    onError,
  })

  const open = (u: StaffUser | 'new') => {
    setEditing(u)
    const firstBranch = options.data?.branches[0]?.id
    form.resetFields()
    form.setFieldsValue(u === 'new'
      ? { preferredLang: 'kn', roles: firstBranch ? [{ branchId: firstBranch, role: 'CLERK' }] : [] }
      : {
        fullName: u.fullName, phone: u.phone ?? undefined, preferredLang: u.preferredLang,
        roles: u.roles.filter(r => options.data?.branches.some(b => b.id === r.branchId)).map(r => ({ branchId: r.branchId, role: r.role })),
      })
  }

  const confirm = (u: StaffUser, action: 'reset-password' | 'lock' | 'unlock' | 'enable') =>
    modal.confirm({
      title: t(`users.confirm.${action}`, { name: u.fullName }),
      content: t(`users.confirmBody.${action}`),
      okText: t(`users.action.${action}`),
      onOk: () => act.mutateAsync({ user: u, action }),
    })

  const rows = useMemo(() => (users.data ?? []).filter(u => show === 'ALL' || u.status !== 'DISABLED'), [users.data, show])
  const disabledCount = (users.data ?? []).filter(u => u.status === 'DISABLED').length
  const canHandleCash = (role: string) => {
    const p = options.data?.roles.find(r => r.code === role)?.permissions ?? (role === 'ADMIN' ? ['*'] : [])
    return p.includes('*') || p.includes('txn.post') || p.includes('txn.*')
  }
  const drawerBranches = (u: StaffUser) => u.roles
    .filter(r => canHandleCash(r.role) && !u.drawers.some(d => d.branchId === r.branchId) && options.data?.branches.some(b => b.id === r.branchId))

  const personCell = (u: StaffUser) => (
    <div>
      <strong>{u.fullName}</strong>{u.id === auth?.user.id && <Tag style={{ marginLeft: 8 }}>{t('users.you')}</Tag>}
      <div className="muted">{u.username}{u.phone ? ` · ${u.phone}` : ''}</div>
    </div>
  )
  const rolesCell = (u: StaffUser) => u.roles.length === 0 ? <span className="muted">—</span> : (
    <div className="role-list">
      {u.roles.map(r => <div key={r.branchId}><Tag color={r.role === 'ADMIN' ? 'gold' : 'blue'}>{t(`roles.${r.role}`)}</Tag>
        <span className="muted">{name(r.branchNameEn, r.branchNameKn)}</span></div>)}
    </div>
  )
  const statusCell = (u: StaffUser) => (
    <div>
      <Tag color={STATUS_COLOR[u.status]}>{t(`users.statuses.${u.status}`)}</Tag>
      {u.mustChangePassword && u.status === 'ACTIVE' && <div className="muted small">{t('users.awaitingPassword')}</div>}
      {u.statusReason && u.status !== 'ACTIVE' && <div className="muted small">{u.statusReason}</div>}
    </div>
  )
  const lastLoginCell = (u: StaffUser) => u.lastLoginAt
    ? <span className="num">{dayjs(u.lastLoginAt).format('DD MMM YYYY, h:mm A')}</span>
    : <span className="muted">{t('users.never')}</span>
  const drawerCell = (u: StaffUser) => u.drawers.length === 0 ? <span className="muted">—</span> : u.drawers.map(d => (
    <div key={d.accountNo}>
      <span className="num">{d.accountNo}</span>
      <span className={`num ${Number(d.balance) !== 0 ? '' : 'muted'}`}> · ₹{formatMoney(d.balance)}</span>
    </div>
  ))
  const actionsCell = (u: StaffUser) => {
    if (!u.manageable) return <Tooltip title={t('users.adminOnly')}><span className="muted small">{t('users.locked')}</span></Tooltip>
    const self = u.id === auth?.user.id
    const drawerOptions = drawerBranches(u)
    return (
      <Space size={4}>
        <Button size="small" onClick={() => open(u)}>{t('users.edit')}</Button>
        <Dropdown
          trigger={['click']}
          menu={{
            items: [
              !self && u.status !== 'DISABLED' && { key: 'reset', icon: <KeyOutlined />, label: t('users.action.reset-password'), onClick: () => confirm(u, 'reset-password') },
              !self && u.status === 'ACTIVE' && { key: 'lock', icon: <LockOutlined />, label: t('users.action.lock'), onClick: () => confirm(u, 'lock') },
              !self && u.status === 'LOCKED' && { key: 'unlock', icon: <UnlockOutlined />, label: t('users.action.unlock'), onClick: () => confirm(u, 'unlock') },
              ...drawerOptions.map(r => ({
                key: `drawer-${r.branchId}`, icon: <WalletOutlined />,
                label: t('users.action.drawer', { branch: name(r.branchNameEn, r.branchNameKn) }),
                onClick: () => act.mutate({ user: u, action: 'drawers', body: { branchId: r.branchId } }),
              })),
              !self && u.status !== 'DISABLED' && { type: 'divider' as const },
              !self && u.status !== 'DISABLED' && { key: 'disable', danger: true, icon: <StopOutlined />, label: t('users.action.disable'), onClick: () => { setReason(''); setDisabling(u) } },
              !self && u.status === 'DISABLED' && { key: 'enable', icon: <UnlockOutlined />, label: t('users.action.enable'), onClick: () => confirm(u, 'enable') },
            ].filter(Boolean) as never[],
          }}
        >
          <Button size="small" icon={<MoreOutlined />} aria-label={t('users.more')} />
        </Dropdown>
      </Space>
    )
  }

  return (
    <div className="page">
      <div className="page-head">
        <div>
          <h1 className="page-title">{t('users.title')}</h1>
          <p className="muted" style={{ maxWidth: '72ch', margin: 0 }}>{t('users.intro')}</p>
        </div>
        <Button type="primary" icon={<UserAddOutlined />} onClick={() => open('new')} disabled={!options.data}>{t('users.add')}</Button>
      </div>
      {users.isError && <Alert type="error" showIcon title={errorText(users.error)} />}
      <Segmented
        style={{ margin: '16px 0' }} value={show} onChange={v => setShow(v as 'ACTIVE' | 'ALL')}
        options={[{ value: 'ACTIVE', label: t('users.showCurrent') }, { value: 'ALL', label: t('users.showAll', { count: disabledCount }) }]}
      />
      {users.isLoading ? <Skeleton active /> : !screens.md ? (
        <div className="user-cards">
          {rows.map(u => (
            <Card key={u.id} size="small" className={u.status === 'DISABLED' ? 'row-muted' : ''}>
              <div className="user-card-top">{personCell(u)}{statusCell(u)}</div>
              {rolesCell(u)}
              <div className="user-card-meta">
                <div><span className="muted small">{t('users.lastLogin')}</span>{lastLoginCell(u)}</div>
                {u.drawers.length > 0 && <div><span className="muted small">{t('users.drawer')}</span>{drawerCell(u)}</div>}
              </div>
              <div className="user-card-actions">{actionsCell(u)}</div>
            </Card>
          ))}
        </div>
      ) : (
        <Card styles={{ body: { padding: 0 } }}>
          <Table<StaffUser>
            rowKey="id" dataSource={rows} pagination={false} scroll={{ x: 900 }}
            rowClassName={u => u.status === 'DISABLED' ? 'row-muted' : ''}
            columns={[
              { title: t('users.person'), render: (_, u) => personCell(u) },
              { title: t('users.roles'), render: (_, u) => rolesCell(u) },
              { title: t('users.status'), render: (_, u) => statusCell(u) },
              { title: t('users.lastLogin'), render: (_, u) => lastLoginCell(u) },
              { title: t('users.drawer'), render: (_, u) => drawerCell(u) },
              { title: '', width: 120, align: 'right', render: (_, u) => actionsCell(u) },
            ]}
          />
        </Card>
      )}

      <Drawer
        open={editing !== null} onClose={() => setEditing(null)} width={480} destroyOnHidden
        title={editing === 'new' ? t('users.add') : t('users.editTitle', { name: (editing as StaffUser | null)?.fullName })}
        footer={<Space style={{ justifyContent: 'flex-end', width: '100%' }}>
          <Button onClick={() => setEditing(null)}>{t('common.cancel')}</Button>
          <Button type="primary" loading={save.isPending} onClick={() => form.submit()}>{editing === 'new' ? t('users.create') : t('common.save')}</Button>
        </Space>}
      >
        <Form<EditFields> form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
          {editing === 'new' && (
            <Form.Item name="username" label={t('users.username')} extra={t('users.usernameHelp')}
              normalize={(v: string) => v?.toLowerCase().replace(/\s/g, '')}
              rules={[{ required: true }, { pattern: /^[a-z0-9._-]{3,60}$/, message: t('users.usernameHelp') }]}>
              <Input autoCapitalize="none" spellCheck={false} autoComplete="off" />
            </Form.Item>
          )}
          <Form.Item name="fullName" label={t('users.fullName')} rules={[{ required: true, min: 2 }]}><Input /></Form.Item>
          <Form.Item name="phone" label={t('member.fields.phone')} rules={[{ pattern: /^[6-9]\d{9}$/, message: t('users.phoneHelp') }]}>
            <Input inputMode="numeric" maxLength={10} />
          </Form.Item>
          <Form.Item name="preferredLang" label={t('users.language')}>
            <Segmented options={[{ value: 'kn', label: 'ಕನ್ನಡ' }, { value: 'en', label: 'English' }]} />
          </Form.Item>
          {editing !== 'new' && (editing as StaffUser | null)?.id === auth?.user.id ? (
            <Alert type="info" showIcon title={t('users.ownRoles')} />
          ) : (
            <>
              <div className="field-heading">{t('users.rolesAt')}</div>
              <Form.List name="roles" rules={[{ validator: (_, v) => v?.length ? Promise.resolve() : Promise.reject(new Error(t('users.needRole'))) }]}>
                {(fields, { add, remove }, { errors }) => (
                  <>
                    {fields.map(f => (
                      <Space key={f.key} align="start" style={{ display: 'flex' }}>
                        <Form.Item name={[f.name, 'branchId']} rules={[{ required: true }]} style={{ minWidth: 190 }}>
                          <Select aria-label={t('nav.branch')} options={options.data?.branches.map(b => ({ value: b.id, label: `${name(b.nameEn, b.nameKn)} (${b.code})` }))} />
                        </Form.Item>
                        <Form.Item name={[f.name, 'role']} rules={[{ required: true }]} style={{ minWidth: 150 }}>
                          <Select aria-label={t('users.role')} options={options.data?.roles.map(r => ({ value: r.code, label: t(`roles.${r.code}`) }))} />
                        </Form.Item>
                        <Button type="text" onClick={() => remove(f.name)} aria-label={t('users.removeRole')}>✕</Button>
                      </Space>
                    ))}
                    {(options.data?.branches.length ?? 0) > fields.length && (
                      <Button icon={<PlusOutlined />} onClick={() => add({ role: 'CLERK' })}>{t('users.addBranch')}</Button>
                    )}
                    <Form.ErrorList errors={errors} />
                    <div className="role-help">
                      {(['MANAGER', 'CLERK', 'CASHIER', 'AUDITOR', 'ADMIN'] as const)
                        .filter(r => options.data?.roles.some(o => o.code === r))
                        .map(r => <div key={r}><strong>{t(`roles.${r}`)}</strong> — {t(`users.roleHelp.${r}`)}</div>)}
                    </div>
                  </>
                )}
              </Form.List>
            </>
          )}
          {editing === 'new' && <p className="muted small" style={{ marginTop: 16 }}>{t('users.tempHint')}</p>}
        </Form>
      </Drawer>

      <Modal
        open={password !== null} onCancel={() => setPassword(null)} maskClosable={false}
        title={t('users.tempTitle', { name: password?.user.fullName })}
        footer={<Button type="primary" onClick={() => setPassword(null)}>{t('users.tempDone')}</Button>}
      >
        <p>{t('users.tempIntro')}</p>
        <div className="temp-password">
          <div><span className="muted">{t('users.username')}</span><strong className="num">{password?.user.username}</strong></div>
          <div><span className="muted">{t('users.tempPassword')}</span><strong className="num">{password?.temporaryPassword}</strong></div>
          <Button icon={<CopyOutlined />} onClick={async () => {
            try {
              await navigator.clipboard.writeText(`${t('users.username')}: ${password?.user.username}\n${t('users.tempPassword')}: ${password?.temporaryPassword}`)
              message.success(t('users.copied'))
            } catch { message.error(t('users.copyFailed')) }
          }}>{t('users.copy')}</Button>
        </div>
        <Alert type="warning" showIcon title={t('users.tempOnce')} style={{ marginTop: 16 }} />
      </Modal>

      <Modal
        open={disabling !== null} onCancel={() => setDisabling(null)}
        title={t('users.confirm.disable', { name: disabling?.fullName })}
        okText={t('users.action.disable')} okButtonProps={{ danger: true, disabled: reason.trim().length < 3, loading: act.isPending }}
        onOk={() => disabling && act.mutate({ user: disabling, action: 'disable', body: { reason: reason.trim() } })}
      >
        <p>{t('users.confirmBody.disable')}</p>
        {disabling?.drawers.some(d => Number(d.balance) !== 0) && (
          <Alert type="error" showIcon title={t('users.cashHeld')} style={{ marginBottom: 12 }} />
        )}
        <Input.TextArea rows={2} value={reason} onChange={e => setReason(e.target.value)} placeholder={t('users.reasonHint')} aria-label={t('closure.reason')} />
      </Modal>
    </div>
  )
}

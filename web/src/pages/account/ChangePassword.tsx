import { useMutation } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input } from 'antd'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'

interface Fields { currentPassword: string; newPassword: string; confirm: string }

/**
 * Choose a new password. Shown on its own after signing in with a temporary password (the server refuses
 * everything else until then), and from the user menu at any time.
 */
export default function ChangePassword({ forced = false }: { forced?: boolean }) {
  const { t } = useTranslation()
  const { auth, passwordChanged, signOut } = useSession()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const nav = useNavigate()
  const [form] = Form.useForm<Fields>()
  const username = auth?.user.username ?? ''

  const save = useMutation({
    mutationFn: (f: Fields) => api<void>('/auth/change-password', { body: { currentPassword: f.currentPassword, newPassword: f.newPassword } }),
    onSuccess: () => {
      message.success(t('password.changed'))
      passwordChanged()
      if (!forced) nav('/')
    },
  })

  const body = (
    <Card className="password-card">
      <h1 className="page-title" style={{ marginTop: 0 }}>{forced ? t('password.forcedTitle') : t('password.title')}</h1>
      <p className="muted">{forced ? t('password.forcedIntro', { name: auth?.user.fullName }) : t('password.intro')}</p>
      {save.error && <Alert type="error" showIcon title={errorText(save.error)} style={{ marginBottom: 16 }} />}
      <Form<Fields> form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
        <input type="text" name="username" value={username} autoComplete="username" readOnly hidden />
        <Form.Item name="currentPassword" label={forced ? t('password.temporary') : t('password.current')} rules={[{ required: true }]}>
          <Input.Password autoComplete="current-password" autoFocus />
        </Form.Item>
        <Form.Item
          name="newPassword" label={t('password.new')} extra={t('password.rules')}
          rules={[{ required: true }, {
            validator: (_, v: string) => {
              if (!v) return Promise.resolve()
              if (v.length < 8 || !/[a-z]/i.test(v) || !/\d/.test(v)) return Promise.reject(new Error(t('password.tooWeak')))
              if (username && v.toLowerCase().includes(username.toLowerCase())) return Promise.reject(new Error(t('password.hasUsername')))
              if (v === form.getFieldValue('currentPassword')) return Promise.reject(new Error(t('password.same')))
              return Promise.resolve()
            },
          }]}
        >
          <Input.Password autoComplete="new-password" />
        </Form.Item>
        <Form.Item
          name="confirm" label={t('password.confirm')} dependencies={['newPassword']}
          rules={[{ required: true }, ({ getFieldValue }) => ({
            validator: (_, v) => !v || v === getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error(t('password.mismatch'))),
          })]}
        >
          <Input.Password autoComplete="new-password" />
        </Form.Item>
        <div style={{ display: 'flex', gap: 8, justifyContent: 'space-between' }}>
          {forced
            ? <Button onClick={() => signOut('USER')}>{t('nav.signOut')}</Button>
            : <Button onClick={() => nav(-1)}>{t('common.cancel')}</Button>}
          <Button type="primary" htmlType="submit" loading={save.isPending}>{t('password.save')}</Button>
        </div>
      </Form>
    </Card>
  )

  return forced ? <div className="password-forced">{body}</div> : <div className="page">{body}</div>
}

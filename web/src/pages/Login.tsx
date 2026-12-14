import { Alert, Button, Form, Input, Segmented, Typography } from 'antd'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { api } from '../api/client'
import type { LoginResponse } from '../api/types'
import { useSession } from '../auth/session'
import { setLanguage, useErrorText } from '../i18n'

interface Fields { sangha: string; username: string; password: string }

function Pillars() {
  // Five pillars under one roof: members holding up the society together
  return (
    <svg className="login-pillars" viewBox="0 0 200 160" aria-hidden fill="none" stroke="#F4C04E" strokeWidth="6" strokeLinecap="round" strokeLinejoin="round">
      <path d="M10 52 100 8l90 44Z" />
      <path d="M28 60v76M64 60v76M100 60v76M136 60v76M172 60v76" />
      <path d="M8 148h184" />
    </svg>
  )
}

export default function Login() {
  const { t, i18n } = useTranslation()
  const { signIn } = useSession()
  const errorText = useErrorText()
  const lastSangha = localStorage.getItem('sangha.code') ?? ''

  const login = useMutation({
    mutationFn: (f: Fields) => api<LoginResponse>('/auth/login', { body: f }),
    onSuccess: (res, f) => {
      localStorage.setItem('sangha.code', f.sangha.trim().toLowerCase())
      signIn(res)
    },
  })

  return (
    <div className="login-wrap">
      <section className="login-art">
        <div style={{ fontSize: 15, opacity: 0.8 }}>{t('app.name')}</div>
        <div>
          <h1>{i18n.language === 'kn' ? 'ಸದಸ್ಯರ ಹಣ, ಸದಸ್ಯರ ಲೆಕ್ಕ.' : 'Members’ money, kept straight.'}</h1>
          <p>{i18n.language === 'kn'
            ? 'ಪ್ರತಿ ಜಮಾ, ಪ್ರತಿ ಸಾಲ, ಪ್ರತಿ ರೂಪಾಯಿ ತಾಳೆಯಾಗುವ ಲೆಕ್ಕ ಪುಸ್ತಕ. ಕನ್ನಡ ಮತ್ತು ಇಂಗ್ಲಿಷ್‌ನಲ್ಲಿ.'
            : 'Every deposit, every loan, every rupee in a ledger that balances, in Kannada and English.'}</p>
        </div>
        <Pillars />
      </section>
      <section className="login-form">
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 28 }}>
          <Typography.Title level={2} style={{ margin: 0 }}>{t('login.title')}</Typography.Title>
          <Segmented
            aria-label={t('lang.switch')}
            value={i18n.language}
            onChange={v => setLanguage(v as 'kn' | 'en')}
            options={[{ value: 'kn', label: 'ಕನ್ನಡ' }, { value: 'en', label: 'English' }]}
          />
        </div>
        {login.error && <Alert type="error" showIcon title={errorText(login.error)} style={{ marginBottom: 20 }} />}
        <Form<Fields> layout="vertical" requiredMark={false} initialValues={{ sangha: lastSangha }} onFinish={f => login.mutate(f)} size="large">
          <Form.Item name="sangha" label={t('login.sangha')} extra={t('login.sanghaHelp')} rules={[{ required: true }]}>
            <Input autoComplete="organization" autoCapitalize="none" spellCheck={false} />
          </Form.Item>
          <Form.Item name="username" label={t('login.username')} rules={[{ required: true }]}>
            <Input autoComplete="username" autoCapitalize="none" autoFocus={!!lastSangha} spellCheck={false} />
          </Form.Item>
          <Form.Item name="password" label={t('login.password')} rules={[{ required: true }]}>
            <Input.Password autoComplete="current-password" />
          </Form.Item>
          <Button type="primary" htmlType="submit" block loading={login.isPending}>{t('login.submit')}</Button>
        </Form>
      </section>
    </div>
  )
}

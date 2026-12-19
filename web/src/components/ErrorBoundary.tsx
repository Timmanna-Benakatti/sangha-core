import { Button, Result } from 'antd'
import { Component, type ErrorInfo, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { reportClientError } from '../api/client'

/** Shown in place of a screen that crashed, instead of a blank page; the reference finds it in the logs. */
function CrashScreen({ reference, onReload }: { reference: string | null | undefined; onReload: () => void }) {
  const { t } = useTranslation()
  return (
    <Result status="warning" title={t('crash.title')}
      subTitle={<>{t('crash.text')} <strong className="num">{reference ?? '…'}</strong></>}
      extra={[
        <Button key="reload" type="primary" onClick={onReload}>{t('crash.reload')}</Button>,
        <Button key="home" onClick={() => { location.href = '/' }}>{t('crash.home')}</Button>,
      ]} />
  )
}

/**
 * Catches a crash in any screen below it, reports it to the server with the component stack, and shows the
 * crash screen. `resetKey` (the address) clears it when the user goes to another screen.
 */
export class ErrorBoundary extends Component<{ children: ReactNode; resetKey?: string }, { failed: boolean; reference?: string | null; key?: string }> {
  state: { failed: boolean; reference?: string | null; key?: string } = { failed: false }

  static getDerivedStateFromError() { return { failed: true, reference: undefined } }

  static getDerivedStateFromProps(props: { resetKey?: string }, state: { failed: boolean; key?: string }) {
    if (props.resetKey !== state.key) return { failed: false, reference: undefined, key: props.resetKey }
    return null
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    void reportClientError({ kind: 'crash', message: error.message, stack: error.stack, component: info.componentStack ?? undefined })
      .then(ref => this.setState({ reference: ref ?? null }))
  }

  render() {
    if (!this.state.failed) return this.props.children
    return <CrashScreen reference={this.state.reference === null ? undefined : this.state.reference} onReload={() => location.reload()} />
  }
}

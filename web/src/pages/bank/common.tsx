import { Alert, Button } from 'antd'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { useSession } from '../../auth/session'
import { useBankSummary } from './money'

/** Says plainly when nothing real moves (simulation) or when the connection is off. */
export function BankModeBanner() {
  const { t } = useTranslation()
  const nav = useNavigate()
  const { can } = useSession()
  const s = useBankSummary().data
  if (!s) return null
  if (s.mode === 'OFF')
    return <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('bank.off')}
      action={can('settings.edit') && <Button size="small" onClick={() => nav('/settings/bank')}>{t('bank.openSettings')}</Button>} />
  if (s.mode === 'SIMULATE')
    return <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('bank.simulating', { bank: s.provider })} />
  return null
}

import { Badge, Space } from 'antd'
import { useTranslation } from 'react-i18next'
import { SectionTabs } from '../../components/SectionTabs'
import { useFdAlerts } from './alerts'

/** The FD section's screens, as tabs at the top of each of them. */
export function FdSectionTabs() {
  const { t } = useTranslation()
  const soon = useFdAlerts()
  return <SectionTabs items={[
    { path: '/fd', label: t('nav.fdMenu.active') },
    { path: '/fd/near-maturity', label: <Space size={6}>{t('nav.fdMenu.soon')}{(soon.data ?? 0) > 0 && <Badge count={soon.data} size="small" color="#F4C04E" style={{ color: '#18211F' }} />}</Space> },
    { path: '/fd/payouts', label: t('nav.fdMenu.payouts') },
    { path: '/fd/payout-log', label: t('nav.fdMenu.log') },
    { path: '/fd/matured', label: t('nav.fdMenu.matured') },
    { path: '/fd/premature', label: t('nav.fdMenu.premature') },
  ]} />
}

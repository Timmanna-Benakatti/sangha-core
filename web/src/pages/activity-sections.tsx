import { useTranslation } from 'react-i18next'
import { SectionTabs } from '../components/SectionTabs'

/** The activity log's two screens, as tabs at the top of each. */
export function ActivitySectionTabs() {
  const { t } = useTranslation()
  return <SectionTabs items={[
    { path: '/activity', label: t('nav.activityMenu.txns') },
    { path: '/activity/logins', label: t('nav.activityMenu.logins') },
  ]} />
}

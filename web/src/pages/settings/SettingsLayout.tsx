import { useTranslation } from 'react-i18next'
import { SectionFrame, SectionHome } from '../../components/SectionFrame'
import { useSettingsMenu } from './menu'

/** Every settings page in one steady frame. */
export default function SettingsLayout() {
  const { t } = useTranslation()
  return <SectionFrame home="/settings" allLabel={t('set.all')} pickLabel={t('set.goTo')} narrowList groups={useSettingsMenu()} />
}

/** /settings: every setting with what it is for. */
export function SettingsHome() {
  const { t } = useTranslation()
  return <SectionHome title={t('set.title')} groups={useSettingsMenu()} />
}

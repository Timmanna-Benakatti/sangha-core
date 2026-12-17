import { useTranslation } from 'react-i18next'
import { SectionFrame } from '../../components/SectionFrame'
import { useReportsMenu } from './menu'

/** Every report in the same steady frame as settings; the list gives way to a picker where wide tables need the room. */
export default function ReportsLayout() {
  const { t } = useTranslation()
  return <SectionFrame home="/reports" allLabel={t('rep.all')} pickLabel={t('rep.goTo')} groups={useReportsMenu()} narrowList />
}

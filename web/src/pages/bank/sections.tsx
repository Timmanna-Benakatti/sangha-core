import { useTranslation } from 'react-i18next'
import { SectionTabs } from '../../components/SectionTabs'

/** The bank section's screens, as tabs at the top of each of them. */
export function BankSectionTabs() {
  const { t } = useTranslation()
  return <SectionTabs items={[
    { path: '/bank', label: t('bank.tabs.out') },
    { path: '/bank/in', label: t('bank.tabs.in') },
    { path: '/bank/statement', label: t('bank.tabs.statement') },
  ]} />
}

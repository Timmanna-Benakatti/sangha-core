import { useTranslation } from 'react-i18next'
import { useSession } from '../../auth/session'
import { SectionTabs } from '../../components/SectionTabs'

/** The pigmy section's screens, as tabs at the top of each of them. */
export function PigmySectionTabs() {
  const { t } = useTranslation()
  const { can } = useSession()
  return <SectionTabs items={[
    { path: '/pigmy', label: t('nav.pgMenu.accounts') },
    ...(can('txn.post') ? [{ path: '/pigmy/sheet', label: t('nav.pgMenu.sheet') }] : []),
    { path: '/pigmy/agents', label: t('nav.pgMenu.agents') },
  ]} />
}

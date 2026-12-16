import { Tabs } from 'antd'
import { useTranslation } from 'react-i18next'
import { useLocation, useNavigate } from 'react-router-dom'
import { useSession } from '../../auth/session'

/** Tabs across the settings pages. */
export function SettingsNav() {
  const { t } = useTranslation()
  const nav = useNavigate()
  const { pathname } = useLocation()
  const { branch } = useSession()
  return (
    <Tabs
      className="no-print settings-nav"
      activeKey={pathname}
      onChange={k => nav(k)}
      items={[
        { key: '/settings/profile', label: t('profile.title') },
        { key: '/settings/admission-charges', label: t('charges.settingsTitle') },
        { key: '/settings/savings-interest', label: t('sbi.s.tab') },
        { key: '/settings/fd-schemes', label: t('fd.schemes') },
        { key: '/settings/rd-schemes', label: t('rd.s.tab') },
        { key: '/settings/pigmy-schemes', label: t('pg.s.tab') },
        { key: '/settings/loan-schemes', label: t('ln.s.tab') },
        { key: '/settings/gold', label: t('gold.s.tab') },
        { key: '/settings/deposit-loans', label: t('dl.s.tab') },
        { key: '/settings/sms', label: t('sms.tab') },
        { key: '/settings/opening', label: t('opening.tab') },
        ...(branch?.role === 'ADMIN' ? [{ key: '/settings/backups', label: t('bk.tab') }] : []),
      ]}
    />
  )
}

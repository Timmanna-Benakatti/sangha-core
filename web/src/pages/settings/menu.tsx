import { AlertOutlined, BankOutlined, CloudDownloadOutlined, FieldTimeOutlined, FileDoneOutlined, GoldOutlined, IdcardOutlined,
  MessageOutlined, PercentageOutlined, ProfileOutlined, SafetyCertificateOutlined, ScheduleOutlined, SolutionOutlined, WalletOutlined } from '@ant-design/icons'
import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useSession } from '../../auth/session'

import type { FrameGroup, FrameItem } from '../../components/SectionFrame'

/** Every settings page, grouped as staff think of them; only the ones this person may open. */
export function useSettingsMenu(): FrameGroup[] {
  const { t } = useTranslation()
  const { can, branch } = useSession()
  const item = (path: string, icon: ReactNode, key: string, title: string, show = true): FrameItem | null =>
    show ? { path, icon, title, text: t(`set.text.${key}`) } : null
  const groups: { key: string; items: (FrameItem | null)[] }[] = [
    { key: 'sangha', items: [
      item('/settings/profile', <BankOutlined />, 'profile', t('profile.title'), can('settings.edit')),
      item('/settings/admission-charges', <SolutionOutlined />, 'charges', t('charges.settingsTitle'), can('member.view')),
      item('/settings/users', <IdcardOutlined />, 'users', t('nav.users'), can('user.manage')),
      item('/settings/sms', <MessageOutlined />, 'sms', t('sms.tab'), can('settings.edit')),
    ] },
    { key: 'deposits', items: [
      item('/settings/savings-interest', <PercentageOutlined />, 'sb', t('sbi.s.tab'), can('settings.edit')),
      item('/settings/fd-schemes', <SafetyCertificateOutlined />, 'fd', t('fd.schemes'), can('settings.edit')),
      item('/settings/rd-schemes', <ScheduleOutlined />, 'rd', t('rd.s.tab'), can('settings.edit')),
      item('/settings/pigmy-schemes', <FieldTimeOutlined />, 'pg', t('pg.s.tab'), can('settings.edit')),
    ] },
    { key: 'loans', items: [
      item('/settings/loan-schemes', <ProfileOutlined />, 'ln', t('ln.s.tab'), can('settings.edit')),
      item('/settings/gold', <GoldOutlined />, 'gold', t('gold.s.tab'), can('member.view')),
      item('/settings/deposit-loans', <WalletOutlined />, 'dl', t('dl.s.tab'), can('settings.edit')),
    ] },
    { key: 'setup', items: [
      item('/settings/opening', <FileDoneOutlined />, 'opening', t('opening.tab'), can('settings.edit')),
      item('/settings/backups', <CloudDownloadOutlined />, 'backups', t('bk.tab'), branch?.role === 'ADMIN'),
      item('/settings/bank', <BankOutlined />, 'bankConn', t('bank.set.title'), can('settings.edit')),
      item('/settings/system-log', <AlertOutlined />, 'systemLog', t('syslog.title'), can('settings.edit')),
    ] },
  ]
  return groups
    .map(g => ({ key: g.key, title: t(`set.group.${g.key}`), items: g.items.filter((i): i is FrameItem => i !== null) }))
    .filter(g => g.items.length > 0)
}


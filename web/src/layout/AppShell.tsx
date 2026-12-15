import {
  AuditOutlined, BankOutlined, BookOutlined, CheckSquareOutlined, HomeOutlined, LogoutOutlined,
  SwapOutlined, TeamOutlined, UserAddOutlined, SettingOutlined, HistoryOutlined,
} from '@ant-design/icons'
import { Badge, Button, Grid, Layout, Menu, Segmented, Select, Space, Tooltip } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'
import { useApprovals, useBranchSession } from '../api/queries'
import { useSession } from '../auth/session'
import { setLanguage, useLocalName } from '../i18n'

const { Sider, Header, Content } = Layout

export function DayStrip() {
  const { t } = useTranslation()
  const { data } = useBranchSession()
  const day = data?.day
  if (!day) return <span className="day-strip closed"><span className="day-dot" />{t('day.none')}</span>
  const date = dayjs(day.businessDate).format('DD MMM YYYY')
  return (
    <span className={`day-strip ${day.state === 'OPEN' ? 'open' : 'closed'}`} role="status">
      <span className="day-dot" aria-hidden />
      <span>{day.state === 'OPEN' ? t('day.open') : t('day.closed')}</span>
      <strong className="num">{date}</strong>
    </span>
  )
}

export default function AppShell() {
  const { t, i18n } = useTranslation()
  const name = useLocalName()
  const { auth, branch, selectBranch, signOut, can } = useSession()
  const approvals = useApprovals()
  const nav = useNavigate()
  const location = useLocation()
  const screens = Grid.useBreakpoint()

  const pendingCount = approvals.data?.length ?? 0
  const items = [
    { key: '/', icon: <HomeOutlined />, label: t('nav.today') },
    can('txn.post') && { key: '/counter', icon: <SwapOutlined />, label: t('nav.counter') },
    can('member.view') && { key: '/members', icon: <TeamOutlined />, label: t('nav.members') },
    can('member.create') && { key: '/members/new', icon: <UserAddOutlined />, label: t('nav.admit') },
    can('txn.post') && {
      key: '/approvals', icon: <CheckSquareOutlined />,
      label: <Space>{t('nav.approvals')}<Badge count={pendingCount} size="small" color="#F4C04E" style={{ color: '#18211F' }} /></Space>,
    },
    can('report.view') && { key: '/reports/trial-balance', icon: <AuditOutlined />, label: t('nav.trialBalance') },
    can('report.view') && { key: '/reports/day-book', icon: <BookOutlined />, label: t('nav.dayBook') },
    can('audit.view') && { key: '/activity', icon: <HistoryOutlined />, label: t('nav.activity') },
    can('settings.edit') && { key: '/settings/admission-charges', icon: <SettingOutlined />, label: t('nav.settings') },
  ].filter(Boolean) as { key: string; icon: React.ReactNode; label: React.ReactNode }[]

  // Receipts are opened from a member's passbook, so keep Members highlighted there
  const path = location.pathname.startsWith('/vouchers') ? '/members' : location.pathname
  const selected = items
    .map(i => i.key)
    .filter(k => k === '/' ? path === '/' : path.startsWith(k))
    .sort((a, b) => b.length - a.length)[0] ?? '/'

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Sider width={236} breakpoint="lg" collapsedWidth={screens.xs ? 0 : 72}>
        <div className="brand">
          <div className="brand-name">{name(auth?.sangha.nameEn, auth?.sangha.nameKn)}</div>
          <div className="brand-sub">{t('app.tagline')}</div>
        </div>
        <Menu theme="dark" mode="inline" selectedKeys={[selected]} items={items} onClick={e => nav(e.key)} />
      </Sider>
      <Layout>
        <Header style={{ display: 'flex', alignItems: 'center', gap: 16, borderBottom: '1px solid #D7DDD6' }}>
          <DayStrip />
          <div style={{ flex: 1 }} />
          {auth && auth.branches.length > 1 ? (
            <Select
              aria-label={t('nav.branch')}
              value={branch?.id}
              onChange={selectBranch}
              suffixIcon={<BankOutlined />}
              style={{ minWidth: 200 }}
              options={auth.branches.map(b => ({ value: b.id, label: `${name(b.nameEn, b.nameKn)} (${b.code})` }))}
            />
          ) : (
            <span className="muted header-wide"><BankOutlined /> {name(branch?.nameEn, branch?.nameKn)}</span>
          )}
          <Segmented
            aria-label={t('lang.switch')}
            value={i18n.language}
            onChange={v => setLanguage(v as 'kn' | 'en')}
            options={[{ value: 'kn', label: 'ಕ' }, { value: 'en', label: 'En' }]}
          />
          <span className="muted header-wide" style={{ whiteSpace: 'nowrap' }}>{auth?.user.fullName}</span>
          <Tooltip title={t('nav.signOut')}>
            <Button type="text" icon={<LogoutOutlined />} onClick={signOut} aria-label={t('nav.signOut')} />
          </Tooltip>
        </Header>
        <Content>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  )
}

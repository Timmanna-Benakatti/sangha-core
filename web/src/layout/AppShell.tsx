import {
  AuditOutlined, BankOutlined, BookOutlined, CheckSquareOutlined, HomeOutlined, LogoutOutlined,
  SwapOutlined, TeamOutlined, UserAddOutlined, SettingOutlined, HistoryOutlined, IdcardOutlined, KeyOutlined, GlobalOutlined, FileTextOutlined, PartitionOutlined, SafetyCertificateOutlined, UserOutlined, DownOutlined,
} from '@ant-design/icons'
import { App, Badge, Button, Dropdown, Grid, Layout, Menu, Segmented, Select, Space } from 'antd'
import { useCallback, useEffect, useRef } from 'react'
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
      <span className="day-word">{day.state === 'OPEN' ? t('day.open') : t('day.closed')}</span>
      <strong className="num">{date}</strong>
    </span>
  )
}

// A counter PC is often left signed in; sign out after this long without a key press, click or touch
const IDLE_MINUTES = 20

function useIdleSignOut(signOut: () => void, notice: () => void) {
  const last = useRef(0)
  useEffect(() => {
    last.current = Date.now()
    const touch = () => { last.current = Date.now() }
    const events = ['keydown', 'pointerdown', 'wheel', 'touchstart'] as const
    events.forEach(e => window.addEventListener(e, touch, { passive: true }))
    const timer = window.setInterval(() => {
      if (Date.now() - last.current > IDLE_MINUTES * 60_000) { notice(); signOut() }
    }, 30_000)
    return () => { events.forEach(e => window.removeEventListener(e, touch)); window.clearInterval(timer) }
  }, [signOut, notice])
}

export default function AppShell() {
  const { t, i18n } = useTranslation()
  const name = useLocalName()
  const { auth, branch, selectBranch, signOut, can } = useSession()
  const approvals = useApprovals()
  const nav = useNavigate()
  const location = useLocation()
  const screens = Grid.useBreakpoint()
  const { modal } = App.useApp()
  const idleNotice = useCallback(
    () => { modal.info({ title: t('nav.idleTitle'), content: t('nav.idleBody', { minutes: IDLE_MINUTES }) }) }, [modal, t])
  useIdleSignOut(signOut, idleNotice)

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
    can('member.view') && { key: '/fd', icon: <SafetyCertificateOutlined />, label: t('nav.fd') },
    can('txn.post') && { key: '/books/new', icon: <FileTextOutlined />, label: t('nav.vouchers') },
    can('report.view') && { key: '/books/heads', icon: <PartitionOutlined />, label: t('nav.heads') },
    can('report.view') && { key: '/reports/trial-balance', icon: <AuditOutlined />, label: t('nav.trialBalance') },
    can('report.view') && { key: '/reports/day-book', icon: <BookOutlined />, label: t('nav.dayBook') },
    can('audit.view') && { key: '/activity', icon: <HistoryOutlined />, label: t('nav.activity') },
    can('user.manage') && { key: '/settings/users', icon: <IdcardOutlined />, label: t('nav.users') },
    can('settings.edit') && { key: '/settings', icon: <SettingOutlined />, label: t('nav.settings') },
  ].filter(Boolean) as { key: string; icon: React.ReactNode; label: React.ReactNode }[]

  // Receipts are opened from a member's passbook, so keep Members highlighted there
  const path = location.pathname.startsWith('/vouchers') ? '/members'
    : location.pathname.startsWith('/books/ledger') || location.pathname.startsWith('/books/vouchers') ? '/books/heads' : location.pathname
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
        <Header style={{ display: 'flex', alignItems: 'center', gap: screens.sm ? 16 : 6, borderBottom: '1px solid #D7DDD6' }}>
          <DayStrip />
          <div style={{ flex: 1 }} />
          {auth && auth.branches.length > 1 ? (
            <Select
              aria-label={t('nav.branch')}
              value={branch?.id}
              onChange={selectBranch}
              suffixIcon={<BankOutlined />}
              style={screens.md ? { minWidth: 200 } : { width: 96 }}
              options={auth.branches.map(b => ({ value: b.id, label: `${name(b.nameEn, b.nameKn)} (${b.code})` }))}
            />
          ) : (
            <span className="muted header-wide"><BankOutlined /> {name(branch?.nameEn, branch?.nameKn)}</span>
          )}
          {screens.sm && <Segmented
            aria-label={t('lang.switch')}
            value={i18n.language}
            onChange={v => setLanguage(v as 'kn' | 'en')}
            options={[{ value: 'kn', label: 'ಕ' }, { value: 'en', label: 'En' }]}
          />}
          <Dropdown
            trigger={['click']}
            menu={{
              items: [
                { key: 'who', disabled: true, label: <div className="user-menu-who"><strong>{auth?.user.fullName}</strong><div className="muted">{auth?.user.username} · {branch ? t(`roles.${branch.role}`) : ''}</div></div> },
                { type: 'divider' },
                ...(screens.sm ? [] : [{
                  key: 'lang', icon: <GlobalOutlined />, label: i18n.language === 'kn' ? 'English' : 'ಕನ್ನಡ',
                  onClick: () => setLanguage(i18n.language === 'kn' ? 'en' : 'kn'),
                }]),
                { key: 'password', icon: <KeyOutlined />, label: t('nav.changePassword'), onClick: () => nav('/account/password') },
                { key: 'out', icon: <LogoutOutlined />, label: t('nav.signOut'), onClick: signOut },
              ],
            }}
          >
            <Button type="text" icon={<UserOutlined />} aria-label={t('nav.account')}>
              <span className="header-wide">{auth?.user.fullName}</span><DownOutlined style={{ fontSize: 10 }} />
            </Button>
          </Dropdown>
        </Header>
        <Content>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  )
}

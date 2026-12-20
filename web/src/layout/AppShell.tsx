import {
  WalletOutlined, PercentageOutlined, CalendarOutlined, SolutionOutlined,
  AuditOutlined, BankOutlined, CheckSquareOutlined, HomeOutlined, LogoutOutlined,
  SwapOutlined, TeamOutlined, UserAddOutlined, SettingOutlined, HistoryOutlined, IdcardOutlined, KeyOutlined, GlobalOutlined, FileTextOutlined, PartitionOutlined, SafetyCertificateOutlined, UserOutlined, DownOutlined, GoldOutlined, SearchOutlined, FieldTimeOutlined, CreditCardOutlined } from '@ant-design/icons'
import { App, Badge, Button, Dropdown, Grid, Layout, Menu, Segmented, Select, Space, type GetRef, type MenuProps, type SelectProps } from 'antd'
import { useCallback, useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'
import { api } from '../api/client'
import { ErrorBoundary } from '../components/ErrorBoundary'
import { MemberHitLine } from '../components/MemberSearch'
import { MEMBER_SEARCH_MIN, useMemberSearch } from '../lib/memberSearch'
import { useApprovals, useBranchSession } from '../api/queries'
import type { CashPosition } from '../api/types'
import { useSession } from '../auth/session'
import { setLanguage, useLocalName } from '../i18n'
import { useFdAlerts } from '../pages/fd/alerts'
import { useReportsMenu } from '../pages/reports/menu'
import { Letterhead } from '../components/Letterhead'

const { Sider, Header, Content } = Layout
type MenuItem = { key: string; type?: 'group'; icon?: React.ReactNode; label: React.ReactNode; children?: MenuItem[] }

/** Every screen the menu leads to, with the section it sits in. */
function leaves(items: MenuItem[], parent?: MenuItem): { item: MenuItem; parent?: MenuItem }[] {
  return items.flatMap(i => i.children ? leaves(i.children, i.type === 'group' ? parent : i) : [{ item: i, parent }])
}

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

function useIdleSignOut(signOut: (reason: 'IDLE') => void, notice: () => void) {
  const last = useRef(0)
  useEffect(() => {
    last.current = Date.now()
    const touch = () => { last.current = Date.now() }
    const events = ['keydown', 'pointerdown', 'wheel', 'touchstart'] as const
    events.forEach(e => window.addEventListener(e, touch, { passive: true }))
    const timer = window.setInterval(() => {
      if (Date.now() - last.current > IDLE_MINUTES * 60_000) { notice(); signOut('IDLE') }
    }, 30_000)
    return () => { events.forEach(e => window.removeEventListener(e, touch)); window.clearInterval(timer) }
  }, [signOut, notice])
}

export default function AppShell() {
  const { t, i18n } = useTranslation()
  const name = useLocalName()
  const { auth, branch, selectBranch, signOut, can } = useSession()
  const approvals = useApprovals()
  // FDs that mature within a week, or have matured and wait to be paid, show as a count on "Near maturity"
  // Counts waiting for the manager, and drawers still holding cash, shown on the Cash menu
  const cashAlerts = useQuery({
    queryKey: ['cash', 'position', branch?.id],
    queryFn: () => api<CashPosition>('/cash/position'),
    enabled: !!branch && can('txn.post'), refetchInterval: 60_000, staleTime: 30_000,
    select: p => p.canManage ? p.drawers.filter(d => d.waiting).length : 0,
  })
  const fdAlerts = useFdAlerts()
  const bank = useQuery({
    queryKey: ['bank', 'summary', branch?.id], queryFn: () => api<{ mode: string; toApprove: number; unmatched: number }>('/bank/summary'),
    enabled: !!branch && can('member.view'), staleTime: 60_000,
  })
  const bankCount = (can('txn.approve') ? bank.data?.toApprove ?? 0 : 0) + (bank.data?.unmatched ?? 0)
  const chequesOpen = useQuery({
    queryKey: ['cheques', 'count', branch?.id],
    queryFn: async () => { const l = await api<{ inHand: number; atBank: number }>('/cheques?status=OPEN'); return l.inHand + l.atBank },
    enabled: !!branch && can('member.view'), staleTime: 60_000,
  })
  const reportsMenu = useReportsMenu()
  const nav = useNavigate()
  const location = useLocation()
  // A new screen starts at its top, wherever the last one was scrolled to
  useEffect(() => { window.scrollTo({ top: 0, left: 0 }) }, [location.pathname])
  const screens = Grid.useBreakpoint()
  const { modal } = App.useApp()
  const idleNotice = useCallback(
    () => { modal.info({ title: t('nav.idleTitle'), content: t('nav.idleBody', { minutes: IDLE_MINUTES }) }) }, [modal, t])
  useIdleSignOut(signOut, idleNotice)

  const pendingCount = approvals.data?.length ?? 0
  const groups = [
    { key: 'g-daily', type: 'group' as const, label: t('nav.groups.daily'), children: [
      can('pigmy.collect') && { key: '/pigmy/my', icon: <FieldTimeOutlined />, label: t('nav.pgMy') },
      { key: '/', icon: <HomeOutlined />, label: t('nav.today') },
      can('txn.post') && { key: '/counter', icon: <SwapOutlined />, label: t('nav.counter') },
      can('txn.post') && {
        key: '/cash', icon: <WalletOutlined />,
        label: <Space>{t('nav.cash')}{(cashAlerts.data ?? 0) > 0 && <Badge count={cashAlerts.data} size="small" color="#F4C04E" style={{ color: '#18211F' }} />}</Space>,
      },
      can('member.view') && bank.data && bank.data.mode !== 'OFF' && {
        key: '/bank', icon: <BankOutlined />,
        label: <Space>{t('nav.bank')}{bankCount > 0 && <Badge count={bankCount} size="small" color="#F4C04E" style={{ color: '#18211F' }} />}</Space>,
      },
      can('member.view') && {
        key: '/cheques', icon: <CreditCardOutlined />,
        label: <Space>{t('nav.cheques')}{(chequesOpen.data ?? 0) > 0 && <Badge count={chequesOpen.data} size="small" color="#F4C04E" style={{ color: '#18211F' }} />}</Space>,
      },
      can('txn.post') && {
        key: '/approvals', icon: <CheckSquareOutlined />,
        label: <Space>{t('nav.approvals')}<Badge count={pendingCount} size="small" color="#F4C04E" style={{ color: '#18211F' }} /></Space>,
      },
    ] },
    { key: 'g-members', type: 'group' as const, label: t('nav.groups.members'), children: [
      can('member.view') && { key: '/members', icon: <TeamOutlined />, label: t('nav.members') },
      can('member.create') && { key: '/members/new', icon: <UserAddOutlined />, label: t('nav.admit') },
    ] },
    { key: 'g-deposits', type: 'group' as const, label: t('nav.groups.deposits'), children: [
      can('member.view') && {
        key: '/fd', icon: <SafetyCertificateOutlined />,
        label: <Space>{t('nav.fd')}{(fdAlerts.data ?? 0) > 0 && <Badge count={fdAlerts.data} size="small" color="#F4C04E" style={{ color: '#18211F' }} />}</Space>,
      },
      can('member.view') && { key: '/rd', icon: <CalendarOutlined />, label: t('nav.rd') },
      can('member.view') && { key: '/pigmy', icon: <FieldTimeOutlined />, label: t('nav.pg') },
      can('txn.approve') && { key: '/savings/interest', icon: <PercentageOutlined />, label: t('nav.sbInterest') },
    ] },
    { key: 'g-loans', type: 'group' as const, label: t('nav.groups.loans'), children: [
      can('member.view') && { key: '/loans', icon: <SolutionOutlined />, label: t('nav.ln') },
      can('member.view') && { key: '/gold', icon: <GoldOutlined />, label: t('nav.gold') },
      can('member.view') && { key: '/dl', icon: <BankOutlined />, label: t('nav.dl') },
    ] },
    { key: 'g-accounts', type: 'group' as const, label: t('nav.groups.accounts'), children: [
      can('txn.post') && { key: '/books/new', icon: <FileTextOutlined />, label: t('nav.vouchers') },
      can('report.view') && { key: '/books/heads', icon: <PartitionOutlined />, label: t('nav.heads') },
      can('report.view') && { key: '/reports', icon: <AuditOutlined />, label: t('nav.reports') },
    ] },
    { key: 'g-admin', type: 'group' as const, label: t('nav.groups.admin'), children: [
      can('audit.view') && { key: '/activity', icon: <HistoryOutlined />, label: t('nav.activity') },
      can('user.manage') && { key: '/settings/users', icon: <IdcardOutlined />, label: t('nav.users') },
      can('settings.edit') && { key: '/settings', icon: <SettingOutlined />, label: t('nav.settings') },
    ] },
  ]
  const items = groups.map(g => ({ ...g, children: (g.children as (MenuItem | false | undefined)[]).filter(Boolean) as MenuItem[] }))
    .filter(g => g.children.length > 0) as MenuItem[]

  // Receipts are opened from a member's passbook, so keep Members highlighted there
  const path = location.pathname.startsWith('/vouchers') ? '/members'
    : location.pathname.startsWith('/books/ledger') || location.pathname.startsWith('/books/vouchers') ? '/books/heads' : location.pathname
  const destinations = leaves(items)
  // Screens reached through a section's tabs, so "Go to" still finds them by name
  const sub = (parentLabel: string, list: (false | undefined | { key: string; label: string })[]) =>
    (list.filter(Boolean) as { key: string; label: string }[]).map(i => ({ item: i as MenuItem, parent: { key: parentLabel, label: parentLabel } as MenuItem }))
  const shortcuts = can('member.view') ? [
    ...sub(t('nav.fd'), [can('txn.post') && { key: '/fd/new', label: t('nav.fdMenu.new') }, { key: '/fd/near-maturity', label: t('nav.fdMenu.soon') },
      { key: '/fd/payouts', label: t('nav.fdMenu.payouts') }, { key: '/fd/payout-log', label: t('nav.fdMenu.log') },
      { key: '/fd/matured', label: t('nav.fdMenu.matured') }, { key: '/fd/premature', label: t('nav.fdMenu.premature') }]),
    ...sub(t('nav.rd'), [can('txn.post') && { key: '/rd/new', label: t('nav.rdMenu.new') }, { key: '/rd/due', label: t('nav.rdMenu.due') },
      { key: '/rd/stopped', label: t('nav.rdMenu.stopped') }, { key: '/rd/matured', label: t('nav.rdMenu.matured') }, { key: '/rd/closed', label: t('nav.rdMenu.closed') }]),
    ...sub(t('nav.pg'), [can('account.open') && { key: '/pigmy/new', label: t('nav.pgMenu.new') }, can('txn.post') && { key: '/pigmy/sheet', label: t('nav.pgMenu.sheet') },
      { key: '/pigmy/agents', label: t('nav.pgMenu.agents') }]),
    ...sub(t('nav.ln'), [can('txn.post') && { key: '/loans/new', label: t('nav.lnMenu.new') }, { key: '/loans/pending', label: t('nav.lnMenu.pending') },
      { key: '/loans/overdue', label: t('nav.lnMenu.overdue') }, { key: '/loans/npa', label: t('nav.lnMenu.npa') }, { key: '/loans/closed', label: t('nav.lnMenu.closed') }]),
    ...sub(t('nav.gold'), [can('txn.post') && { key: '/gold/new', label: t('nav.goldMenu.new') }, { key: '/gold/pending', label: t('nav.goldMenu.pending') },
      { key: '/gold/overdue', label: t('nav.goldMenu.overdue') }, { key: '/gold/closed', label: t('nav.goldMenu.closed') }, { key: '/settings/gold', label: t('nav.goldMenu.rate') }]),
    ...sub(t('nav.dl'), [{ key: '/dl/overdue', label: t('nav.dlMenu.overdue') }, { key: '/dl/closed', label: t('nav.dlMenu.closed') }]),
  ] : []
  if (can('report.view')) shortcuts.push(...sub(t('nav.reports'), reportsMenu.flatMap(g => g.items).map(i => ({ key: i.path, label: i.title }))))
  if (can('audit.view')) shortcuts.push(...sub(t('nav.activity'), [{ key: '/activity/logins', label: t('nav.activityMenu.logins') }]))
  const selected = destinations.map(d => d.item.key)
    .filter(k => k === '/' ? path === '/' : path.startsWith(k))
    .sort((a, b) => b.length - a.length)[0] ?? '/'

  return (
    <Layout style={{ minHeight: '100%' }}>
      <Sider width={236} breakpoint="xl" collapsedWidth={screens.xs ? 0 : 72} className="app-sider">
        <div className="brand">
          <div className="brand-mark" aria-hidden="true">{firstLetter(name(auth?.sangha.nameEn, auth?.sangha.nameKn))}</div>
          <div className="brand-name">{name(auth?.sangha.nameEn, auth?.sangha.nameKn)}</div>
          <div className="brand-sub">{t('app.tagline')}</div>
        </div>
        <GoTo destinations={[...destinations, ...shortcuts]} onGo={k => nav(k)} />
        <Menu theme="dark" mode="inline" selectedKeys={[selected]} items={items as MenuProps['items']} onClick={e => nav(e.key)} />
      </Sider>
      <Layout>
        <Header className="app-header" style={{ display: 'flex', alignItems: 'center', gap: screens.sm ? 16 : 6, borderBottom: '1px solid #D7DDD6' }}>
          <DayStrip />
          <div style={{ flex: 1 }} />
          {!screens.xl && screens.md && (
            <div className="header-goto"><GoTo destinations={[...destinations, ...shortcuts]} onGo={k => nav(k)} /></div>
          )}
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
                { key: 'out', icon: <LogoutOutlined />, label: t('nav.signOut'), onClick: () => signOut('USER') },
              ],
            }}
          >
            <Button type="text" icon={<UserOutlined />} aria-label={t('nav.account')}>
              <span className="header-wide">{auth?.user.fullName}</span><DownOutlined style={{ fontSize: 10 }} />
            </Button>
          </Dropdown>
        </Header>
        <Content>
          {/* Printed pages without their own letterhead get the sangha's */}
          <div className="app-print-head"><Letterhead className="app-lh" branch={{ code: branch?.code }} /></div>
          <ErrorBoundary resetKey={location.pathname}><Outlet /></ErrorBoundary>
        </Content>
      </Layout>
    </Layout>
  )
}

/** First letter as the reader sees it (ಶ್ರೀ stays whole), for the narrow sidebar. */
function firstLetter(text: string | undefined): string {
  if (!text) return ''
  const seg = new Intl.Segmenter(undefined, { granularity: 'grapheme' }).segment(text.trim())[Symbol.iterator]().next()
  return seg.done ? '' : seg.value.segment
}

/** "Go to…": type part of a screen's name, or 3 letters of a member (name, number, mobile, Aadhaar last 4), and jump there. The / key opens it. */
function GoTo({ destinations, onGo }: { destinations: { item: MenuItem; parent?: MenuItem }[]; onGo: (key: string) => void }) {
  const { t } = useTranslation()
  const { can } = useSession()
  const ref = useRef<GetRef<typeof Select>>(null)
  const [search, setSearch] = useState('')
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement
      if (e.key === '/' && !e.ctrlKey && !e.metaKey && !/^(INPUT|TEXTAREA|SELECT)$/.test(target.tagName) && !target.isContentEditable) {
        e.preventDefault(); ref.current?.focus()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [])
  const text = (n: React.ReactNode): string => typeof n === 'string' ? n
    : Array.isArray(n) ? n.map(text).join(' ')
    : n && typeof n === 'object' && 'props' in n ? text((n as { props: { children?: React.ReactNode } }).props.children) : ''
  const needle = search.trim().toLowerCase()
  const screens = destinations.map(({ item, parent }) => {
    const label = parent ? `${text(parent.label)} › ${text(item.label)}` : text(item.label)
    return { value: String(item.key), label: label.replace(/\s+/g, ' ').trim() }
  }).filter(o => !needle || o.label.toLowerCase().includes(needle))
  const found = useMemberSearch(can('member.view') ? search : '', 6)
  const members = needle.length >= MEMBER_SEARCH_MIN ? (found.data?.items ?? []) : []
  const options: SelectProps['options'] = members.length
    ? [
        { label: t('msearch.members'), options: members.map(m => ({ value: `member:${m.id}`, label: <MemberHitLine m={m} /> })) },
        ...(screens.length ? [{ label: t('msearch.screens'), options: screens }] : []),
      ]
    : screens
  return (
    <div className="goto">
      <Select ref={ref} showSearch value={null} placeholder={t('nav.goto')} aria-label={t('nav.goto')} options={options}
        searchValue={search} onSearch={setSearch} filterOption={false} suffixIcon={<SearchOutlined />}
        popupMatchSelectWidth={360} style={{ width: '100%' }} loading={found.isFetching}
        notFoundContent={needle ? t('fd.noMemberFound') : null}
        onChange={(k: string) => { setSearch(''); onGo(k.startsWith('member:') ? `/members/${k.slice(7)}` : k); ref.current?.blur() }} />
    </div>
  )
}

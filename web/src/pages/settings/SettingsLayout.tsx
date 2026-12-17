import { AppstoreOutlined } from '@ant-design/icons'
import { Select } from 'antd'
import { useTranslation } from 'react-i18next'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { useSettingsMenu } from './menu'

/**
 * Every settings page sits in the same frame: the list of settings stays in place down the left,
 * and every page has the same width, so moving between settings never shifts the screen.
 * On a narrow screen the list becomes one picker at the top.
 */
export default function SettingsLayout() {
  const { t } = useTranslation()
  const groups = useSettingsMenu()
  const { pathname } = useLocation()
  const nav = useNavigate()
  const home = pathname === '/settings'
  return (
    <div className="settings-shell">
      <nav className="settings-side no-print" aria-label={t('set.title')}>
        <NavLink to="/settings" end className="settings-link settings-all"><AppstoreOutlined /> {t('set.all')}</NavLink>
        {groups.map(g => (
          <div key={g.key} className="settings-group">
            <div className="settings-group-title">{g.title}</div>
            {g.items.map(i => (
              <NavLink key={i.path} to={i.path} className="settings-link">{i.icon}<span>{i.title}</span></NavLink>
            ))}
          </div>
        ))}
      </nav>
      {!home && (
        <div className="settings-pick no-print">
          <Link to="/settings" className="settings-back"><AppstoreOutlined /> {t('set.all')}</Link>
          <Select value={pathname} onChange={v => nav(v)} style={{ flex: 1, minWidth: 0 }} aria-label={t('set.goTo')}
            options={groups.map(g => ({ label: g.title, title: g.title, options: g.items.map(i => ({ value: i.path, label: i.title })) }))} />
        </div>
      )}
      <div className="settings-body"><Outlet /></div>
    </div>
  )
}

/** /settings: every setting with what it is for, grouped. The way in on a phone, and a map on a computer. */
export function SettingsHome() {
  const { t } = useTranslation()
  const groups = useSettingsMenu()
  return (
    <div className="page">
      <h1 className="page-title">{t('set.title')}</h1>
      {groups.map(g => (
        <section key={g.key} className="settings-home-group">
          <h2>{g.title}</h2>
          <div className="settings-cards">
            {g.items.map(i => (
              <Link key={i.path} to={i.path} className="settings-card">
                <span className="settings-card-icon">{i.icon}</span>
                <span><strong>{i.title}</strong><span className="muted">{i.text}</span></span>
              </Link>
            ))}
          </div>
        </section>
      ))}
    </div>
  )
}

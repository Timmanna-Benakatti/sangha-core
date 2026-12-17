import { AppstoreOutlined } from '@ant-design/icons'
import { Select } from 'antd'
import type { ReactNode } from 'react'
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'

export interface FrameItem { path: string; icon: ReactNode; title: string; text: string }
export interface FrameGroup { key: string; title: string; items: FrameItem[] }

/**
 * A section with many pages (settings, reports) in one steady frame: its grouped list stays in place
 * on the left and every page has the same width, so moving between them never shifts the screen.
 * Where there is no room for the list (phones; for reports, screens narrower than wide tables need),
 * it becomes one picker at the top with a link back to the section's overview.
 */
export function SectionFrame({ home, allLabel, pickLabel, groups, narrowList = false }: {
  home: string; allLabel: string; pickLabel: string; groups: FrameGroup[]; narrowList?: boolean
}) {
  const { pathname } = useLocation()
  const nav = useNavigate()
  const items = groups.flatMap(g => g.items)
  const current = items.map(i => i.path).filter(p => pathname === p || pathname.startsWith(p + '/')).sort((a, b) => b.length - a.length)[0]
  return (
    <div className={`frame-shell${narrowList ? ' frame-roomy' : ''}`}>
      <nav className="frame-side no-print" aria-label={allLabel}>
        <NavLink to={home} end className="frame-link frame-all"><AppstoreOutlined /> {allLabel}</NavLink>
        {groups.map(g => (
          <div key={g.key} className="frame-group">
            <div className="frame-group-title">{g.title}</div>
            {g.items.map(i => (
              <NavLink key={i.path} to={i.path} className="frame-link">{i.icon}<span>{i.title}</span></NavLink>
            ))}
          </div>
        ))}
      </nav>
      {pathname !== home && (
        <div className="frame-pick no-print">
          <Link to={home} className="frame-back"><AppstoreOutlined /> {allLabel}</Link>
          <Select value={current} onChange={v => nav(v)} style={{ flex: 1, minWidth: 0, maxWidth: 420 }} aria-label={pickLabel} placeholder={pickLabel}
            options={groups.map(g => ({ label: g.title, title: g.title, options: g.items.map(i => ({ value: i.path, label: i.title })) }))} />
        </div>
      )}
      <div className="frame-body"><Outlet /></div>
    </div>
  )
}

/** A section's overview: every page with what it is for, grouped. */
export function SectionHome({ title, groups, children }: { title: string; groups: FrameGroup[]; children?: ReactNode }) {
  return (
    <div className="page">
      <h1 className="page-title">{title}</h1>
      {groups.map(g => (
        <section key={g.key} className="frame-home-group">
          <h2>{g.title}</h2>
          <div className="frame-cards">
            {g.items.map(i => (
              <Link key={i.path + i.title} to={i.path} className="frame-card">
                <span className="frame-card-icon">{i.icon}</span>
                <span><strong>{i.title}</strong><span className="muted">{i.text}</span></span>
              </Link>
            ))}
          </div>
        </section>
      ))}
      {children}
    </div>
  )
}

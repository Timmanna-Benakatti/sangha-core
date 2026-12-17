import { Grid, Select, Tabs } from 'antd'
import type { ReactNode } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'

export interface SectionTab { path: string; label: ReactNode }

/**
 * The screens of one section (FD, pigmy) as a row of tabs at the top, instead of a long list in the side menu.
 * On a phone, one picker, so the tabs do not wrap into several rows.
 */
export function SectionTabs({ items }: { items: SectionTab[] }) {
  const nav = useNavigate()
  const { pathname } = useLocation()
  const screens = Grid.useBreakpoint()
  const active = items.map(i => i.path).filter(p => pathname === p || pathname.startsWith(p + '/')).sort((a, b) => b.length - a.length)[0] ?? items[0]?.path
  if (!screens.md)
    return <Select className="section-pick no-print" value={active} onChange={k => nav(k)} options={items.map(i => ({ value: i.path, label: i.label }))} />
  return <Tabs className="section-tabs no-print" activeKey={active} onChange={k => nav(k)} items={items.map(i => ({ key: i.path, label: i.label }))} />
}

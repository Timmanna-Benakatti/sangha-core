import dayjs from 'dayjs'
import type { TFunction } from 'i18next'
import type { ReactNode } from 'react'
import { formatMoney } from './money'

type Json = Record<string, unknown>

/** Reads a key whatever its casing (the log stores some as "AccountNo", some as "reason"). */
function get(o: unknown, key: string): unknown {
  if (!o || typeof o !== 'object') return undefined
  const k = Object.keys(o).find(x => x.toLowerCase() === key.toLowerCase())
  return k ? (o as Json)[k] : undefined
}
const str = (v: unknown) => (v === null || v === undefined || v === '' ? null : String(v))
const showValue = (field: string, v: unknown) => {
  const s = str(v)
  if (!s) return '—'
  return field.toLowerCase() === 'dateofbirth' ? dayjs(s).format('DD-MM-YYYY') : s
}

/**
 * Plain-language details for one activity log entry, in the user's language:
 * what changed (old → new), the note, the reason, the document, the number of rows exported.
 */
export function activityDetails(action: string, detailsJson: string | null, t: TFunction): ReactNode {
  let d: unknown = null
  try { d = detailsJson ? JSON.parse(detailsJson) : null } catch { d = null }

  const target = str(get(d, 'target'))
  const changes = get(d, 'changes')
  if (Array.isArray(changes) && changes.length) {
    const section = str(get(d, 'section'))
    return (
      <>
        {target && <div><strong>{target}</strong></div>}
        {section && section !== 'USER' && <div>{t(section === 'PROFILE' || section === 'BRANCH' ? `profile.logged.${section}` : `member.edit.logged.${section}`, { defaultValue: section })}</div>}
        <ul className="activity-changes">
          {changes.filter(c => get(c, 'from') || get(c, 'to')).map((c, i) => {
            const field = String(get(c, 'field'))
            const label = section === 'PROFILE' || section === 'BRANCH' ? t(`profile.fields.${field}`, { defaultValue: field }) : t(`member.fields.${field}`, { defaultValue: field })
            return <li key={i}><span className="muted">{label}:</span>{' '}
              <s>{showValue(field, get(c, 'from'))}</s> → <strong>{showValue(field, get(c, 'to'))}</strong></li>
          })}
        </ul>
      </>
    )
  }

  const parts: string[] = []
  if (target) parts.push(target)
  const roles = str(get(d, 'roles')); if (roles) parts.push(roles.split(', ').map(r => t(`roles.${r}`, { defaultValue: r })).join(', '))
  const drawer = str(get(d, 'drawer')); if (drawer) parts.push(t('users.drawerNo', { no: drawer }))
  const text = str(get(d, 'text')); if (text) parts.push(`“${text}”`)
  const reason = str(get(d, 'reason'))
  if (reason === 'USER' && action === 'LOGOUT') { /* an ordinary sign-out needs no note */ }
  else if (reason && (action === 'LOGIN_FAILED' || action === 'LOGOUT')) parts.push(t(`logins.reasons.${reason}`, { defaultValue: reason }))
  else if (reason) parts.push(`${t('closure.reason')}: ${reason}`)
  const attempts = get(d, 'attempts'); if (typeof attempts === 'number' && action === 'ACCOUNT_LOCKED') parts.push(t('logins.lockedAfter', { count: attempts }))
  const kind = str(get(d, 'kind')); if (kind && action.startsWith('DOCUMENT')) parts.push(t(`activity.doc.${kind}`, { defaultValue: kind }))
  if (kind && (action === 'VOUCHER_POSTED' || action === 'APPROVAL_REQUESTED')) parts.unshift(t(`vouchers.kinds.${kind}`, { defaultValue: kind }))
  const party = str(get(d, 'party')); if (party) parts.push(party)
  const account = str(get(d, 'AccountNo')); if (account) parts.push(account)
  const rows = get(d, 'rows'); if (typeof rows === 'number') parts.push(t('activity.rows', { count: rows }))
  const copies = str(get(d, 'copies')); if (copies) parts.push(copies === 'OFFICE_AND_MEMBER' ? t('receipt.printTwo') : t('receipt.print'))
  const username = str(get(d, 'username')); if (username && action === 'LOGIN_FAILED') parts.push(t('activity.triedUser', { name: username }))
  const shares = get(d, 'Shares'); if (typeof shares === 'number') parts.push(t('activity.shares', { count: shares }))
  const before = get(d, 'before'), after = get(d, 'after')
  if (before && after) {
    parts.push(`₹${formatMoney(str(get(before, 'amount')))} → ₹${formatMoney(str(get(after, 'amount')))}` +
      (get(before, 'isActive') !== get(after, 'isActive') ? ` · ${get(after, 'isActive') ? t('activity.switchedOn') : t('activity.switchedOff')}` : ''))
  }
  return parts.length ? parts.join(' · ') : null
}

/** "Chrome on Android" from a browser's user-agent string; full string stays in the tooltip. */
export function shortDevice(ua: string | null): string | null {
  if (!ua) return null
  const os = /Android/i.test(ua) ? 'Android' : /iPhone|iPad/i.test(ua) ? 'iPhone' : /Windows/i.test(ua) ? 'Windows'
    : /Mac OS/i.test(ua) ? 'Mac' : /Linux/i.test(ua) ? 'Linux' : null
  const browser = /Edg\//.test(ua) ? 'Edge' : /Firefox\//.test(ua) ? 'Firefox' : /Chrome\//.test(ua) ? 'Chrome' : /Safari\//.test(ua) ? 'Safari' : null
  return [browser, os].filter(Boolean).join(' · ') || ua.slice(0, 24)
}

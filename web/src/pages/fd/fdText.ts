import type { TFunction } from 'i18next'
import type { FdScheme } from '../../api/types'

/** "555 days", "91–180 days", "12–17 months", "19 months – 5 years" from a scheme's day range. */
export function tenureText(s: Pick<FdScheme, 'minDays' | 'maxDays'>, t: TFunction): string {
  // The shortest rounds up and the longest rounds down, so the words never promise a period the scheme does not allow
  const one = (d: number, longest: boolean) => {
    if (d % 365 === 0 || d === 1826 || d === 1096) return t('fd.years', { count: Math.round(d / 365) })
    if (d >= 365) return t('fd.months', { count: longest ? Math.floor(d / 30.42) : Math.ceil(d / 30.42) })
    return t('fd.days', { count: d })
  }
  if (s.minDays === s.maxDays) return t('fd.days', { count: s.minDays })
  if (s.maxDays < 365) return t('fd.daysRange', { from: s.minDays, to: s.maxDays })
  return `${one(s.minDays, false)} – ${one(s.maxDays, true)}`
}

/** An FD's own period: "12 months" when it was opened in months, otherwise "555 days". */
export function periodText(days: number, t: TFunction): string {
  const months = Math.round(days / 30.42)
  if (days >= 365 && Math.abs(months * 30.42 - days) <= 3) return t('fd.months', { count: months })
  return t('fd.days', { count: days })
}

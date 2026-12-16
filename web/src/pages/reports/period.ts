import dayjs, { type Dayjs } from 'dayjs'
import { useSearchParams } from 'react-router-dom'
import { useBranchSession } from '../../api/queries'

export type Preset = 'today' | 'thisMonth' | 'lastMonth' | 'thisYear' | 'lastYear' | 'custom'

/** First day of the financial year (April to March) that d falls in. */
export function fyStart(d: Dayjs): Dayjs {
  return d.month() >= 3 ? d.month(3).date(1) : d.subtract(1, 'year').month(3).date(1)
}
export function fyLabel(d: Dayjs): string {
  const s = fyStart(d).year()
  return `${s}-${String((s + 1) % 100).padStart(2, '0')}`
}

export function presetRange(p: Exclude<Preset, 'custom'>, day: Dayjs): [Dayjs, Dayjs] {
  switch (p) {
    case 'today': return [day, day]
    case 'thisMonth': return [day.startOf('month'), day]
    case 'lastMonth': { const m = day.subtract(1, 'month'); return [m.startOf('month'), m.endOf('month').startOf('day')] }
    case 'thisYear': return [fyStart(day), day]
    case 'lastYear': { const s = fyStart(day).subtract(1, 'year'); return [s, s.add(1, 'year').subtract(1, 'day')] }
  }
}

const ISO = 'YYYY-MM-DD'

/**
 * The period and branch scope of a report, kept in the address bar so a report can be reloaded, bookmarked or shared.
 * Until the business day is known, from/to are null.
 */
/** byClock: periods follow the calendar, not the business day (for things stamped with the real time, such as text messages). */
export function useReportParams(defaultPreset: Exclude<Preset, 'custom'>, byClock = false) {
  const [params, setParams] = useSearchParams()
  const session = useBranchSession()
  const day = byClock ? dayjs().startOf('day') : session.data?.day ? dayjs(session.data.day.businessDate) : null
  const preset = (params.get('p') as Preset | null) ?? defaultPreset
  let from: Dayjs | null = null, to: Dayjs | null = null
  if (preset === 'custom' && params.get('from') && params.get('to')) { from = dayjs(params.get('from')); to = dayjs(params.get('to')) }
  else if (day) [from, to] = presetRange(preset === 'custom' ? defaultPreset : preset, day)
  const asOfParam = params.get('asOf')
  const asOf = asOfParam ? dayjs(asOfParam) : day
  const all = params.get('all') === '1'

  const update = (patch: Record<string, string | null>) => {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(patch)) { if (v === null) next.delete(k); else next.set(k, v) }
    setParams(next, { replace: true })
  }
  return {
    day, preset, from, to, asOf, all,
    fromIso: from?.format(ISO), toIso: to?.format(ISO), asOfIso: asOf?.format(ISO),
    setPreset: (p: Exclude<Preset, 'custom'>) => update({ p, from: null, to: null }),
    setRange: (f: Dayjs, t: Dayjs) => update({ p: 'custom', from: f.format(ISO), to: t.format(ISO) }),
    setAsOf: (d: Dayjs) => update({ asOf: d.format(ISO) }),
    setAll: (v: boolean) => update({ all: v ? '1' : null }),
  }
}

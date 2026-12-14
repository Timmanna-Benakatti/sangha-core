import { formatMoney } from '../lib/money'

/** An amount with Indian grouping; credit/debit colouring when asked. */
export function Money({ value, tone }: { value: string | number | null | undefined; tone?: 'cr' | 'dr' }) {
  const n = Number(value)
  const hide = tone && (!Number.isFinite(n) || n === 0)
  if (value === null || value === undefined) return null
  return <span className={`num${tone && !hide ? ` num-${tone}` : ''}`}>{hide ? '' : `₹ ${formatMoney(value)}`}</span>
}

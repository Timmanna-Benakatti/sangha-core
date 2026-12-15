import { formatMoney } from '../lib/money'

/** A balance on its natural side: "₹ 5,000.00 Dr". Zero shows a dash. */
export function SidedAmount({ value, normal }: { value: string; normal: 'D' | 'C' }) {
  const n = Number(value)
  if (!n) return <span className="muted">—</span>
  const side = (n > 0) === (normal === 'D') ? 'Dr' : 'Cr'
  return <span className="num">₹ {formatMoney(Math.abs(n))} <span className="muted small">{side}</span></span>
}

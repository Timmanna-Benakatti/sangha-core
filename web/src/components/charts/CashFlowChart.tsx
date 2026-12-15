import dayjs from 'dayjs'
import { useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { formatMoney } from '../../lib/money'

export interface FlowPoint { date: string; in: string; out: string }

const IN = 'var(--flow-in)'
const OUT = 'var(--flow-out)'
const H = 220, TOP = 14, BOTTOM = 26, LEFT = 56, RIGHT = 8

/** Short Indian amount for axis ticks: 1.2L, 45K */
function short(n: number) {
  const a = Math.abs(n)
  if (a >= 1e7) return `${(n / 1e7).toFixed(1)}Cr`
  if (a >= 1e5) return `${(n / 1e5).toFixed(1)}L`
  if (a >= 1e3) return `${Math.round(n / 1e3)}K`
  return String(Math.round(n))
}

/** A round step so the axis reads 0, 25K, 50K rather than 0, 23,417, 46,834 */
function niceMax(v: number) {
  if (v <= 0) return 1000
  const p = 10 ** Math.floor(Math.log10(v))
  const m = v / p
  return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p
}

/**
 * Cash in above the line, cash out below it, one pair of bars per business day. Position says
 * which is which as much as colour does, so the two read apart for colour-blind viewers too.
 */
export function CashFlowChart({ points }: { points: FlowPoint[] }) {
  const { t } = useTranslation()
  const box = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(640)
  const [hover, setHover] = useState<number | null>(null)

  useLayoutEffect(() => {
    const el = box.current
    if (!el) return
    const ro = new ResizeObserver(([e]) => setWidth(Math.max(280, Math.round(e.contentRect.width))))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  const data = useMemo(() => points.map(p => ({ date: p.date, in: Number(p.in), out: Number(p.out) })), [points])
  const top = niceMax(Math.max(...data.map(d => d.in), 0))
  const bottom = niceMax(Math.max(...data.map(d => d.out), 0))
  const plotH = H - TOP - BOTTOM
  // Keep both halves readable even when one side is tiny
  const share = Math.min(0.75, Math.max(0.3, top / (top + bottom)))
  const zero = TOP + plotH * share
  const yIn = (v: number) => (v / top) * (zero - TOP)
  const yOut = (v: number) => (v / bottom) * (TOP + plotH - zero)
  const slot = (width - LEFT - RIGHT) / data.length
  const bar = Math.max(2, Math.min(18, slot - 4))
  const every = Math.ceil(data.length / Math.max(2, Math.floor((width - LEFT) / 70)))
  const h = hover !== null ? data[hover] : null

  // Bars with a 4px rounded end away from the zero line, square at the line
  const path = (x: number, y0: number, len: number, up: boolean) => {
    if (len < 0.5) return ''
    const r = Math.min(4, len, bar / 2)
    const y1 = up ? y0 - len : y0 + len
    return up
      ? `M${x},${y0} V${y1 + r} Q${x},${y1} ${x + r},${y1} H${x + bar - r} Q${x + bar},${y1} ${x + bar},${y1 + r} V${y0} Z`
      : `M${x},${y0} V${y1 - r} Q${x},${y1} ${x + r},${y1} H${x + bar - r} Q${x + bar},${y1} ${x + bar},${y1 - r} V${y0} Z`
  }

  return (
    <div className="flow-chart" ref={box}>
      <div className="flow-legend" aria-hidden>
        <span><i style={{ background: IN }} />{t('dash.cashIn')}</span>
        <span><i style={{ background: OUT }} />{t('dash.cashOut')}</span>
      </div>
      <svg width={width} height={H} role="img" aria-label={t('dash.trendLabel')} onMouseLeave={() => setHover(null)}>
        {/* recessive grid: top, zero, bottom */}
        {[{ y: TOP, v: top }, { y: zero, v: 0 }, { y: TOP + plotH, v: -bottom }].map(g => (
          <g key={g.y}>
            <line x1={LEFT} x2={width - RIGHT} y1={g.y} y2={g.y} className={g.v === 0 ? 'flow-zero' : 'flow-grid'} />
            <text x={LEFT - 8} y={g.y + (g.v < 0 ? 0 : 4)} textAnchor="end" className="flow-tick">{g.v === 0 ? '0' : `${g.v < 0 ? '−' : ''}${short(Math.abs(g.v))}`}</text>
          </g>
        ))}
        {data.map((d, i) => {
          const x = LEFT + i * slot + (slot - bar) / 2
          return (
            <g key={d.date}>
              {hover === i && <rect x={LEFT + i * slot} y={TOP} width={slot} height={plotH} className="flow-hover" />}
              <path d={path(x, zero - 1, yIn(d.in), true)} fill={IN} />
              <path d={path(x, zero + 1, yOut(d.out), false)} fill={OUT} />
              {i % every === (data.length - 1) % every && (
                <text x={i === data.length - 1 ? width - RIGHT : LEFT + i * slot + slot / 2} y={H - 8} textAnchor={i === data.length - 1 ? 'end' : 'middle'} className="flow-tick">{dayjs(d.date).format('D MMM')}</text>
              )}
              {/* hit target: the whole day column, wider than the bar */}
              <rect x={LEFT + i * slot} y={TOP} width={slot} height={plotH} fill="transparent"
                onMouseEnter={() => setHover(i)} onClick={() => setHover(i)} />
            </g>
          )
        })}
      </svg>
      {h && (
        <div className="flow-tip" style={{ left: Math.min(width - 170, Math.max(0, LEFT + hover! * slot + slot / 2 - 85)) }} role="status">
          <strong>{dayjs(h.date).format('ddd, D MMM')}</strong>
          <div><i style={{ background: IN }} />{t('dash.cashIn')} <span className="num">₹ {formatMoney(h.in.toFixed(2))}</span></div>
          <div><i style={{ background: OUT }} />{t('dash.cashOut')} <span className="num">₹ {formatMoney(h.out.toFixed(2))}</span></div>
          <div className="flow-tip-net">{t('dash.net')} <span className="num">₹ {formatMoney((h.in - h.out).toFixed(2))}</span></div>
        </div>
      )}
    </div>
  )
}

// Collections taken on the agent's phone without a signal.
// Each one is kept on the phone with its own idempotency key and sent when the signal returns;
// the server posts it once however many times it is sent.

import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState, useSyncExternalStore } from 'react'
import { api, ApiError } from '../../api/client'
import type { PgRoute } from './types'

export interface QueuedCollection {
  key: string
  accountNo: string
  memberName: string
  phone: string | null
  amount: number
  takenAt: string
  /** Set when the office refused it (not a signal problem): the agent must see it. */
  error?: string
  errorCode?: string
}

const listeners = new Set<() => void>()
const emit = () => listeners.forEach(l => l())
const subscribe = (l: () => void) => { listeners.add(l); return () => listeners.delete(l) }

function read<T>(k: string, fallback: T): T {
  try {
    const raw = localStorage.getItem(k)
    return raw ? (JSON.parse(raw) as T) : fallback
  } catch { return fallback }
}
function write(k: string, v: unknown) {
  try { localStorage.setItem(k, JSON.stringify(v)) } catch { /* storage full or blocked: the collection stays in memory for this visit */ }
}

const cache = new Map<string, QueuedCollection[]>()
function getQueue(k: string): QueuedCollection[] {
  if (!cache.has(k)) cache.set(k, read<QueuedCollection[]>(k, []))
  return cache.get(k)!
}
function setQueue(k: string, q: QueuedCollection[]) {
  cache.set(k, q)
  write(k, q)
  emit()
}

/** Signal problems that will pass: keep the collection and try again later. */
export function isRetryable(e: unknown): boolean {
  if (!(e instanceof ApiError)) return true
  return e.code === 'NETWORK' || e.code === 'DAY_NOT_OPEN' || e.status >= 500 || e.status === 0 || e.status === 408 || e.status === 429
}

export function useOnline() {
  return useSyncExternalStore(
    cb => { window.addEventListener('online', cb); window.addEventListener('offline', cb); return () => { window.removeEventListener('online', cb); window.removeEventListener('offline', cb) } },
    () => navigator.onLine,
  )
}

/** The agent's list as last seen, so the route still opens without a signal. */
export function routeCacheKey(sangha: string, userId: number) { return `sangha.${sangha}.pg-route.${userId}` }
export function saveRoute(k: string, r: PgRoute) { write(k, r) }
export function loadRoute(k: string): PgRoute | undefined { return read<PgRoute | undefined>(k, undefined) }

export function useCollectionQueue(sangha: string, userId: number) {
  const k = `sangha.${sangha}.pg-queue.${userId}`
  const queue = useSyncExternalStore(subscribe, () => getQueue(k))
  const qc = useQueryClient()
  const online = useOnline()
  const [sending, setSending] = useState(false)
  const busy = useRef(false)

  const add = useCallback((c: Omit<QueuedCollection, 'takenAt'>) => {
    setQueue(k, [...getQueue(k), { ...c, takenAt: new Date().toISOString() }])
  }, [k])

  const discard = useCallback((key: string) => setQueue(k, getQueue(k).filter(x => x.key !== key)), [k])

  /** Sends what is waiting, oldest first; stops at the first signal problem. */
  const flush = useCallback(async () => {
    if (busy.current || !navigator.onLine) return
    const waiting = getQueue(k).filter(x => !x.error)
    if (waiting.length === 0) return
    busy.current = true
    setSending(true)
    let sent = 0
    try {
      for (const c of waiting) {
        try {
          await api('/pigmy/collect', { body: { accountNo: c.accountNo, amount: String(c.amount), idempotencyKey: c.key, takenAt: c.takenAt } })
          setQueue(k, getQueue(k).filter(x => x.key !== c.key))
          sent++
        } catch (e) {
          if (isRetryable(e)) break
          const err = e as ApiError
          setQueue(k, getQueue(k).map(x => x.key === c.key ? { ...x, error: err.message, errorCode: err.code } : x))
        }
      }
    } finally {
      busy.current = false
      setSending(false)
      if (sent > 0) void qc.invalidateQueries({ queryKey: ['pg-route'] })
    }
  }, [k, qc])

  // Send when the signal comes back, when the screen is opened again, and every half minute
  useEffect(() => {
    const onBack = () => { void flush() }
    const first = window.setTimeout(onBack, 0)
    window.addEventListener('online', onBack)
    document.addEventListener('visibilitychange', onBack)
    const timer = window.setInterval(onBack, 30_000)
    return () => { window.removeEventListener('online', onBack); document.removeEventListener('visibilitychange', onBack); window.clearInterval(timer); window.clearTimeout(first) }
  }, [flush])

  const waiting = queue.filter(x => !x.error)
  return {
    queue, waiting, refused: queue.filter(x => !!x.error), online, sending,
    waitingTotal: waiting.reduce((s, x) => s + x.amount, 0),
    add, discard, flush,
  }
}

/** A receipt the member gets on WhatsApp, until text messages are set up. */
export function whatsappLink(phone: string | null, text: string): string | null {
  const digits = (phone ?? '').replace(/\D/g, '')
  const n = digits.length === 10 ? `91${digits}` : digits.length === 12 && digits.startsWith('91') ? digits : null
  return n ? `https://wa.me/${n}?text=${encodeURIComponent(text)}` : null
}

import { reportClientError } from '../api/client'

/** Script errors and failed promises outside React: sent to the server too (server-side refusals are logged there already). */
export function installErrorReporting() {
  window.addEventListener('error', e => {
    if (!e.error && !e.message) return
    void reportClientError({ kind: 'script error', message: String(e.message || e.error), stack: e.error?.stack })
  })
  window.addEventListener('unhandledrejection', e => {
    const r = e.reason as { status?: number; code?: string; message?: string; stack?: string; ref?: string } | undefined
    // Answers from the server are logged by the server; only a fault in the page itself is new information
    if (r && typeof r.status === 'number') return
    void reportClientError({ kind: 'unhandled promise', message: String(r?.message ?? r), stack: r?.stack })
  })
}

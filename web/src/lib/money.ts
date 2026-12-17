// Money helpers. Amounts travel as strings ("1250.00") and are handled in paise
// (integers) on the client so no floating-point rounding can creep in.

export function toPaise(value: string): number | null {
  const s = value.replace(/[,\s₹]/g, '')
  if (!/^\d{1,10}(\.\d{0,2})?$/.test(s)) return null
  const [rupees, paise = ''] = s.split('.')
  return Number(rupees) * 100 + Number((paise + '00').slice(0, 2))
}

export function fromPaise(paise: number): string {
  const sign = paise < 0 ? '-' : ''
  const abs = Math.abs(paise)
  return `${sign}${Math.floor(abs / 100)}.${String(abs % 100).padStart(2, '0')}`
}

const inr = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

/** "125000.5" -> "1,25,000.50" (Indian grouping) */
export function formatMoney(value: string | number | null | undefined): string {
  if (value === null || value === undefined || value === '') return '—'
  const n = typeof value === 'number' ? value : Number(value)
  return Number.isFinite(n) ? inr.format(n) : String(value)
}

const ones = ['', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten', 'eleven',
  'twelve', 'thirteen', 'fourteen', 'fifteen', 'sixteen', 'seventeen', 'eighteen', 'nineteen']
const tens = ['', '', 'twenty', 'thirty', 'forty', 'fifty', 'sixty', 'seventy', 'eighty', 'ninety']

function below100(n: number): string {
  return n < 20 ? ones[n] : `${tens[Math.floor(n / 10)]}${n % 10 ? '-' + ones[n % 10] : ''}`
}

function below1000(n: number): string {
  const h = Math.floor(n / 100)
  const r = n % 100
  return [h ? `${ones[h]} hundred` : '', r ? below100(r) : ''].filter(Boolean).join(' ')
}

/** Indian system words: 125050 -> "one lakh twenty-five thousand fifty" */
export function integerToWords(n: number): string {
  if (n === 0) return 'zero'
  const parts: string[] = []
  const crore = Math.floor(n / 10_000_000)
  const lakh = Math.floor((n % 10_000_000) / 100_000)
  const thousand = Math.floor((n % 100_000) / 1000)
  const rest = n % 1000
  if (crore) parts.push(`${integerToWords(crore)} crore`)
  if (lakh) parts.push(`${below100(lakh)} lakh`)
  if (thousand) parts.push(`${below100(thousand)} thousand`)
  if (rest) parts.push(below1000(rest))
  return parts.join(' ')
}

/** 125050.75 in paise -> "Rupees one lakh twenty-five thousand fifty and seventy-five paise only" */
export function amountInWords(paise: number): string {
  if (paise <= 0) return ''
  const rupees = Math.floor(paise / 100)
  const p = paise % 100
  const text = `Rupees ${integerToWords(rupees)}${p ? ` and ${below100(p)} paise` : ''} only`
  return text.charAt(0).toUpperCase() + text.slice(1)
}

/** A fresh idempotency key for one money-moving action */
export function newKey(prefix: string): string {
  return `${prefix}-${uuid()}`
}

/**
 * A random v4 UUID. crypto.randomUUID exists only on secure pages (https or localhost), so a tester
 * opening http://192.168.x.x:8080 on the office network gets one built from crypto.getRandomValues,
 * which every browser offers on any page.
 */
export function uuid(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  const b = crypto.getRandomValues(new Uint8Array(16))
  b[6] = (b[6] & 0x0f) | 0x40
  b[8] = (b[8] & 0x3f) | 0x80
  const h = Array.from(b, x => x.toString(16).padStart(2, '0')).join('')
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`
}

/** Copies text; on a page that is not secure (plain http on the office network) falls back to the older copy command. */
export async function copyText(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard && window.isSecureContext) { await navigator.clipboard.writeText(text); return true }
  } catch { /* fall through to the older way */ }
  const area = document.createElement('textarea')
  area.value = text
  area.setAttribute('readonly', '')
  area.style.position = 'fixed'; area.style.opacity = '0'
  document.body.appendChild(area)
  area.select()
  let ok = false
  try { ok = document.execCommand('copy') } catch { ok = false }
  document.body.removeChild(area)
  return ok
}

/** Amount for labels and limits: Indian grouping, paise shown only when there are any (₹ 1,00,000 not ₹ 1,00,000.00). */
export function rupees(value: string | number | null | undefined): string {
  const n = Number(value ?? 0)
  return Number.isInteger(n) ? n.toLocaleString('en-IN') : formatMoney(value)
}

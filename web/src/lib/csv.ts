// Reads a CSV saved from Excel or LibreOffice: UTF-8 with or without BOM, comma or semicolon,
// quoted fields with embedded commas, quotes and line breaks.

export function parseCsv(text: string): string[][] {
  const src = text.replace(/^﻿/, '')
  const firstLine = src.slice(0, src.search(/\r?\n|$/))
  const sep = (firstLine.match(/;/g)?.length ?? 0) > (firstLine.match(/,/g)?.length ?? 0) ? ';' : ','
  const rows: string[][] = []
  let row: string[] = []
  let field = ''
  let quoted = false
  for (let i = 0; i < src.length; i++) {
    const c = src[i]
    if (quoted) {
      if (c === '"') {
        if (src[i + 1] === '"') { field += '"'; i++ } else quoted = false
      } else field += c
    } else if (c === '"') quoted = true
    else if (c === sep) { row.push(field); field = '' }
    else if (c === '\n' || c === '\r') {
      if (c === '\r' && src[i + 1] === '\n') i++
      row.push(field); rows.push(row); row = []; field = ''
    } else field += c
  }
  if (field !== '' || row.length) { row.push(field); rows.push(row) }
  // Drop rows that are entirely empty (Excel adds them at the end)
  return rows.filter(r => r.some(f => f.trim() !== ''))
}

/** Turns rows into objects keyed by the header row, with headers in lower case and spaces as underscores. */
export function rowsToObjects(rows: string[][]): { headers: string[]; records: Record<string, string>[] } {
  if (rows.length === 0) return { headers: [], records: [] }
  const headers = rows[0].map(h => h.trim().toLowerCase().replace(/\s+/g, '_'))
  const records = rows.slice(1).map(r => Object.fromEntries(headers.map((h, i) => [h, (r[i] ?? '').trim()])))
  return { headers, records }
}

/** A CSV line with every field quoted when needed; formula-looking values are neutralised for Excel. */
export function toCsvLine(fields: (string | number | null | undefined)[]): string {
  return fields.map(f => {
    const v = f === null || f === undefined ? '' : String(f)
    const safe = /^[=+\-@]/.test(v) && !/^-?\d/.test(v) ? `'${v}` : v
    return /[",\r\n;]/.test(safe) ? `"${safe.replace(/"/g, '""')}"` : safe
  }).join(',')
}

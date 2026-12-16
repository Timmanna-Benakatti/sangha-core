// Excel download for any report: reads the tables the reader can see, so the
// sheet always matches the screen (and the chosen language).

type Cell = { value: string | number | null; format?: string; fontWeight?: 'bold'; wrap?: boolean } | null

const AMOUNT = /^[(+−-]?\s*(?:₹\s*)?[\d,]+\.\d{2}\)?$/
const PERCENT = /^-?\d+(\.\d+)?%$/

/** "1,23,456.00" → 123456; "(3,380.56)" and "−400.00" → negative; anything else stays text. */
function toCell(text: string, bold: boolean): Cell {
  const t = text.replace(/\s+/g, ' ').trim()
  if (!t || t === '—') return null
  const b = bold ? { fontWeight: 'bold' as const } : {}
  if (AMOUNT.test(t)) {
    const negative = t.startsWith('(') || t.startsWith('−') || t.startsWith('-')
    const n = Number(t.replace(/[^\d.]/g, ''))
    return { value: negative ? -n : n, format: '#,##0.00', ...b }
  }
  if (PERCENT.test(t)) return { value: Number(t.replace('%', '')) / 100, format: '0.0%', ...b }
  return { value: t, ...b }
}

function visible(el: Element): boolean {
  return getComputedStyle(el).display !== 'none'
}

/** Rows of one table, with merged header cells spread out and hidden (phone-only) columns left out. */
function tableRows(table: HTMLTableElement): Cell[][] {
  const rows: Cell[][] = []
  for (const tr of Array.from(table.rows)) {
    if (!visible(tr)) continue
    const bold = tr.parentElement?.tagName === 'THEAD' || /rt-(total|grand|section|line)|ant-table-summary/.test(tr.className)
      || !!tr.closest('.ant-table-summary')
    const row: Cell[] = []
    for (const cell of Array.from(tr.cells)) {
      if (!visible(cell)) continue
      row.push(toCell(cell.innerText, bold || cell.tagName === 'TH'))
      for (let i = 1; i < cell.colSpan; i++) row.push(null)
    }
    if (row.some(c => c !== null)) rows.push(row)
  }
  return rows
}

export interface ExcelHeading { sangha: string; title: string; covers: string }

/** Builds the workbook from what is on screen under root and downloads it. */
export async function downloadExcel(root: HTMLElement, heading: ExcelHeading, fileName: string) {
  const data: Cell[][] = [
    [{ value: heading.sangha, fontWeight: 'bold' }],
    [{ value: heading.title, fontWeight: 'bold' }],
    [{ value: heading.covers }],
    [],
  ]
  // Summary figures shown above the tables
  const kpis = Array.from(root.querySelectorAll<HTMLElement>('.report-kpis > div')).filter(visible)
  for (const k of kpis) {
    const [label, value] = [k.querySelector('span')?.innerText ?? '', k.querySelector('strong')?.innerText ?? '']
    data.push([toCell(label, false), toCell(value, true)])
  }
  if (kpis.length) data.push([])
  const tables = Array.from(root.querySelectorAll<HTMLTableElement>('table')).filter(t => t.offsetParent !== null && !t.closest('.no-excel'))
  for (const table of tables) {
    // An account heading just above a table (member statement, bank book)
    const section = table.closest('section.stmt-account')
    const caption = section?.querySelector<HTMLElement>('.stmt-head')
    if (caption && section?.querySelector('table') === table) data.push([{ value: caption.innerText.replace(/\s+/g, ' ').trim(), fontWeight: 'bold' }])
    data.push(...tableRows(table), [])
  }
  const width = Math.max(...data.map(r => r.length), 2)
  const columns = Array.from({ length: width }, (_, i) => {
    const longest = Math.max(...data.slice(4).map(r => {
      const c = r[i]
      return c?.value === null || c?.value === undefined ? 0 : typeof c.value === 'number' ? 14 : String(c.value).length
    }))
    return { width: Math.min(Math.max(longest + 2, 10), 48) }
  })
  const { default: writeXlsxFile } = await import('write-excel-file/browser')
  // Rows may be ragged; the writer accepts null for empty cells
  await writeXlsxFile(data as never, { columns, sheet: heading.title.slice(0, 31).replace(/[\\/?*[\]:]/g, ' ') }).toFile(fileName)
}

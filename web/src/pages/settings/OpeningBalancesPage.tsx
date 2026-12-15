import {
  CheckCircleFilled, CloseCircleFilled, DeleteOutlined, DownloadOutlined, FileExcelOutlined, LockOutlined, UploadOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Input, Modal, Result, Skeleton, Space, Switch, Table, Tag } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { ImportResult, Opening, OpeningHead } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { parseCsv, rowsToObjects, toCsvLine } from '../../lib/csv'
import { formatMoney, fromPaise, toPaise } from '../../lib/money'
import { SettingsNav } from './SettingsNav'

const COLUMNS = ['old_member_no', 'name_en', 'name_kn', 'father_or_spouse', 'gender', 'date_of_birth', 'phone', 'address_kn', 'address_en',
  'joined_on', 'shares', 'share_amount', 'savings_balance'] as const
const REQUIRED = ['old_member_no', 'name_en', 'joined_on']

type Draft = Record<string, { debit: string; credit: string }>
type MemberRow = Record<(typeof COLUMNS)[number], string>

const paise = (v?: string) => (v ? toPaise(v) ?? 0 : 0)

/** Settings › Opening balances: bring a branch's old books in, once, before its first working day. */
export default function OpeningBalancesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message, modal } = App.useApp()
  const { branch, can } = useSession()
  const qc = useQueryClient()
  const opening = useQuery({ queryKey: ['opening', branch?.id], queryFn: () => api<Opening>('/opening') })
  const o = opening.data
  const [asOf, setAsOf] = useState<Dayjs | null>(null)
  const [draft, setDraft] = useState<Draft>({})
  const [onlyFilled, setOnlyFilled] = useState(false)
  const [q, setQ] = useState('')
  const [file, setFile] = useState<{ name: string; rows: MemberRow[]; check: ImportResult } | null>(null)
  const [confirmText, setConfirmText] = useState('')
  const [posting, setPosting] = useState(false)
  const fileInput = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (!o) return
    setAsOf(o.asOf ? dayjs(o.asOf) : null)
    setDraft(Object.fromEntries(o.heads.filter(h => h.editable).map(h => [h.code, {
      debit: Number(h.debit) ? fromPaise(paise(h.debit)) : '', credit: Number(h.credit) ? fromPaise(paise(h.credit)) : '',
    }])))
  }, [o])

  const locked = !o || o.status === 'POSTED' || o.branchStarted
  const refresh = (next: Opening) => qc.setQueryData(['opening', branch?.id], next)
  const onError = (e: unknown) => message.error(errorText(e))

  const save = useMutation({
    mutationFn: () => api<Opening>('/opening', {
      method: 'PUT',
      body: {
        asOf: asOf?.format('YYYY-MM-DD'),
        heads: Object.entries(draft).filter(([, v]) => paise(v.debit) || paise(v.credit))
          .map(([glCode, v]) => ({ glCode, debit: v.debit ? fromPaise(paise(v.debit)) : null, credit: v.credit ? fromPaise(paise(v.credit)) : null })),
      },
    }),
    onSuccess: next => { refresh(next); message.success(t('opening.saved')) },
    onError,
  })
  const importMembers = useMutation({
    mutationFn: ({ rows, dryRun }: { rows: MemberRow[]; dryRun: boolean }) =>
      api<ImportResult>('/opening/members', { body: { rows: rows.map(toApiRow), dryRun } }),
    onSuccess: (res, { dryRun }) => {
      if (dryRun) setFile(f => f && { ...f, check: res })
      else if (res.imported) { setFile(null); message.success(t('opening.importDone', { count: res.rows })); void opening.refetch() }
      else setFile(f => f && { ...f, check: res })
    },
    onError,
  })
  const clearImport = useMutation({
    mutationFn: () => api<Opening>('/opening/members', { method: 'DELETE' }),
    onSuccess: next => { refresh(next); message.success(t('opening.cleared')) },
    onError,
  })
  const post = useMutation({
    mutationFn: () => api<Opening>('/opening/post', { body: { confirm: confirmText } }),
    onSuccess: next => {
      refresh(next); setPosting(false)
      void qc.invalidateQueries({ queryKey: ['session'] })
      message.success(t('opening.postedOk'))
    },
    onError,
  })

  // Live totals: typed heads plus member totals, as the server will post them
  const totals = useMemo(() => {
    let dr = 0, cr = 0
    for (const h of o?.heads ?? []) {
      if (h.editable) { dr += paise(draft[h.code]?.debit); cr += paise(draft[h.code]?.credit) } else { dr += paise(h.debit); cr += paise(h.credit) }
    }
    return { dr, cr }
  }, [o, draft])
  const dirty = useMemo(() => !!o && (o.heads.some(h => h.editable && (paise(draft[h.code]?.debit) !== paise(h.debit) || paise(draft[h.code]?.credit) !== paise(h.credit)))
    || (asOf?.format('YYYY-MM-DD') ?? null) !== o.asOf), [o, draft, asOf])

  const rows = useMemo(() => {
    const term = q.trim().toLowerCase()
    return (o?.heads ?? []).filter(h => {
      const filled = h.editable ? paise(draft[h.code]?.debit) || paise(draft[h.code]?.credit) : Number(h.debit) || Number(h.credit)
      if (onlyFilled && !filled) return false
      return !term || h.code.startsWith(term) || h.nameEn.toLowerCase().includes(term) || h.nameKn.includes(q.trim()) || h.groupEn.toLowerCase().includes(term)
    })
  }, [o, draft, q, onlyFilled])

  const readFile = async (f: File) => {
    try {
      const { headers, records } = rowsToObjects(parseCsv(await f.text()))
      const missing = REQUIRED.filter(c => !headers.includes(c))
      if (missing.length) { message.error(t('opening.missingColumns', { columns: missing.join(', ') })); return }
      const memberRows = records.map(r => Object.fromEntries(COLUMNS.map(c => [c, r[c] ?? ''])) as MemberRow)
      setFile({ name: f.name, rows: memberRows, check: { imported: false, rows: memberRows.length, errors: 0, shares: '0', savings: '0', problems: [] } })
      importMembers.mutate({ rows: memberRows, dryRun: true })
    } catch {
      message.error(t('opening.unreadable'))
    }
  }

  const downloadTemplate = () => {
    const sample = ['101', 'Ravi Kumbar', 'ರವಿ ಕುಂಬಾರ', 'Hanumappa', 'M', '12-06-1980', '9448012345', 'ಕಲಾದಗಿ', 'Kaladagi', '01-04-2020', '20', '', '5000']
    const csv = '﻿' + [toCsvLine([...COLUMNS]), toCsvLine(sample)].join('\r\n') + '\r\n'
    const a = document.createElement('a')
    a.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }))
    a.download = 'members-opening-template.csv'
    a.click()
    URL.revokeObjectURL(a.href)
  }

  if (opening.isLoading) return <div className="page"><Skeleton active /></div>
  if (!o) return <div className="page"><Alert type="error" showIcon title={errorText(opening.error)} /></div>

  const posted = o.status === 'POSTED'
  const diff = totals.dr - totals.cr

  return (
    <div className="page opening-page" style={{ maxWidth: 1080 }}>
      <h1 className="page-title">{t('nav.settings')}</h1>
      <SettingsNav />
      <div className="page-head">
        <div>
          <h2 className="section-title">{t('opening.title', { branch: name(branch?.nameEn, branch?.nameKn) })}</h2>
          <p className="muted" style={{ maxWidth: '76ch', margin: 0 }}>{t('opening.intro')}</p>
        </div>
        <Tag color={posted ? 'green' : o.status === 'DRAFT' ? 'gold' : 'default'}>{t(`opening.status.${o.status}`)}</Tag>
      </div>

      {posted && (
        <Result status="success" className="opening-posted" title={t('opening.postedTitle', { date: dayjs(o.asOf).format('DD-MM-YYYY') })}
          subTitle={t('opening.postedBy', { name: o.postedBy, at: dayjs(o.postedAt).format('DD-MM-YYYY hh:mm A') })}
          extra={[
            <Link key="v" to={`/books/vouchers/${o.voucherId}`}><Button type="primary">{t('opening.openVoucher', { no: o.voucherNo })}</Button></Link>,
            <Link key="t" to="/reports/trial-balance"><Button>{t('reports.trialBalance')}</Button></Link>,
          ]} />
      )}
      {!posted && o.branchStarted && <Alert type="warning" showIcon style={{ margin: '16px 0' }} title={t('opening.startedTitle')} description={t('opening.startedBody')} />}

      {/* 1. Date */}
      <Card className="opening-step" title={<><span className="step-no">1</span>{t('opening.step1')}</>}>
        <p className="muted small" style={{ marginTop: 0 }}>{t('opening.asOfHelp')}</p>
        <Space wrap>
          <DatePicker value={asOf} onChange={setAsOf} format="DD-MM-YYYY" disabled={locked} aria-label={t('opening.asOf')} />
          {!locked && <Button onClick={() => save.mutate()} disabled={!asOf} loading={save.isPending}>{t('opening.saveDate')}</Button>}
        </Space>
      </Card>

      {/* 2. Members */}
      <Card className="opening-step" title={<><span className="step-no">2</span>{t('opening.step2')}</>}>
        <div className="opening-members">
          <div className="opening-stat"><span>{t('opening.membersIn')}</span><strong className="num">{o.members.members}</strong></div>
          <div className="opening-stat"><span>{t('opening.sharesIn')}</span><strong className="num">₹ {formatMoney(o.members.shares)}</strong></div>
          <div className="opening-stat"><span>{t('opening.savingsIn')}</span><strong className="num">₹ {formatMoney(o.members.savings)}</strong></div>
        </div>
        {!locked && (
          <>
            <p className="muted small">{t('opening.importHelp')}</p>
            <Space wrap>
              <Button icon={<DownloadOutlined />} onClick={downloadTemplate}>{t('opening.template')}</Button>
              <Button icon={<UploadOutlined />} onClick={() => fileInput.current?.click()} disabled={!o.asOf}>{t('opening.chooseFile')}</Button>
              {o.members.members > 0 && (
                <Button danger icon={<DeleteOutlined />} loading={clearImport.isPending}
                  onClick={() => modal.confirm({ title: t('opening.clearTitle'), content: t('opening.clearBody', { count: o.members.members }),
                    okText: t('opening.clear'), okButtonProps: { danger: true }, onOk: () => clearImport.mutateAsync() })}>
                  {t('opening.clear')}
                </Button>
              )}
            </Space>
            {!o.asOf && <p className="muted small">{t('opening.dateFirst')}</p>}
            <input ref={fileInput} type="file" accept=".csv,text/csv" style={{ display: 'none' }}
              onChange={e => { const f = e.target.files?.[0]; if (f) void readFile(f); e.target.value = '' }} />
            <details className="opening-columns">
              <summary>{t('opening.columnsTitle')}</summary>
              <table className="preview-table compact"><tbody>
                {COLUMNS.map(c => <tr key={c}><td className="num">{c}</td><td>{t(`opening.columns.${c}`)}{REQUIRED.includes(c) && <Tag style={{ marginLeft: 6 }}>{t('opening.required')}</Tag>}</td></tr>)}
              </tbody></table>
              <p className="muted small">{t('opening.excelTip')}</p>
            </details>
          </>
        )}
        {file && (
          <div className="opening-file">
            <div className="opening-file-head">
              <FileExcelOutlined /> <strong>{file.name}</strong>
              <span className="muted">· {t('opening.rows', { count: file.rows.length })}</span>
              {importMembers.isPending && <span className="muted">· {t('common.loading')}</span>}
            </div>
            {file.check.errors > 0 ? (
              <>
                <Alert type="error" showIcon title={t('opening.fileErrors', { count: file.check.errors })} style={{ margin: '8px 0' }} />
                <Table size="small" rowKey={(p, i) => `${p.row}-${p.field}-${i}`} pagination={file.check.problems.length > 10 ? { pageSize: 10 } : false}
                  dataSource={file.check.problems}
                  columns={[
                    { title: t('opening.row'), dataIndex: 'row', width: 70, render: v => <span className="num">{v}</span> },
                    { title: t('opening.column'), dataIndex: 'field', width: 170, render: v => <span className="num">{v}</span> },
                    { title: t('opening.problem'), dataIndex: 'message' },
                  ]} />
              </>
            ) : !importMembers.isPending && file.check.rows > 0 && (
              <div className="opening-ready">
                <span><CheckCircleFilled /> {t('opening.fileOk', { count: file.check.rows, shares: formatMoney(file.check.shares), savings: formatMoney(file.check.savings) })}</span>
                <Space>
                  <Button onClick={() => setFile(null)}>{t('common.cancel')}</Button>
                  <Button type="primary" loading={importMembers.isPending} onClick={() => importMembers.mutate({ rows: file.rows, dryRun: false })}>{t('opening.import', { count: file.check.rows })}</Button>
                </Space>
              </div>
            )}
          </div>
        )}
      </Card>

      {/* 3. Heads */}
      <Card className="opening-step" title={<><span className="step-no">3</span>{t('opening.step3')}</>}>
        <p className="muted small" style={{ marginTop: 0 }}>{t('opening.headsHelp')}</p>
        <Space wrap style={{ marginBottom: 12 }}>
          <Input.Search allowClear placeholder={t('heads.search')} value={q} onChange={e => setQ(e.target.value)} style={{ width: 260 }} />
          <Space><Switch checked={onlyFilled} onChange={setOnlyFilled} aria-label={t('opening.onlyFilled')} />{t('opening.onlyFilled')}</Space>
        </Space>
        <Table<OpeningHead>
          size="small" rowKey="code" dataSource={rows} pagination={false} scroll={{ x: 720, y: 520 }}
          columns={[
            {
              title: t('heads.head'), render: (_, h) => (
                <div>
                  <span className="num muted">{h.code}</span> {name(h.nameEn, h.nameKn)}
                  {h.isControl && <Tag style={{ marginLeft: 6 }}>{t('opening.fromMembers')}</Tag>}
                  <div className="muted small">{name(h.groupEn, h.groupKn)}</div>
                </div>
              ),
            },
            { title: t('common.debit'), width: 170, render: (_, h) => amountCell(h, 'debit') },
            { title: t('common.credit'), width: 170, render: (_, h) => amountCell(h, 'credit') },
          ]}
        />
        <div className={`opening-totals${diff === 0 && totals.dr > 0 ? ' ok' : ''}`}>
          <div><span>{t('common.debit')}</span><strong className="num">₹ {formatMoney(fromPaise(totals.dr))}</strong></div>
          <div><span>{t('common.credit')}</span><strong className="num">₹ {formatMoney(fromPaise(totals.cr))}</strong></div>
          <div><span>{t('opening.difference')}</span><strong className="num">{diff === 0 ? '—' : `₹ ${formatMoney(fromPaise(Math.abs(diff)))} ${diff > 0 ? 'Dr' : 'Cr'}`}</strong></div>
          {!locked && <Button type="primary" onClick={() => save.mutate()} loading={save.isPending} disabled={!asOf || !dirty}>{t('opening.saveHeads')}</Button>}
        </div>
      </Card>

      {/* 4. Check and post */}
      {!posted && (
        <Card className="opening-step" title={<><span className="step-no">4</span>{t('opening.step4')}</>}>
          <ul className="opening-checks">
            {o.checks.filter(c => c.code !== 'NOT_POSTED').map(c => (
              <li key={c.code} className={c.ok ? 'ok' : 'bad'}>
                {c.ok ? <CheckCircleFilled /> : <CloseCircleFilled />} {t(`opening.checks.${c.code}`)}
                {!c.ok && c.detail && <span className="muted small"> — {c.detail}</span>}
              </li>
            ))}
          </ul>
          {dirty && <Alert type="warning" showIcon title={t('opening.unsaved')} style={{ marginBottom: 12 }} />}
          <p className="muted small">{t('opening.postHelp')}</p>
          {can('*')
            ? <Button type="primary" size="large" disabled={!o.canPost || dirty} onClick={() => { setConfirmText(''); setPosting(true) }}>{t('opening.post')}</Button>
            : <p className="muted small"><LockOutlined /> {t('opening.adminPosts')}</p>}
        </Card>
      )}

      <Modal open={posting} onCancel={() => setPosting(false)} title={t('opening.confirmTitle')} okText={t('opening.post')}
        okButtonProps={{ disabled: confirmText.trim().toUpperCase() !== 'POST', loading: post.isPending }} onOk={() => post.mutate()}>
        <p>{t('opening.confirmBody', { date: dayjs(o.asOf).format('DD-MM-YYYY'), amount: formatMoney(o.totalDebit), members: o.members.members })}</p>
        <Input value={confirmText} onChange={e => setConfirmText(e.target.value)} placeholder="POST" aria-label={t('opening.typePost')} />
        <p className="muted small" style={{ marginTop: 6 }}>{t('opening.typePost')}</p>
      </Modal>
    </div>
  )

  function amountCell(h: OpeningHead, side: 'debit' | 'credit') {
    if (!h.editable) return Number(h[side]) ? <span className="num">₹ {formatMoney(h[side])}</span> : <span className="muted">—</span>
    const value = draft[h.code]?.[side] ?? ''
    const other = side === 'debit' ? 'credit' : 'debit'
    const bad = value !== '' && toPaise(value) === null
    return (
      <Input size="small" inputMode="decimal" value={value} disabled={locked} status={bad ? 'error' : undefined}
        aria-label={`${h.code} ${t(`common.${side}`)}`}
        onChange={e => {
          const v = e.target.value
          // One side per head, as in a trial balance
          setDraft(d => ({ ...d, [h.code]: { ...(d[h.code] ?? { debit: '', credit: '' }), [side]: v, ...(v ? { [other]: '' } : {}) } }))
        }} />
    )
  }
}

function toApiRow(r: MemberRow) {
  return {
    oldMemberNo: r.old_member_no, nameEn: r.name_en, nameKn: r.name_kn, fatherOrSpouse: r.father_or_spouse, gender: r.gender,
    dateOfBirth: r.date_of_birth, phone: r.phone, addressKn: r.address_kn, addressEn: r.address_en, joinedOn: r.joined_on,
    shares: r.shares, shareAmount: r.share_amount, savingsBalance: r.savings_balance,
  }
}

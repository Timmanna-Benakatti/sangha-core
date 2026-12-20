import { CloudDownloadOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Empty, Input, Modal, Segmented, Select, Skeleton, Space, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { BankModeBanner } from './common'
import { rs } from './money'
import { BankSectionTabs } from './sections'
import type { StatementLine, StatementView } from './types'

const DEBIT_GLS = ['5408', '5405'] as const
const CREDIT_GLS = ['4302'] as const

/**
 * The bank's statement against the books. Payments, credits and cheques are matched by their reference when the statement
 * comes in (a cheque the bank has credited is cleared); what only the bank knows (its charges) is posted from here.
 */
export default function StatementPage() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { can } = useSession()
  const qc = useQueryClient()
  const [show, setShow] = useState<'open' | 'all'>('open')
  const [act, setAct] = useState<{ line: StatementLine; kind: 'post' | 'ignore' } | null>(null)
  const st = useQuery({ queryKey: ['bank', 'statement', show], queryFn: () => api<StatementView>(`/bank/statement?show=${show}`) })
  const fetch = useMutation({
    mutationFn: () => api<{ fetched: number; matched: number; chequesCleared: number; unmatched: number }>('/bank/statement/fetch', { method: 'POST' }),
    onSuccess: r => { void qc.invalidateQueries({ queryKey: ['bank'] }); void qc.invalidateQueries({ queryKey: ['cheques'] }); message.success(t('bank.st.fetched', r)) },
    onError: e => message.error(errorText(e)),
  })
  const d = st.data
  return (
    <div className="page page-wide">
      <BankSectionTabs />
      <div className="voucher-actions">
        <h1 className="page-title" style={{ margin: 0, flex: 1 }}>{t('bank.st.title')}</h1>
        {can('txn.approve') && <Button type="primary" icon={<CloudDownloadOutlined />} loading={fetch.isPending} onClick={() => fetch.mutate()}>{t('bank.st.fetch')}</Button>}
      </div>
      <BankModeBanner />
      <p className="muted" style={{ marginTop: 0 }}>{t('bank.st.intro')}</p>
      {d && (
        <div className="report-kpis">
          <div><span>{t('bank.st.book')}</span><strong className="num">{rs(d.bookBalance)}</strong></div>
          <div className={d.unmatched > 0 ? 'warn' : 'good'}><span>{t('bank.st.toDo')}</span>
            <strong className="num">{d.unmatched}{d.unmatched > 0 && <span className="muted small"> · −{formatMoney(String(d.unmatchedDebit))} +{formatMoney(String(d.unmatchedCredit))}</span>}</strong></div>
          <div><span>{t('bank.st.notYet')}</span><strong className="num">{d.notInStatement} · {rs(d.notInStatementAmount)}</strong></div>
          <div><span>{t('bank.st.last')}</span><strong className="num small">{d.lastFetched ? dayjs(d.lastFetched).format('DD-MM hh:mm A') : '—'}</strong></div>
        </div>
      )}
      <div className="fd-filters">
        <Segmented value={show} onChange={v => setShow(v as typeof show)} options={[{ value: 'open', label: t('bank.st.open') }, { value: 'all', label: t('bank.st.all') }]} />
      </div>
      {st.isLoading ? <Skeleton active /> : !d || d.items.length === 0 ? <Empty description={t(show === 'open' ? 'bank.st.allDone' : 'bank.st.none')} /> : (
        <Table<StatementLine> rowKey="id" size="small" dataSource={d.items} pagination={{ pageSize: 50, hideOnSinglePage: true }} scroll={{ x: 760 }}
          columns={[
            { title: t('bank.st.date'), width: 100, render: (_, l) => <span className="num">{dayjs(l.valueDate).format('DD-MM-YYYY')}</span> },
            { title: t('bank.st.narration'), render: (_, l) => <><div>{l.narration}</div>{l.ref && <div className="muted small num">{l.ref}</div>}</> },
            { title: t('bank.st.debit'), align: 'right', width: 110, render: (_, l) => Number(l.debit) > 0 ? <span className="num">{formatMoney(String(l.debit))}</span> : '' },
            { title: t('bank.st.credit'), align: 'right', width: 110, render: (_, l) => Number(l.credit) > 0 ? <span className="num">{formatMoney(String(l.credit))}</span> : '' },
            {
              title: t('bank.st.match'), width: 220, render: (_, l) => l.matchedKind
                ? <Space size={4} wrap><Tag color={l.matchedKind === 'IGNORED' ? 'default' : 'green'}>{t(`bank.st.kind.${l.matchedKind}`)}</Tag>{l.voucherNo && <span className="num small">{l.voucherNo}</span>}</Space>
                : can('txn.approve')
                  ? <Space size={4} wrap>
                      <Button size="small" type="primary" onClick={() => setAct({ line: l, kind: 'post' })}>{t('bank.st.post')}</Button>
                      <Button size="small" onClick={() => setAct({ line: l, kind: 'ignore' })}>{t('bank.st.ignore')}</Button>
                    </Space>
                  : <Tag color="gold">{t('bank.st.waiting')}</Tag>,
            },
          ]} />
      )}
      {act?.kind === 'post' && <PostModal line={act.line} onDone={() => setAct(null)} />}
      {act?.kind === 'ignore' && <IgnoreModal line={act.line} onDone={() => setAct(null)} />}
    </div>
  )
}

function PostModal({ line, onDone }: { line: StatementLine; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const debit = Number(line.debit) > 0
  const options = (debit ? DEBIT_GLS : CREDIT_GLS).map(code => ({ value: code, label: `${code} · ${t(`bank.st.gl.${code}`)}` }))
  const [gl, setGl] = useState<string>(options[0].value)
  const [key] = useState(() => newKey('bankstmt'))
  const go = useMutation({
    mutationFn: () => api(`/bank/statement/${line.id}/post`, { body: { gl, idempotencyKey: key } }),
    onSuccess: () => { message.success(t('bank.st.postedOk')); void qc.invalidateQueries({ queryKey: ['bank'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('bank.st.postTitle')} okText={t('bank.st.post')} okButtonProps={{ loading: go.isPending }} onOk={() => go.mutate()}>
      <p style={{ marginTop: 0 }}>{line.narration} · <strong className="num">{rs(debit ? line.debit : line.credit)}</strong></p>
      <label className="field"><span>{t(debit ? 'bank.st.asExpense' : 'bank.st.asIncome')}</span><Select value={gl} onChange={setGl} options={options} /></label>
      <p className="muted small">{t(debit ? 'bank.st.postDebitHint' : 'bank.st.postCreditHint')}</p>
    </Modal>
  )
}

function IgnoreModal({ line, onDone }: { line: StatementLine; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [reason, setReason] = useState('')
  const go = useMutation({
    mutationFn: () => api(`/bank/statement/${line.id}/ignore`, { body: { reason } }),
    onSuccess: () => { message.success(t('bank.st.ignoredOk')); void qc.invalidateQueries({ queryKey: ['bank'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('bank.st.ignoreTitle')} okText={t('bank.st.ignore')} okButtonProps={{ disabled: !reason.trim(), loading: go.isPending }} onOk={() => go.mutate()}>
      <p style={{ marginTop: 0 }}>{line.narration}</p>
      <label className="field"><span>{t('bank.st.ignoreWhy')}</span><Input value={reason} maxLength={120} onChange={e => setReason(e.target.value)} /></label>
    </Modal>
  )
}

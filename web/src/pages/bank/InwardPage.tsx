import { ExperimentOutlined, RollbackOutlined, UserAddOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Empty, Grid, Input, InputNumber, Modal, Radio, Segmented, Select, Skeleton, Space, Tag } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberSummary } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberHitLine } from '../../components/MemberSearch'
import { useErrorText, useLocalName } from '../../i18n'
import { MEMBER_SEARCH_MIN, useMemberSearch } from '../../lib/memberSearch'
import { newKey } from '../../lib/money'
import { BankModeBanner } from './common'
import { rs, useBankSummary } from './money'
import { BankSectionTabs } from './sections'
import { INWARD_COLOR, type Inward, type InwardList, type MemberBankInfo } from './types'

const VIEWS = ['ALL', 'UNMATCHED', 'PENDING', 'CREDITED'] as const

/**
 * Money members paid to their virtual account numbers by UPI, IMPS, NEFT or RTGS, credited to their savings on its own.
 * Money for a number that is not ours waits here for the manager to place it or send it back.
 */
export default function InwardPage() {
  const { t } = useTranslation()
  const phone = !Grid.useBreakpoint().md
  const summary = useBankSummary().data
  const [view, setView] = useState<(typeof VIEWS)[number]>('ALL')
  const list = useQuery({ queryKey: ['bank', 'inward', view], queryFn: () => api<InwardList>(`/bank/inward?${view === 'ALL' ? '' : `status=${view}`}`) })
  const d = list.data
  return (
    <div className="page page-wide">
      <BankSectionTabs />
      <h1 className="page-title">{t('bank.in.title')}</h1>
      <BankModeBanner />
      <p className="muted" style={{ marginTop: 0 }}>{t('bank.in.intro')}</p>
      {summary?.mode === 'SIMULATE' && <Practice />}
      {d && (
        <div className="report-kpis">
          <div className="good"><span>{t('bank.in.today')}</span><strong className="num">{rs(d.today)}</strong></div>
          <div className={d.unmatched > 0 ? 'warn' : ''}><span>{t('bank.in.toPlace')}</span><strong className="num">{d.unmatched} · {rs(d.unmatchedAmount)}</strong></div>
          {d.pending > 0 && <div className="warn"><span>{t('bank.in.waiting')}</span><strong className="num">{d.pending}</strong></div>}
        </div>
      )}
      <div className="fd-filters">
        {phone
          ? <Select value={view} onChange={setView} style={{ minWidth: 200 }} options={VIEWS.map(v => ({ value: v, label: t(`bank.in.view.${v}`) }))} />
          : <Segmented value={view} onChange={v => setView(v as typeof view)} options={VIEWS.map(v => ({ value: v, label: t(`bank.in.view.${v}`) }))} />}
      </div>
      {list.isLoading ? <Skeleton active /> : !d || d.items.length === 0 ? <Empty description={t('bank.in.none')} /> : (
        <div className="cheque-list">{d.items.map(i => <InwardRow key={i.id} i={i} />)}</div>
      )}
    </div>
  )
}

function InwardRow({ i }: { i: Inward }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const { can } = useSession()
  const [placing, setPlacing] = useState(false)
  const [returning, setReturning] = useState(false)
  return (
    <div className={`cheque-row st-${i.status === 'UNMATCHED' ? 'RECEIVED' : i.status === 'PENDING' ? 'DEPOSITED' : i.status === 'RETURNED' ? 'RETURNED' : 'CLEARED'}`}>
      <div className="cheque-main">
        <div className="cheque-amount num">{rs(i.amount)}</div>
        <div>
          {i.mode} · {t('bank.in.to')} <strong className="num">{i.van}</strong>
          {i.memberId && <> · <Link to={`/members/${i.memberId}?tab=bank`}>{name(i.memberName ?? '', i.memberNameKn)}</Link> <span className="num muted">{i.memberNo}</span></>}
        </div>
        <div className="muted small">
          {t('bank.in.from', { who: i.payerName ?? '—' })}{i.payerAccount && <> · <span className="num">{i.payerAccount}</span></>}{i.payerIfsc && <> · <span className="num">{i.payerIfsc}</span></>}
        </div>
        <div className="muted small cheque-trail">
          {dayjs(i.receivedAt).format('DD-MM-YYYY hh:mm A')} · UTR <span className="num">{i.utr}</span>
          {i.voucherNo && <> · <Link className="num" to={`/books/vouchers/${i.voucherId}`}>{i.voucherNo}</Link></>}
          {i.sbAccountNo && <> · {t('bank.in.creditedTo', { sb: i.sbAccountNo })}</>}
          {i.placedVoucherNo && <> · {t('bank.in.placedBy', { who: i.placedBy })} <span className="num">{i.placedVoucherNo}</span></>}
          {i.note && <> · {i.note}</>}
        </div>
        {i.status === 'PENDING' && <div className="small muted" style={{ marginTop: 4 }}>{t('bank.in.pendingHint')}</div>}
      </div>
      <div className="cheque-side">
        <Tag color={INWARD_COLOR[i.status]}>{t(`bank.in.st.${i.status}`)}</Tag>
        {i.status === 'UNMATCHED' && can('txn.approve') && (
          <Space wrap size={6}>
            <Button size="small" type="primary" icon={<UserAddOutlined />} onClick={() => setPlacing(true)}>{t('bank.in.place')}</Button>
            <Button size="small" icon={<RollbackOutlined />} onClick={() => setReturning(true)}>{t('bank.in.sendBack')}</Button>
          </Space>
        )}
      </div>
      {placing && <PlaceModal i={i} onDone={() => setPlacing(false)} />}
      {returning && <ReturnModal i={i} onDone={() => setReturning(false)} />}
    </div>
  )
}

function PlaceModal({ i, onDone }: { i: Inward; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const [member, setMember] = useState<MemberSummary | null>(null)
  const found = useMemberSearch(text, 8)
  const [key] = useState(() => newKey('bankplace'))
  const go = useMutation({
    mutationFn: () => api(`/bank/inward/${i.id}/place`, { body: { memberId: member!.id, idempotencyKey: key } }),
    onSuccess: () => { message.success(t('bank.in.placedOk')); void qc.invalidateQueries({ queryKey: ['bank'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  const hits = text.trim().length >= MEMBER_SEARCH_MIN ? (found.data?.items ?? []).filter(m => m.status === 'ACTIVE' && m.savingsAccountNo) : []
  return (
    <Modal open onCancel={onDone} title={t('bank.in.placeTitle', { amount: rs(i.amount) })} okText={t('bank.in.place')}
      okButtonProps={{ disabled: !member, loading: go.isPending }} onOk={() => go.mutate()}>
      <p className="muted small" style={{ marginTop: 0 }}>{t('bank.in.placeHint', { payer: i.payerName ?? '—', van: i.van })}</p>
      <Select showSearch filterOption={false} style={{ width: '100%' }} placeholder={t('msearch.placeholder')} onSearch={setText}
        value={member?.id} onChange={id => setMember(hits.find(h => h.id === id) ?? null)} loading={found.isFetching}
        notFoundContent={text.trim().length < MEMBER_SEARCH_MIN ? t('msearch.typeMore') : t('fd.noMemberFound')}
        options={hits.map(h => ({ value: h.id, label: <MemberHitLine m={h} />, title: h.nameEn }))} optionLabelProp="title" />
      {member && <p className="small" style={{ marginTop: 8 }}>{t('bank.in.willCredit', { sb: member.savingsAccountNo })}</p>}
    </Modal>
  )
}

function ReturnModal({ i, onDone }: { i: Inward; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [reason, setReason] = useState('')
  const [key] = useState(() => newKey('bankret'))
  const go = useMutation({
    mutationFn: () => api(`/bank/inward/${i.id}/return`, { body: { reason, idempotencyKey: key } }),
    onSuccess: () => { message.success(t('bank.in.returnedOk')); void qc.invalidateQueries({ queryKey: ['bank'] }); onDone() },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open onCancel={onDone} title={t('bank.in.returnTitle', { amount: rs(i.amount) })} okText={t('bank.in.sendBack')}
      okButtonProps={{ disabled: !reason.trim(), loading: go.isPending }} onOk={() => go.mutate()}>
      <p className="muted small" style={{ marginTop: 0 }}>{t('bank.in.returnHint')}</p>
      <label className="field"><span>{t('bank.in.returnWhy')}</span><Input value={reason} maxLength={200} onChange={e => setReason(e.target.value)} /></label>
    </Modal>
  )
}

/** Simulation only: make up a member paying from their phone, or money for a wrong number, to practise the steps. */
function Practice() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const [text, setText] = useState('')
  const [member, setMember] = useState<MemberSummary | null>(null)
  const [amount, setAmount] = useState<number | null>(500)
  const [mode, setMode] = useState('UPI')
  const found = useMemberSearch(text, 8)
  const hits = text.trim().length >= MEMBER_SEARCH_MIN ? (found.data?.items ?? []) : []
  const van = useQuery({ queryKey: ['member', String(member?.id), 'bank'], queryFn: () => api<MemberBankInfo>(`/members/${member!.id}/bank-accounts`), enabled: !!member })
  const pay = useMutation({
    mutationFn: () => api<{ accepted: boolean; reason: string | null; credit: Inward | null }>('/bank/simulate/credit', { body: { van: van.data!.van, amount, mode, payerName: null } }),
    onSuccess: r => {
      void qc.invalidateQueries({ queryKey: ['bank'] }); void qc.invalidateQueries({ queryKey: ['member'] })
      if (r.accepted) message.success(t('bank.in.simOk', { status: t(`bank.in.st.${r.credit?.status}`) }))
      else message.warning(t('bank.in.simRefused', { reason: r.reason }))
    },
    onError: e => message.error(errorText(e)),
  })
  const stray = useMutation({
    mutationFn: () => api<Inward>('/bank/simulate/unknown-credit', { body: { amount: amount ?? 500 } }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['bank'] }); message.info(t('bank.in.simStray')) },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Card size="small" className="practice-card" style={{ marginBottom: 12 }}
      title={<><ExperimentOutlined /> {t('bank.in.practice')}</>}>
      <div className="form-row">
        <label className="field"><span>{t('bank.in.whoPays')}</span>
          <Select showSearch filterOption={false} style={{ width: '100%' }} placeholder={t('msearch.placeholder')} onSearch={setText}
            value={member?.id} onChange={id => setMember(hits.find(h => h.id === id) ?? null)} loading={found.isFetching}
            notFoundContent={text.trim().length < MEMBER_SEARCH_MIN ? t('msearch.typeMore') : t('fd.noMemberFound')}
            options={hits.map(h => ({ value: h.id, label: <MemberHitLine m={h} />, title: h.nameEn }))} optionLabelProp="title" /></label>
        <label className="field"><span>{t('bank.pay.amount')}</span>
          <InputNumber min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%' }} /></label>
      </div>
      <Radio.Group value={mode} onChange={e => setMode(e.target.value)} optionType="button" options={['UPI', 'IMPS', 'NEFT', 'RTGS']} />
      {van.data && <span className="muted small" style={{ marginLeft: 12 }}>{t('bank.in.paysTo', { van: van.data.van })}</span>}
      <div style={{ marginTop: 12, display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <Button type="primary" disabled={!van.data || !amount} loading={pay.isPending} onClick={() => pay.mutate()}>{t('bank.in.simPay')}</Button>
        <Button disabled={!amount} loading={stray.isPending} onClick={() => stray.mutate()}>{t('bank.in.simUnknown')}</Button>
      </div>
    </Card>
  )
}

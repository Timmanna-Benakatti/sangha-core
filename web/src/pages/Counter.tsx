import { PrinterOutlined, SearchOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, AutoComplete, Button, Card, Grid, Descriptions, Empty, Input, Result, Segmented, Space, Table, Typography, type InputRef } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { MemberHitLine } from '../components/MemberSearch'
import { MEMBER_SEARCH_MIN, useDebounced, useMemberSearch } from '../lib/memberSearch'
import { useSearchParams } from 'react-router-dom'
import { api } from '../api/client'
import { useBranchSession } from '../api/queries'
import type { Account, StatementLine, TxnResult } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'
import { amountInWords, formatMoney, fromPaise, newKey, toPaise } from '../lib/money'

type Mode = 'deposit' | 'withdraw'

interface Done { result: TxnResult; mode: Mode; amount: string; account: Account; at: string }

export default function Counter() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { modal, message } = App.useApp()
  const phone = !Grid.useBreakpoint().md
  const qc = useQueryClient()
  const { auth, branch } = useSession()
  const session = useBranchSession()
  const [params, setParams] = useSearchParams()

  const [lookup, setLookup] = useState(params.get('account') ?? '')
  const accountNo = params.get('account')?.toUpperCase() ?? ''
  const [mode, setMode] = useState<Mode>(params.get('mode') === 'withdraw' ? 'withdraw' : 'deposit')
  const [amountText, setAmountText] = useState('')
  const [narration, setNarration] = useState('')
  const [done, setDone] = useState<Done | null>(null)
  // One key per attempt: a double click or a retry after a timeout cannot post twice
  const [attemptKey, setAttemptKey] = useState(() => newKey('ctr'))
  const lookupRef = useRef<InputRef>(null)
  const amountRef = useRef<InputRef>(null)

  const account = useQuery({
    queryKey: ['account', accountNo],
    queryFn: () => api<Account>(`/accounts/${encodeURIComponent(accountNo)}`),
    enabled: !!accountNo,
  })
  const statement = useQuery({
    queryKey: ['statement', accountNo],
    queryFn: () => api<StatementLine[]>(`/accounts/${encodeURIComponent(accountNo)}/statement`),
    enabled: !!accountNo && account.isSuccess,
  })

  useEffect(() => { if (account.isSuccess) amountRef.current?.focus() }, [account.isSuccess, accountNo])

  const paise = toPaise(amountText)
  const words = paise ? amountInWords(paise) : ''
  const dayOpen = session.data?.day?.state === 'OPEN'
  const acct = account.data
  const isSavings = acct?.productKind === 'SAVINGS'
  const overAvailable = mode === 'withdraw' && acct && paise !== null && paise > (toPaise(acct.availableBalance) ?? 0)

  const post = useMutation({
    mutationFn: () => api<TxnResult>(`/accounts/${encodeURIComponent(accountNo)}/${mode === 'deposit' ? 'deposits' : 'withdrawals'}`, {
      body: { amount: fromPaise(paise!), narration: narration || undefined, idempotencyKey: attemptKey },
    }),
    onSuccess: result => {
      setDone({ result, mode, amount: fromPaise(paise!), account: acct!, at: `${dayjs(session.data?.day?.businessDate).format('DD MMM YYYY')}, ${dayjs().format('hh:mm A')}` })
      void qc.invalidateQueries({ queryKey: ['account', accountNo] })
      void qc.invalidateQueries({ queryKey: ['statement', accountNo] })
      void qc.invalidateQueries({ queryKey: ['drawer'] })
      void qc.invalidateQueries({ queryKey: ['approvals'] })
    },
  })

  // Just the digits of a savings account ("13") stand for this branch's SB-KLD-000013
  const branchCode = session.data?.branch?.code ?? branch?.code ?? ''
  const shorthand = (v: string) => /^\d{1,6}$/.test(v) && branchCode ? `SB-${branchCode}-${v.padStart(6, '0')}` : null
  const typed = lookup.trim()
  const found = useMemberSearch(/^\d{1,2}$/.test(typed) ? '' : typed, 8)
  const hits = typed.length >= MEMBER_SEARCH_MIN ? (found.data?.items ?? []) : []
  // Offer the short number only when that account exists, with the holder's name to confirm it
  const quickNo = shorthand(useDebounced(typed, 200))
  const quickAcct = useQuery({
    queryKey: ['account', quickNo], queryFn: () => api<Account>(`/accounts/${encodeURIComponent(quickNo!)}`),
    enabled: !!quickNo, retry: false, staleTime: 30_000,
  })
  const quick = quickNo && quickAcct.data && quickNo === shorthand(typed) ? quickAcct.data : null
  const options = [
    ...(quick ? [{
      value: `acct:${quick.accountNo}`,
      label: <div className="counter-hit"><span>{t('counter.openAccount')} <strong className="num">{quick.accountNo}</strong></span><span className="small">{quick.ownerName}</span></div>,
    }] : []),
    ...(hits.length ? [{
      label: t('msearch.members'),
      options: hits.map(m => ({
        value: m.savingsAccountNo ? `acct:${m.savingsAccountNo}` : `none:${m.id}`,
        disabled: !m.savingsAccountNo,
        label: <div className="counter-hit"><MemberHitLine m={m} />
          <span className="num small">{m.savingsAccountNo ?? t('counter.noSavings')}</span></div>,
      })),
    }] : []),
  ]
  const open = (accountNo: string) => { setLookup(accountNo); setParams({ account: accountNo }) }
  const find = () => {
    const v = typed.toUpperCase()
    if (!v) return
    // A full or short account number opens it; anything else is a name to pick from the list
    if (/^[A-Z]{2,3}-/.test(v)) open(v)
    else if (shorthand(v) && (quick || !hits.length)) open(shorthand(v)!)
    else if (hits.length === 1 && hits[0].savingsAccountNo) open(hits[0].savingsAccountNo)
    else message.info(typed.length < MEMBER_SEARCH_MIN ? t('msearch.typeMore') : t('counter.pickFromList'))
  }

  const nextCustomer = () => {
    setDone(null); setAmountText(''); setNarration(''); setLookup(''); setParams({})
    setAttemptKey(newKey('ctr')); post.reset()
    setTimeout(() => lookupRef.current?.focus(), 0)
  }

  const confirm = () => {
    if (!acct || !paise) return
    modal.confirm({
      title: mode === 'deposit' ? t('counter.deposit') : t('counter.withdraw'),
      content: t(mode === 'deposit' ? 'counter.confirmDeposit' : 'counter.confirmWithdraw', {
        amount: `₹ ${formatMoney(fromPaise(paise))}`, name: acct.ownerName,
      }),
      okText: mode === 'deposit' ? t('counter.deposit') : t('counter.withdraw'),
      cancelText: t('common.cancel'),
      autoFocusButton: 'ok',
      onOk: () => post.mutateAsync().catch(() => undefined),
    })
  }

  const columns = useMemo(() => [
    { title: t('common.date'), dataIndex: 'businessDate', render: (d: string) => dayjs(d).format('DD MMM'), width: 80 },
    { title: t('common.narration'), dataIndex: 'eventCode', render: (e: string, r: StatementLine) => t(`events.${e}`, { defaultValue: r.narration ?? e }) },
    { title: t('common.debit'), dataIndex: 'debit', align: 'right' as const, render: (v: string) => <Money value={v} tone="dr" /> },
    { title: t('common.credit'), dataIndex: 'credit', align: 'right' as const, render: (v: string) => <Money value={v} tone="cr" /> },
    { title: t('common.balance'), dataIndex: 'balance', align: 'right' as const, render: (v: string) => <Money value={v} /> },
  ], [t])

  if (done) {
    const pending = done.result.status === 'PENDING_APPROVAL'
    return (
      <div className="page" style={{ maxWidth: 640 }}>
        <Card>
          <Result
            status={pending ? 'warning' : 'success'}
            title={pending ? t('counter.pendingApproval') : t('counter.posted', { voucher: done.result.voucherNo })}
            style={{ padding: '8px 0 16px' }}
          />
          <Descriptions column={1} bordered size="middle">
            <Descriptions.Item label={name(auth?.sangha.nameEn, auth?.sangha.nameKn)}>{name(branch?.nameEn, branch?.nameKn)}</Descriptions.Item>
            <Descriptions.Item label={t('reports.voucher')}><span className="num">{done.result.voucherNo ?? '—'}</span></Descriptions.Item>
            <Descriptions.Item label={t('common.date')}>{done.at}</Descriptions.Item>
            <Descriptions.Item label={t('counter.find')}><span className="num">{done.account.accountNo}</span> {done.account.ownerName}</Descriptions.Item>
            <Descriptions.Item label={done.mode === 'deposit' ? t('counter.deposit') : t('counter.withdraw')}>
              <strong><Money value={done.amount} /></strong>
              <div className="muted" style={{ fontStyle: 'italic' }}>{amountInWords(toPaise(done.amount)!)}</div>
            </Descriptions.Item>
            {!pending && <Descriptions.Item label={t('counter.newBalance')}><Money value={done.result.newBalance} /></Descriptions.Item>}
          </Descriptions>
          <Space className="no-print" style={{ marginTop: 20 }}>
            <Button type="primary" size="large" onClick={nextCustomer} autoFocus>{t('counter.another')}</Button>
            {!pending && <Button size="large" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>}
          </Space>
        </Card>
      </div>
    )
  }

  return (
    <div className="page">
      <h1 className="page-title">{t('counter.title')}</h1>
      {!dayOpen && session.isSuccess && <Alert type="warning" showIcon title={t('day.notOpenHint')} style={{ marginBottom: 16 }} />}

      <Space.Compact style={{ width: '100%', maxWidth: 560, marginBottom: 20 }}>
        <AutoComplete
          value={lookup} onChange={setLookup} options={options} style={{ width: '100%' }}
          onSelect={(v: string) => { if (v.startsWith('acct:')) open(v.slice(5)) }}
          popupMatchSelectWidth={phone ? Math.min(window.innerWidth - 32, 480) : 480} defaultActiveFirstOption
          notFoundContent={typed && !quick && typed.length < MEMBER_SEARCH_MIN ? t('msearch.typeMore') : typed.length >= MEMBER_SEARCH_MIN && !found.isFetching ? t('fd.noMemberFound') : null}
        >
          <Input
            ref={lookupRef}
            size="large"
            autoFocus
            aria-label={t('counter.find')}
            placeholder={t('counter.findPlaceholder')}
            onKeyDown={e => { if (e.key === 'Enter' && !document.querySelector('.ant-select-dropdown:not(.ant-select-dropdown-hidden) .ant-select-item-option-active')) find() }}
            spellCheck={false}
          />
        </AutoComplete>
        <Button size="large" type="primary" icon={<SearchOutlined />} onClick={find}>{t('counter.lookup')}</Button>
      </Space.Compact>

      {account.isError && <Alert type="error" showIcon title={errorText(account.error)} style={{ maxWidth: 520 }} />}

      {acct && (
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 500px) minmax(0, 1fr)', gap: 24, alignItems: 'start' }} className="counter-grid">
          <div className="passbook">
            <div className="passbook-head">
              <div>
                <div className="passbook-owner">{acct.ownerName}</div>
                <div className="passbook-acct"><span className="num">{acct.accountNo}</span><br />{name(acct.productNameEn, acct.productNameKn)}</div>
              </div>
              <div>
                <div className="passbook-bal-label">{t('common.balance')}</div>
                <div className="passbook-bal"><Money value={acct.balance} /></div>
              </div>
            </div>
            <div className="passbook-body">
              {!isSavings ? <Alert type="info" showIcon title={t('counter.onlySavings')} /> : (
                <form onSubmit={e => { e.preventDefault(); if (paise && !overAvailable && dayOpen) confirm() }}>
                  <Segmented<Mode>
                    block
                    size="large"
                    value={mode}
                    onChange={m => { setMode(m); setAttemptKey(newKey('ctr')); post.reset() }}
                    options={[{ value: 'deposit', label: t('counter.deposit') }, { value: 'withdraw', label: t('counter.withdraw') }]}
                    style={{ marginBottom: 18 }}
                  />
                  <Input
                    ref={amountRef}
                    className="amount-input"
                    prefix="₹"
                    inputMode="decimal"
                    aria-label={t('common.amount')}
                    placeholder="0.00"
                    value={amountText}
                    status={amountText && paise === null ? 'error' : undefined}
                    onChange={e => { setAmountText(e.target.value); setAttemptKey(newKey('ctr')) }}
                  />
                  <div className="amount-words" aria-live="polite">
                    {amountText && paise === null ? <Typography.Text type="danger">{t('counter.invalidAmount')}</Typography.Text> : words}
                  </div>
                  {mode === 'withdraw' && (
                    <div style={{ marginTop: 10 }}>
                      <span className="muted">{t('counter.available')}: </span>
                      <strong><Money value={acct.availableBalance} /></strong>
                      <span className="muted"> ({t('counter.minNote')})</span>
                    </div>
                  )}
                  {overAvailable && <Alert type="error" showIcon title={t('errors.MIN_BALANCE')} style={{ marginTop: 12 }} />}
                  <Input
                    placeholder={`${t('common.narration')} (${t('common.optional')})`}
                    value={narration}
                    maxLength={200}
                    onChange={e => setNarration(e.target.value)}
                    style={{ marginTop: 16 }}
                  />
                  {post.error && <Alert type="error" showIcon title={errorText(post.error)} style={{ marginTop: 12 }} />}
                  <Button
                    type="primary" size="large" block style={{ marginTop: 18, height: 52, fontSize: 17 }}
                    htmlType="submit"
                    disabled={!paise || !!overAvailable || !dayOpen || acct.status !== 'ACTIVE'}
                    loading={post.isPending}
                  >
                    {mode === 'deposit' ? t('counter.deposit') : t('counter.withdraw')}
                    {paise ? `  ₹ ${formatMoney(fromPaise(paise))}` : ''}
                  </Button>
                </form>
              )}
            </div>
          </div>

          <Card title={t('counter.statement')} size="small">
            {statement.data?.length ? (
              <Table rowKey={r => `${r.voucherId}-${r.voucherNo}`} size="small" pagination={false}
                dataSource={statement.data.slice(-8).reverse()} columns={columns} scroll={{ x: true }} />
            ) : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} />}
          </Card>
        </div>
      )}
    </div>
  )
}

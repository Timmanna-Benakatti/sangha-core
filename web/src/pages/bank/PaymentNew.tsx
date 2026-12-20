import { ArrowLeftOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Radio, Select, Skeleton } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberDetail } from '../../api/types'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey } from '../../lib/money'
import { BankModeBanner } from './common'
import { rs, useBankSummary } from './money'
import { PURPOSES, type BankPayment, type MemberBankInfo } from './types'

/** Prepares a payment from a member's savings to their own verified bank account. Nothing moves until someone else approves it. */
export default function PaymentNew() {
  const { t } = useTranslation()
  const [params, setParams] = useSearchParams()
  const memberId = Number(params.get('member')) || null
  if (!memberId) return <MemberPicker title={t('bank.pay.new')} intro={t('bank.pay.pickIntro')} onPick={id => setParams({ member: String(id) })} />
  return <PaymentForm memberId={memberId} />
}

function PaymentForm({ memberId }: { memberId: number }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { message } = App.useApp()
  const [params] = useSearchParams()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const bank = useQuery({ queryKey: ['member', String(memberId), 'bank'], queryFn: () => api<MemberBankInfo>(`/members/${memberId}/bank-accounts`) })
  const summary = useBankSummary()
  const verified = (bank.data?.accounts ?? []).filter(a => a.status === 'VERIFIED')
  const [accountId, setAccountId] = useState<number | null>(Number(params.get('account')) || null)
  const [amount, setAmount] = useState<number | null>(null)
  const [purpose, setPurpose] = useState<string>('SAVINGS')
  const [narration, setNarration] = useState('')
  const [key] = useState(() => newKey('bankpay'))
  const chosen = accountId ?? verified.find(a => a.isPrimary)?.id ?? verified[0]?.id ?? null
  const save = useMutation({
    mutationFn: () => api<BankPayment>('/bank/payments', { body: { memberId, bankAccountId: chosen, amount, purpose, narration: narration || null, idempotencyKey: key } }),
    onSuccess: () => { message.success(t('bank.pay.preparedOk')); nav('/bank') },
    onError: e => message.error(errorText(e)),
  })
  const m = member.data
  if (!m || bank.isLoading) return <div className="page"><Skeleton active /></div>
  const sb = m.accounts.find(a => a.productKind === 'SAVINGS' && a.status !== 'CLOSED')
  const per = summary.data?.perPaymentLimit
  const over = per != null && (amount ?? 0) > per
  const ok = chosen && (amount ?? 0) > 0 && !over && sb
  return (
    <div className="page" style={{ maxWidth: 760 }}>
      <div className="voucher-actions"><Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button></div>
      <h1 className="page-title">{t('bank.pay.new')}</h1>
      <BankModeBanner />
      <Card size="small" style={{ marginBottom: 12 }}>
        <strong>{name(m.nameEn, m.nameKn)}</strong> <span className="num muted">{m.memberNo}</span>
        {sb && <div className="muted small">{t('bank.pay.fromSb', { sb: sb.accountNo, balance: rs(sb.balance) })}</div>}
      </Card>
      {!sb && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('bank.pay.noSavings')} />}
      {verified.length === 0 ? (
        <Alert type="warning" showIcon title={t('bank.pay.noVerified')}
          action={<Link to={`/members/${memberId}?tab=bank`}>{t('bank.pay.openBankTab')}</Link>} />
      ) : (
        <Card size="small">
          <label className="field"><span>{t('bank.pay.to')}</span>
            <Radio.Group value={chosen} onChange={e => setAccountId(e.target.value)} className="pay-accounts">
              {verified.map(a => (
                <Radio key={a.id} value={a.id}>
                  <strong>{a.nameAtBank ?? a.holderName}</strong> · <span className="num">{a.accountNo}</span> · <span className="num">{a.ifsc}</span>{a.bankName && <> · {a.bankName}</>}
                </Radio>
              ))}
            </Radio.Group></label>
          <div className="form-row">
            <label className="field"><span>{t('bank.pay.amount')}</span>
              <InputNumber min={1} precision={2} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%' }} status={over ? 'error' : undefined} /></label>
            <label className="field"><span>{t('bank.pay.for')}</span>
              <Select value={purpose} onChange={setPurpose} options={PURPOSES.map(p => ({ value: p, label: t(`bank.purpose.${p}`) }))} /></label>
          </div>
          {amount ? <p className="muted small" style={{ marginTop: -4 }}>{amountInWords(Math.round(amount * 100))}</p> : null}
          {over && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={t('bank.pay.overLimit', { limit: rs(per!) })} />}
          <label className="field"><span>{t('bank.pay.narration')}</span>
            <Input value={narration} maxLength={140} placeholder={t('bank.pay.narrationPh')} onChange={e => setNarration(e.target.value)} /></label>
          <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('bank.pay.prepareHint')} />
          <Button type="primary" size="large" disabled={!ok} loading={save.isPending} onClick={() => save.mutate()}>
            {t('bank.pay.prepareOk', { amount: formatMoney((amount ?? 0).toFixed(2)) })}
          </Button>
        </Card>
      )}
    </div>
  )
}

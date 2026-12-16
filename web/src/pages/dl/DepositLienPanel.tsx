import { BankOutlined, LockOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, InputNumber, Modal, Radio } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { DlQuote, DlView } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { useLien } from './lien'

/** The manager lends against a deposit: up to the limit, at the deposit's rate plus the margin, due at its maturity. */
function OpenLoanModal({ deposit, open, onClose }: { deposit: string; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const nav = useNavigate()
  const drawer = useDrawer()
  const quote = useQuery({ queryKey: ['dl', 'quote', deposit], queryFn: () => api<DlQuote>(`/dl/quote?deposit=${deposit}`), enabled: open })
  const q = quote.data
  const [amount, setAmount] = useState<number | null>(null)
  const [to, setTo] = useState<'CASH' | 'SB'>('SB')
  const [key] = useState(() => newKey('dl'))
  const amt = amount ?? (q ? Number(q.eligible) : 0)
  const lend = useMutation({
    mutationFn: () => api<DlView>('/dl', { body: { depositAccountNo: deposit, amount: amt, disburseTo: to, idempotencyKey: key } }),
    onSuccess: r => { message.success(t('dl.openedOk', { no: r.accountNo })); void qc.invalidateQueries({ queryKey: ['dl'] }); onClose(); nav(`/dl/${r.id}`) },
    onError: e => message.error(errorText(e)),
  })
  return (
    <Modal open={open} onCancel={onClose} title={t('dl.openTitle', { no: deposit })} destroyOnHidden
      okText={t('dl.lend', { amount: formatMoney(String(amt)) })}
      okButtonProps={{ loading: lend.isPending, disabled: !q || !!q.problem || amt < Number(q?.minAmount ?? 0) || amt > Number(q?.eligible ?? 0) }} onOk={() => lend.mutate()}>
      {q && (
        <>
          {q.problem && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={q.problem} />}
          <dl className="fd-quote">
            <div><dt>{t('dl.depositBalance')}</dt><dd className="num">₹ {formatMoney(q.depositBalance)}</dd></div>
            <div><dt>{t('dl.canLend', { ltv: Number(q.ltv).toFixed(0) })}</dt><dd className="num"><strong>₹ {formatMoney(q.eligible)}</strong></dd></div>
            <div><dt>{t('dl.rate')}</dt><dd className="num">{Number(q.rate).toFixed(2)}% <span className="muted small">({t('dl.rateRule', { rate: Number(q.depositRate).toFixed(2) })})</span></dd></div>
            <div><dt>{t('dl.dueOn')}</dt><dd className="num">{dayjs(q.dueDate).format('DD-MM-YYYY')}</dd></div>
          </dl>
          <label className="field" style={{ marginTop: 12 }}>
            <span>{t('dl.amount')}</span>
            <InputNumber size="large" min={Number(q.minAmount)} max={Number(q.eligible)} precision={0} step={1000} prefix="₹" value={amt} onChange={setAmount} style={{ width: '100%' }} />
          </label>
          <div className="field-heading" style={{ marginTop: 12 }}>{t('dl.payTo')}</div>
          <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
            options={[{ value: 'SB', label: t('fd.toSb') }, { value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data }]} />
          <p className="muted small" style={{ marginTop: 10 }}>{t('dl.terms', { penal: Number(q.penalRate).toFixed(2) })}</p>
        </>
      )}
    </Modal>
  )
}

/**
 * On a deposit's page: the loan held against it (the lien), or, for the manager, a way to lend against it.
 */
export function DepositLienPanel({ deposit, active, matured }: { deposit: string; active: boolean; matured: boolean }) {
  const { t } = useTranslation()
  const { can } = useSession()
  const lien = useLien(deposit)
  const [open, setOpen] = useState(false)
  if (lien.isLoading) return null
  const l = lien.data
  if (l) {
    return (
      <Alert type="warning" showIcon icon={<LockOutlined />} style={{ marginBottom: 12 }} className="no-print"
        title={<>{t('dl.lienTitle')} <Link to={`/dl/${l.id}`} className="num">{l.accountNo}</Link></>}
        description={t('dl.lienText', { outstanding: formatMoney(l.outstanding), settle: formatMoney(l.toSettle) })} />
    )
  }
  if (!active || matured || !can('loan.sanction')) return null
  return (
    <>
      <div className="no-print" style={{ marginBottom: 12 }}>
        <Button icon={<BankOutlined />} onClick={() => setOpen(true)}>{t('dl.lendAgainst')}</Button>
      </div>
      <OpenLoanModal deposit={deposit} open={open} onClose={() => setOpen(false)} />
    </>
  )
}

/** In a deposit's closing window: the loan that will be taken from the proceeds first. */
export function LienDeduction({ deposit, payable }: { deposit: string; payable: number }) {
  const { t } = useTranslation()
  const lien = useLien(deposit)
  const l = lien.data
  if (!l) return null
  const net = payable - Number(l.toSettle)
  return (
    <>
      <div><dt>{t('dl.settleLoan', { no: l.accountNo })}</dt><dd className="num debit">− ₹ {formatMoney(l.toSettle)}</dd></div>
      <div className="big"><dt>{t('dl.toMember')}</dt><dd className="num">₹ {formatMoney(net.toFixed(2))}</dd></div>
      {net < 0 && <Alert type="error" showIcon title={t('dl.notCovered')} />}
    </>
  )
}

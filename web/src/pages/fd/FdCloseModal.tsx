import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, InputNumber, Modal, Radio, Select, Skeleton } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer, useFdSchemes } from '../../api/queries'
import type { FdCloseResult, FdClosureQuote, FdView } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import { LienDeduction } from '../dl/DepositLienPanel'

/** Closing an FD: what today pays, where it goes (savings, cash, or a renewal), and doing it. */
export function FdCloseModal({ f, open, onClose }: { f: FdView; open: boolean; onClose: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const drawer = useDrawer()
  const schemes = useFdSchemes()
  const [to, setTo] = useState<'SB' | 'CASH' | 'RENEW'>('SB')
  const [renewCode, setRenewCode] = useState<string | null>(null)
  const [renewMonths, setRenewMonths] = useState<number | null>(12)
  const [key, setKey] = useState(() => newKey('fdclose'))
  const quote = useQuery({
    queryKey: ['fd-closure', f.accountNo], queryFn: () => api<FdClosureQuote>(`/fd/${f.accountNo}/closure`),
    enabled: open && f.status === 'ACTIVE',
  })
  const q = quote.data
  const renewScheme = schemes.data?.find(x => x.code === (renewCode ?? f.schemeCode))
  const fixedPeriod = !!renewScheme && renewScheme.minDays === renewScheme.maxDays

  const close = useMutation({
    mutationFn: () => api<FdCloseResult>(`/fd/${f.accountNo}/close`, {
      body: {
        to, renewSchemeCode: to === 'RENEW' ? renewCode ?? f.schemeCode : null,
        renewMonths: to === 'RENEW' && !fixedPeriod ? renewMonths : null, renewDays: null, idempotencyKey: key,
      },
    }),
    onSuccess: r => {
      onClose(); setKey(newKey('fdclose')); setTo('SB'); setRenewCode(null)
      void qc.invalidateQueries({ queryKey: ['fd'] }); void qc.invalidateQueries({ queryKey: ['fd-closure'] }); void qc.invalidateQueries({ queryKey: ['member'] })
      message.success(r.newAccountNo ? t('fd.renewedOk', { no: r.newAccountNo }) : t('fd.closedOk', { amount: formatMoney(r.payable) }))
      if (r.newAccountNo) nav(`/fd/${r.newAccountNo}`)
    },
    onError: e => message.error(errorText(e)),
  })

  return (
    <Modal open={open && f.status === 'ACTIVE'} onCancel={onClose} title={t('fd.closeTitle', { no: f.accountNo })} width={560}
      okText={to === 'RENEW' ? t('fd.renew') : t('fd.closeAndPay')} okButtonProps={{ danger: q?.type === 'PREMATURE', disabled: !q?.allowed, loading: close.isPending }}
      onOk={() => close.mutate()}>
      {quote.isLoading && <Skeleton active />}
      {quote.isError && <Alert type="error" showIcon title={errorText(quote.error)} />}
      {q && (
        <>
          {q.type === 'PREMATURE' && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('fd.earlyTitle')}
            description={t(q.rateBasis === 'SAVINGS' ? 'fd.earlySavings' : 'fd.earlyHeld', { days: q.daysHeld })} />}
          {q.blocker && <Alert type="error" showIcon style={{ marginBottom: 12 }} title={q.blocker} />}
          <dl className="fd-quote">
            <div><dt>{t('fd.principal')}</dt><dd className="num">₹ {formatMoney(q.principal)}</dd></div>
            <div><dt>{t('fd.rateApplied')}</dt><dd className="num">{Number(q.rateApplied).toFixed(2)}%</dd></div>
            <div><dt>{t('fd.interestEarned')}</dt><dd className="num">₹ {formatMoney(q.interestEarned)}</dd></div>
            {Number(q.interestPaid) > 0 && <div><dt>{t('fd.alreadyPaid')}</dt><dd className="num">− ₹ {formatMoney(q.interestPaid)}</dd></div>}
            <div className="big"><dt>{t('fd.payable')}</dt><dd className="num">₹ {formatMoney(q.payable)}</dd></div>
            <LienDeduction deposit={f.accountNo} payable={Number(q.payable)} />
          </dl>
          <div className="field-heading" style={{ marginTop: 12 }}>{t('fd.payTo')}</div>
          <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
            options={[
              { value: 'SB', label: t('fd.toSb') },
              { value: 'CASH', label: t('fd.toCash'), disabled: !drawer.data },
              { value: 'RENEW', label: t('fd.toRenew'), disabled: q.type !== 'MATURITY' },
            ]} />
          {to === 'RENEW' && (
            <div className="form-row" style={{ marginTop: 12 }}>
              <Select value={renewCode ?? f.schemeCode} onChange={setRenewCode} aria-label={t('fd.scheme')}
                options={(schemes.data ?? []).filter(s => s.isActive).map(s => ({ value: s.code, label: `${name(s.nameEn, s.nameKn)} · ${Number(s.rate).toFixed(2)}%` }))} />
              {renewScheme && !fixedPeriod
                ? <InputNumber min={1} value={renewMonths} onChange={setRenewMonths} addonAfter={t('fd.unitMonths')} aria-label={t('fd.period')} />
                : <span className="muted">{renewScheme ? t('fd.days', { count: renewScheme.minDays }) : ''}</span>}
            </div>
          )}
          {q.type === 'MATURITY' && to !== 'RENEW' && <p className="muted small" style={{ marginTop: 8 }}>{t('fd.renewHint')}</p>}
        </>
      )}
    </Modal>
  )
}

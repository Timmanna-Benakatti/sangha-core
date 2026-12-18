import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, InputNumber, Modal, Skeleton } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer } from '../../api/queries'
import type { MemberDetail } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey } from '../../lib/money'

interface Info { minOpening: string | number; canOpen: boolean; reason: string | null }
interface Opened { accountNo: string; voucherId: number; voucherNo: string; amount: string }

/** Opens a savings account for a member admitted without one: opening deposit in cash, then the receipt. */
export function OpenSavingsModal({ m, onClose }: { m: MemberDetail; onClose: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { message } = App.useApp()
  const drawer = useDrawer()
  const info = useQuery({ queryKey: ['member', String(m.id), 'savings-open'], queryFn: () => api<Info>(`/members/${m.id}/savings`) })
  const min = Number(info.data?.minOpening ?? 0)
  const [amount, setAmount] = useState<number | null>(null)
  const value = amount ?? (min || null)
  const [key] = useState(() => newKey('sbopen'))
  const open = useMutation({
    mutationFn: () => api<Opened>(`/members/${m.id}/savings`, { body: { openingDeposit: value, idempotencyKey: key } }),
    onSuccess: r => {
      message.success(t('member.sbOpen.done', { account: r.accountNo }))
      void qc.invalidateQueries({ queryKey: ['member', String(m.id)] })
      nav(`/vouchers/${r.voucherId}`)
    },
    onError: e => message.error(errorText(e)),
  })
  const tooLow = value != null && value < min
  return (
    <Modal open onCancel={onClose} title={t('member.sbOpen.title')} okText={t('member.sbOpen.ok', { amount: formatMoney((value ?? 0).toFixed(2)) })}
      okButtonProps={{ disabled: !info.data?.canOpen || !drawer.data || !value || tooLow, loading: open.isPending }} onOk={() => open.mutate()}>
      {info.isLoading ? <Skeleton active /> : (
        <>
          <p style={{ marginTop: 0 }}><strong>{name(m.nameEn, m.nameKn)}</strong> <span className="num muted">{m.memberNo}</span></p>
          {!drawer.isLoading && !drawer.data && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('member.sbOpen.noDrawer')} />}
          <label className="field"><span>{t('member.sbOpen.deposit')}</span>
            <InputNumber autoFocus min={0} precision={2} prefix="₹" value={value} onChange={setAmount} style={{ width: 200 }} status={tooLow ? 'error' : undefined} /></label>
          {value ? <p className="muted small" style={{ marginTop: -4 }}>{amountInWords(Math.round(value * 100))}</p> : null}
          <p className="muted small">{t('member.sbOpen.hint', { min: formatMoney(min.toFixed(2)) })}</p>
        </>
      )}
    </Modal>
  )
}

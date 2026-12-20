import { CheckCircleOutlined, DeleteOutlined, PlusOutlined, SafetyCertificateOutlined, SendOutlined, StarOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, Input, Modal, Popconfirm, Skeleton, Space, Tag, Typography } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText } from '../../i18n'
import { ACCOUNT_COLOR, type BankSummary, type MemberBankAccount, type MemberBankInfo } from '../bank/types'

/**
 * The member's own bank accounts (where the sangha pays them) and their virtual account number (how they pay the sangha
 * from any bank or UPI app). A payment goes only to an account the bank has confirmed (penny drop).
 */
export function BankTab({ m }: { m: MemberDetail }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { message } = App.useApp()
  const { can } = useSession()
  const qc = useQueryClient()
  const summary = useQuery({ queryKey: ['bank', 'summary'], queryFn: () => api<BankSummary>('/bank/summary') })
  const info = useQuery({ queryKey: ['member', String(m.id), 'bank'], queryFn: () => api<MemberBankInfo>(`/members/${m.id}/bank-accounts`) })
  const [adding, setAdding] = useState(false)
  const refresh = () => void qc.invalidateQueries({ queryKey: ['member', String(m.id), 'bank'] })
  const act = useMutation({
    mutationFn: ({ id, what }: { id: number; what: 'verify' | 'accept-name' | 'primary' | 'remove' }) =>
      what === 'remove' ? api(`/bank-accounts/${id}`, { method: 'DELETE' }) : api<MemberBankAccount>(`/bank-accounts/${id}/${what}`, { method: 'POST' }),
    onSuccess: (r, v) => {
      refresh()
      if (v.what === 'verify') {
        const a = r as MemberBankAccount
        if (a.status === 'VERIFIED') message.success(t('bank.acct.verifiedOk', { name: a.nameAtBank }))
        else if (a.status === 'MISMATCH') message.warning(t('bank.acct.mismatchMsg', { name: a.nameAtBank }))
        else message.error(t('bank.acct.invalidMsg'))
      }
    },
    onError: e => message.error(errorText(e)),
  })
  if (info.isLoading || !info.data) return <Skeleton active />
  const off = summary.data?.mode === 'OFF'
  const { van, sanghaIfsc, accounts } = info.data
  return (
    <div className="bank-tab">
      {off && <Alert type="info" showIcon style={{ marginBottom: 12 }} title={t('bank.acct.off')} />}
      <Card size="small" className="van-card" style={{ marginBottom: 12 }}>
        <div className="van-head">{t('bank.acct.payIn')}</div>
        <div className="van-grid">
          <div><span className="muted small">{t('bank.acct.van')}</span>
            <Typography.Text strong className="num van-no" copyable={{ text: van }}>{van}</Typography.Text></div>
          <div><span className="muted small">IFSC</span><strong className="num">{sanghaIfsc ?? '—'}</strong></div>
          <div><span className="muted small">{t('bank.acct.payee')}</span><strong>{t('bank.acct.payeeName')}</strong></div>
        </div>
        <p className="muted small" style={{ margin: '8px 0 0' }}>{t('bank.acct.payInHint')}</p>
      </Card>
      <div className="voucher-actions">
        <h3 style={{ margin: 0, flex: 1 }}>{t('bank.acct.title')}</h3>
        {can('txn.post') && <Button icon={<PlusOutlined />} onClick={() => setAdding(true)}>{t('bank.acct.add')}</Button>}
      </div>
      {accounts.length === 0 ? <Empty description={t('bank.acct.none')} /> : (
        <div className="cheque-list">
          {accounts.map(a => (
            <div key={a.id} className="cheque-row">
              <div className="cheque-main">
                <div>
                  <strong className="num">{a.accountNo}</strong> · <span className="num">{a.ifsc}</span>{a.bankName && <> · {a.bankName}</>}
                  {a.isPrimary && <Tag color="blue" style={{ marginLeft: 8 }}>{t('bank.acct.primary')}</Tag>}
                </div>
                <div className="muted small">
                  {t('bank.acct.holder')}: {a.holderName}
                  {a.nameAtBank && <> · {t('bank.acct.atBank')}: <strong>{a.nameAtBank}</strong></>}
                  {a.verifiedAt && <> · {t('bank.acct.checkedOn', { date: dayjs(a.verifiedAt).format('DD-MM-YYYY') })}</>}
                </div>
                {a.status === 'MISMATCH' && <Alert type="warning" showIcon style={{ marginTop: 8 }} title={t('bank.acct.mismatch', { given: a.holderName, atBank: a.nameAtBank })} />}
              </div>
              <div className="cheque-side">
                <Tag color={ACCOUNT_COLOR[a.status]}>{t(`bank.acct.st.${a.status}`)}</Tag>
                <Space wrap size={6}>
                  {a.status === 'VERIFIED' && can('txn.post') && !off &&
                    <Button size="small" type="primary" icon={<SendOutlined />} onClick={() => nav(`/bank/pay/new?member=${m.id}&account=${a.id}`)}>{t('bank.acct.pay')}</Button>}
                  {a.status !== 'VERIFIED' && can('txn.post') && !off &&
                    <Button size="small" icon={<SafetyCertificateOutlined />} loading={act.isPending && act.variables?.id === a.id && act.variables.what === 'verify'}
                      onClick={() => act.mutate({ id: a.id, what: 'verify' })}>{t('bank.acct.verify')}</Button>}
                  {a.status === 'MISMATCH' && can('txn.approve') &&
                    <Popconfirm title={t('bank.acct.acceptQ', { name: a.nameAtBank })} okText={t('bank.acct.accept')} onConfirm={() => act.mutate({ id: a.id, what: 'accept-name' })}>
                      <Button size="small" icon={<CheckCircleOutlined />}>{t('bank.acct.accept')}</Button></Popconfirm>}
                  {!a.isPrimary && a.status === 'VERIFIED' && can('txn.post') &&
                    <Button size="small" icon={<StarOutlined />} onClick={() => act.mutate({ id: a.id, what: 'primary' })}>{t('bank.acct.makePrimary')}</Button>}
                  {can('txn.post') &&
                    <Popconfirm title={t('bank.acct.removeQ')} okText={t('bank.acct.remove')} okButtonProps={{ danger: true }} onConfirm={() => act.mutate({ id: a.id, what: 'remove' })}>
                      <Button size="small" danger type="text" icon={<DeleteOutlined />} aria-label={t('bank.acct.remove')} /></Popconfirm>}
                </Space>
              </div>
            </div>
          ))}
        </div>
      )}
      {adding && <AddAccount memberId={m.id} defaultName={m.nameEn} onDone={() => { setAdding(false); refresh() }} />}
    </div>
  )
}

function AddAccount({ memberId, defaultName, onDone }: { memberId: number; defaultName: string; onDone: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const [accountNo, setAccountNo] = useState('')
  const [again, setAgain] = useState('')
  const [ifsc, setIfsc] = useState('')
  const [holder, setHolder] = useState(defaultName)
  const [bank, setBank] = useState('')
  const add = useMutation({
    mutationFn: () => api<MemberBankAccount>(`/members/${memberId}/bank-accounts`, { body: { accountNo, ifsc, holderName: holder, bankName: bank || null } }),
    onSuccess: () => { message.success(t('bank.acct.added')); onDone() },
    onError: e => message.error(errorText(e)),
  })
  const ifscOk = /^[A-Z]{4}0[A-Z0-9]{6}$/.test(ifsc)
  const mismatch = again.length > 0 && again !== accountNo
  const ok = accountNo.length >= 9 && again === accountNo && ifscOk && holder.trim()
  return (
    <Modal open onCancel={onDone} title={t('bank.acct.addTitle')} okText={t('bank.acct.add')} okButtonProps={{ disabled: !ok, loading: add.isPending }} onOk={() => add.mutate()}>
      <label className="field"><span>{t('bank.acct.accountNo')}</span>
        <Input className="num" inputMode="numeric" maxLength={18} value={accountNo} onChange={e => setAccountNo(e.target.value.replace(/\D/g, ''))} /></label>
      <label className="field"><span>{t('bank.acct.again')}</span>
        <Input className="num" inputMode="numeric" maxLength={18} value={again} status={mismatch ? 'error' : undefined}
          onChange={e => setAgain(e.target.value.replace(/\D/g, ''))} onPaste={e => e.preventDefault()} /></label>
      {mismatch && <p className="small" style={{ color: 'var(--ant-color-error, #C8574B)', marginTop: -6 }}>{t('bank.acct.notSame')}</p>}
      <div className="form-row">
        <label className="field"><span>IFSC</span>
          <Input className="num" maxLength={11} value={ifsc} status={ifsc.length === 11 && !ifscOk ? 'error' : undefined} placeholder="SBIN0001234"
            onChange={e => setIfsc(e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, ''))} /></label>
        <label className="field"><span>{t('bank.acct.bankName')}</span>
          <Input value={bank} maxLength={80} placeholder={t('bank.acct.bankPh')} onChange={e => setBank(e.target.value)} /></label>
      </div>
      <label className="field"><span>{t('bank.acct.holder')}</span><Input value={holder} maxLength={120} onChange={e => setHolder(e.target.value)} /></label>
      <p className="muted small">{t('bank.acct.addHint')}</p>
    </Modal>
  )
}

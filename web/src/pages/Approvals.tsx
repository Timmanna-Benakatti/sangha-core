import { useMutation, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Empty, Grid, Input, List, Space, Tag, Typography } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { api } from '../api/client'
import { useApprovals } from '../api/queries'
import type { Approval, TxnResult } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'
import { amountInWords, formatMoney, toPaise } from '../lib/money'
import { ApprovalGoldPhotos } from './gold/GoldPhotos'

export default function Approvals() {
  const screens = Grid.useBreakpoint()
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const errorText = useErrorText()
  const name = useLocalName()
  const qc = useQueryClient()
  const { can } = useSession()
  const approvals = useApprovals()
  const canApprove = can('txn.approve')

  const refresh = () => {
    void qc.invalidateQueries({ queryKey: ['approvals'] })
    void qc.invalidateQueries({ queryKey: ['account'] })
  }
  const approve = useMutation({
    mutationFn: (id: number) => api<TxnResult>(`/approvals/${id}/approve`, { method: 'POST' }),
    onSuccess: r => { message.success(t('approvals.approved', { voucher: r.voucherNo })); refresh() },
    onError: e => message.error(errorText(e)),
  })
  const reject = useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) => api<void>(`/approvals/${id}/reject`, { body: { reason } }),
    onSuccess: () => { message.success(t('approvals.rejected')); refresh() },
    onError: e => message.error(errorText(e)),
  })

  const askReject = (a: Approval) => {
    let reason = ''
    modal.confirm({
      title: t('approvals.reject'),
      content: <Input.TextArea autoFocus rows={3} placeholder={t('approvals.rejectReason')} onChange={e => { reason = e.target.value }} />,
      okText: t('approvals.reject'), okButtonProps: { danger: true }, cancelText: t('common.cancel'),
      onOk: () => reason.trim().length >= 3 ? reject.mutateAsync({ id: a.id, reason: reason.trim() }) : Promise.reject(new Error('reason')),
    })
  }

  return (
    <div className="page" style={{ maxWidth: 860 }}>
      <h1 className="page-title">{t('approvals.title')}</h1>
      <Card>
        <List<Approval>
          className="approvals-list"
          itemLayout={screens.md ? 'horizontal' : 'vertical'}
          loading={approvals.isLoading}
          dataSource={approvals.data ?? []}
          locale={{ emptyText: <Empty description={t('approvals.empty')} /> }}
          renderItem={a => (
            <List.Item actions={canApprove ? [
              <ApproveButton key="ok" onClick={() => approve.mutate(a.id)} loading={approve.isPending && approve.variables === a.id} label={t('approvals.approve')} />,
              <Button key="no" danger onClick={() => askReject(a)}>{t('approvals.reject')}</Button>,
            ] : []}>
              <List.Item.Meta
                title={<Space wrap><strong style={{ fontSize: 18 }}><Money value={a.amount} /></strong>
                  <Tag>{a.voucherKind ? t(`vouchers.kinds.${a.voucherKind}`) : t(`approvals.kinds.${a.kind}`, { defaultValue: a.kind })}</Tag></Space>}
                description={
                  <>
                    {a.accountNo && <div><span className="num">{a.accountNo}</span> {a.ownerName}</div>}
                    {a.lines && (
                      <div className="approval-voucher">
                        {a.party && <div><strong>{a.party}</strong></div>}
                        {a.reason && <div>{a.reason}</div>}
                        <table className="preview-table compact">
                          <tbody>{a.lines.map((l, i) => (
                            <tr key={i}>
                              <td>{name(l.nameEn, l.nameKn)} <span className="muted small">{l.accountNo ?? l.glCode}</span></td>
                              <td className="num">{Number(l.debit) ? `Dr ${formatMoney(l.debit)}` : ''}</td>
                              <td className="num">{Number(l.credit) ? `Cr ${formatMoney(l.credit)}` : ''}</td>
                            </tr>
                          ))}</tbody>
                        </table>
                      </div>
                    )}
                    {a.kind === 'MEMBER_CLOSURE' && a.reason && <div className="approval-reason">{a.reason}</div>}
                    {a.kind === 'TERM_LOAN' && (
                      <div className="approval-reason">
                        <div><strong>{a.ownerName}</strong></div>
                        {a.reason && <div>{a.reason}</div>}
                        {a.termLoanId && <Link to={`/loans/${a.termLoanId}`}>{t('ln.checkLoan')}</Link>}
                      </div>
                    )}
                    {a.kind === 'GOLD_LOAN' && (
                      <div className="approval-reason">
                        <div><strong>{a.ownerName}</strong></div>
                        {a.reason && <div>{a.reason}</div>}
                        {a.goldLoanId && <Link to={`/gold/${a.goldLoanId}`}>{t('gold.checkOrnaments')}</Link>}
                        {a.goldLoanId && <ApprovalGoldPhotos loanId={a.goldLoanId} />}
                      </div>
                    )}
                    <div className="muted" style={{ fontStyle: 'italic' }}>{amountInWords(toPaise(a.amount) ?? 0)}</div>
                    <Typography.Text type="secondary">{t('approvals.maker')}: {a.makerName}, {dayjs(a.createdAt).format('DD MMM, hh:mm A')}</Typography.Text>
                  </>
                }
              />
            </List.Item>
          )}
        />
      </Card>
    </div>
  )
}

function ApproveButton({ onClick, loading, label }: { onClick: () => void; loading: boolean; label: string }) {
  const [confirming, setConfirming] = useState(false)
  // Two clicks: the first arms the button so money is never approved by a stray click
  return confirming
    ? <Button type="primary" loading={loading} onClick={() => { onClick(); setConfirming(false) }} onBlur={() => setConfirming(false)} autoFocus>{label} ✓</Button>
    : <Button type="primary" ghost onClick={() => setConfirming(true)}>{label}</Button>
}

import {
  ArrowDownOutlined, ArrowUpOutlined, BankOutlined, DeleteOutlined, PlusOutlined, PrinterOutlined, SwapOutlined, WalletOutlined, AuditOutlined,
} from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Form, Input, Modal, Radio, Result, Select, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { FundOption, HeadOption, ManualVoucherResult, VoucherKind, VoucherOptions } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, fromPaise, newKey, toPaise } from '../../lib/money'

interface LineField { glCode?: string; amount?: string; debit?: string; credit?: string; note?: string }
interface Fields {
  fund?: string; toFund?: string; amount?: string; party?: string; referenceNo?: string
  paymentMode?: string; instrumentNo?: string; narration?: string; lines?: LineField[]
}

const KIND_ICON: Record<VoucherKind, React.ReactNode> = {
  PAYMENT: <ArrowUpOutlined />, RECEIPT: <ArrowDownOutlined />, TRANSFER: <SwapOutlined />, JOURNAL: <AuditOutlined />,
}
const FUND_ICON = { DRAWER: <WalletOutlined />, SAFE: <WalletOutlined />, BANK: <BankOutlined /> }
const paise = (v?: string) => (v ? toPaise(v) ?? 0 : 0)

/** Books › New voucher: payments, receipts, transfers between cash and bank, and journal adjustments. */
export default function VoucherEntry() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const [kind, setKind] = useState<VoucherKind>('PAYMENT')
  const [key, setKey] = useState(() => newKey('jv'))
  const [done, setDone] = useState<ManualVoucherResult | null>(null)
  const [form] = Form.useForm<Fields>()
  const values = Form.useWatch([], form) as Fields | undefined

  const options = useQuery({ queryKey: ['voucher-options'], queryFn: () => api<VoucherOptions>('/vouchers/options') })
  const o = options.data

  const heads = kind === 'PAYMENT' ? o?.paymentHeads : kind === 'RECEIPT' ? o?.receiptHeads : o?.journalHeads
  const headIndex = useMemo(() => new Map((o?.journalHeads ?? []).concat(o?.paymentHeads ?? [], o?.receiptHeads ?? []).map(h => [h.code, h])), [o])
  const fundIndex = useMemo(() => new Map((o?.funds ?? []).map(f => [f.key, f])), [o])
  const headOptions = useMemo(() => groupHeads(heads ?? [], name), [heads, name])

  const switchKind = (k: VoucherKind) => {
    setKind(k)
    form.resetFields()
    form.setFieldsValue(initial(k, o))
  }

  // ---- the posting the voucher will make, shown live beside the form
  const preview = useMemo(() => buildPreview(kind, values, fundIndex), [kind, values, fundIndex])
  const fund = values?.fund ? fundIndex.get(values.fund) : undefined
  const toFund = values?.toFund ? fundIndex.get(values.toFund) : undefined
  const usesBank = fund?.kind === 'BANK' || (kind === 'TRANSFER' && toFund?.kind === 'BANK')
  // Bank books can lag the bank, so going below zero is allowed, but worth a second look
  const paidOut = kind === 'RECEIPT' ? 0 : preview.dr
  const bankOverdraw = fund?.kind === 'BANK' && kind !== 'RECEIPT' && kind !== 'JOURNAL' && paidOut > 0 && paidOut > (toPaise(fund.balance) ?? 0)

  const submit = useMutation({
    mutationFn: (f: Fields) => api<ManualVoucherResult>('/vouchers', {
      body: {
        kind, fund: f.fund, toFund: f.toFund, amount: f.amount ? fromPaise(paise(f.amount)) : undefined,
        party: f.party, referenceNo: f.referenceNo, paymentMode: usesBank ? f.paymentMode : 'CASH', instrumentNo: f.instrumentNo,
        narration: f.narration,
        lines: (f.lines ?? []).map(l => ({
          glCode: l.glCode, note: l.note,
          amount: l.amount ? fromPaise(paise(l.amount)) : undefined,
          debit: l.debit ? fromPaise(paise(l.debit)) : undefined,
          credit: l.credit ? fromPaise(paise(l.credit)) : undefined,
        })),
        idempotencyKey: key,
      },
    }),
    onSuccess: res => {
      setDone(res)
      void qc.invalidateQueries({ queryKey: ['voucher-options'] })
      void qc.invalidateQueries({ queryKey: ['approvals'] })
      void qc.invalidateQueries({ queryKey: ['drawer'] })
    },
    onError: e => message.error(errorText(e)),
  })

  const startNew = () => {
    setDone(null)
    setKey(newKey('jv'))
    form.resetFields()
    form.setFieldsValue(initial(kind, o))
  }

  if (options.isLoading) return <div className="page"><Skeleton active /></div>
  if (options.isError) return <div className="page"><Alert type="error" showIcon title={errorText(options.error)} /></div>

  const amountRule = { validator: (_: unknown, v?: string) => !v || paise(v) > 0 ? Promise.resolve() : Promise.reject(new Error(t('vouchers.badAmount'))) }
  const fundChoices = (exclude?: string) => (o?.funds ?? []).filter(f => f.key !== exclude)

  return (
    <div className="page voucher-entry">
      <div className="page-head">
        <div>
          <h1 className="page-title">{t('vouchers.title')}</h1>
          <p className="muted" style={{ margin: 0 }}>
            {o?.businessDate ? t('vouchers.forDay', { date: dayjs(o.businessDate).format('DD MMM YYYY') }) : t('vouchers.noDay')}
            {' · '}{o?.postsDirectly ? t('vouchers.postsDirectly') : t('vouchers.needsApproval')}
          </p>
        </div>
      </div>

      <div className="kind-picker" role="radiogroup" aria-label={t('vouchers.kind')}>
        {(['PAYMENT', 'RECEIPT', 'TRANSFER', 'JOURNAL'] as const).map(k => (
          <button key={k} type="button" role="radio" aria-checked={kind === k} className={`kind-option${kind === k ? ' active' : ''}`} onClick={() => switchKind(k)}>
            <span className="kind-icon">{KIND_ICON[k]}</span>
            <span><strong>{t(`vouchers.kinds.${k}`)}</strong><span className="muted small">{t(`vouchers.kindHelp.${k}`)}</span></span>
          </button>
        ))}
      </div>

      {!o?.businessDate && <Alert type="warning" showIcon title={t('errors.DAY_NOT_OPEN')} style={{ marginBottom: 16 }} />}

      <Form<Fields> form={form} layout="vertical" requiredMark={false} initialValues={initial(kind, o)} onFinish={f => submit.mutate(f)}>
        <div className="voucher-grid">
          <Card>
            {kind !== 'JOURNAL' && (
              <div className={kind === 'TRANSFER' ? 'fund-pair' : ''}>
                <Form.Item name="fund" label={t(`vouchers.fundLabel.${kind}`)} rules={[{ required: true, message: t('vouchers.chooseFund') }]}>
                  <FundPicker funds={fundChoices(kind === 'TRANSFER' ? values?.toFund : undefined)} />
                </Form.Item>
                {kind === 'TRANSFER' && (
                  <Form.Item name="toFund" label={t('vouchers.toFund')} rules={[{ required: true, message: t('vouchers.chooseFund') }]}>
                    <FundPicker funds={fundChoices(values?.fund)} />
                  </Form.Item>
                )}
              </div>
            )}

            {kind === 'TRANSFER' && (
              <Form.Item name="amount" label={t('common.amount')} rules={[{ required: true }, amountRule]}>
                <Input prefix="₹" inputMode="decimal" style={{ maxWidth: 240 }} />
              </Form.Item>
            )}

            {usesBank && (
              <div className="form-row">
                <Form.Item name="paymentMode" label={t('vouchers.mode')} rules={[{ required: true }]}>
                  <Radio.Group optionType="button" options={['CHEQUE', 'NEFT', 'UPI', 'OTHER'].map(m => ({ value: m, label: t(`vouchers.modes.${m}`) }))} />
                </Form.Item>
                <Form.Item name="instrumentNo" label={t('vouchers.instrumentNo')}><Input maxLength={40} /></Form.Item>
              </div>
            )}

            {(kind === 'PAYMENT' || kind === 'RECEIPT') && (
              <div className="form-row">
                <Form.Item name="party" label={t(`vouchers.party.${kind}`)}><Input maxLength={160} /></Form.Item>
                <Form.Item name="referenceNo" label={t('vouchers.referenceNo')}><Input maxLength={60} /></Form.Item>
              </div>
            )}

            {kind !== 'TRANSFER' && (
              <>
                <div className="field-heading">{kind === 'JOURNAL' ? t('vouchers.journalLines') : t('vouchers.heads')}</div>
                <Form.List name="lines">
                  {(fields, { add, remove }) => (
                    <div className="voucher-lines">
                      {fields.map(f => (
                        <div key={f.key} className={`voucher-line ${kind === 'JOURNAL' ? 'journal' : ''}`}>
                          <Form.Item name={[f.name, 'glCode']} rules={[{ required: true, message: t('vouchers.chooseHead') }]}>
                            <Select showSearch aria-label={t('vouchers.head')} placeholder={t('vouchers.head')} options={headOptions}
                              optionFilterProp="label" popupMatchSelectWidth={false} />
                          </Form.Item>
                          {kind === 'JOURNAL' ? (
                            <>
                              <Form.Item name={[f.name, 'debit']} rules={[amountRule]}><Input prefix="Dr" inputMode="decimal" aria-label={t('common.debit')} /></Form.Item>
                              <Form.Item name={[f.name, 'credit']} rules={[amountRule]}><Input prefix="Cr" inputMode="decimal" aria-label={t('common.credit')} /></Form.Item>
                            </>
                          ) : (
                            <Form.Item name={[f.name, 'amount']} rules={[{ required: true, message: t('vouchers.badAmount') }, amountRule]}>
                              <Input prefix="₹" inputMode="decimal" aria-label={t('common.amount')} />
                            </Form.Item>
                          )}
                          <Form.Item name={[f.name, 'note']}><Input placeholder={t('vouchers.lineNote')} maxLength={120} aria-label={t('vouchers.lineNote')} /></Form.Item>
                          <Button type="text" icon={<DeleteOutlined />} disabled={fields.length <= (kind === 'JOURNAL' ? 2 : 1)}
                            onClick={() => remove(f.name)} aria-label={t('vouchers.removeLine')} />
                        </div>
                      ))}
                      <Button icon={<PlusOutlined />} onClick={() => add({})} style={{ alignSelf: 'flex-start' }}>{t('vouchers.addLine')}</Button>
                    </div>
                  )}
                </Form.List>
              </>
            )}

            <Form.Item name="narration" label={t('vouchers.narration')} rules={[{ required: true, min: 3, message: t('vouchers.narrationHelp') }]} style={{ marginTop: 16 }}>
              <Input.TextArea rows={2} maxLength={500} placeholder={t(`vouchers.narrationHint.${kind}`)} />
            </Form.Item>
          </Card>

          <Card className="posting-preview" title={t('vouchers.preview')}>
            <table className="preview-table">
              <thead><tr><th>{t('vouchers.head')}</th><th className="num">{t('common.debit')}</th><th className="num">{t('common.credit')}</th></tr></thead>
              <tbody>
                {preview.rows.length === 0 && <tr><td colSpan={3} className="muted">{t('vouchers.previewEmpty')}</td></tr>}
                {preview.rows.map((r, i) => {
                  const label = r.fund ? name(r.fund.nameEn, r.fund.nameKn) : r.gl ? (headIndex.get(r.gl) ? name(headIndex.get(r.gl)!.nameEn, headIndex.get(r.gl)!.nameKn) : r.gl) : '—'
                  return (
                    <tr key={i}>
                      <td>{label}{r.gl && <span className="muted small"> · {r.gl}</span>}</td>
                      <td className="num">{r.dr ? formatMoney(fromPaise(r.dr)) : ''}</td>
                      <td className="num">{r.cr ? formatMoney(fromPaise(r.cr)) : ''}</td>
                    </tr>
                  )
                })}
              </tbody>
              <tfoot><tr><td>{t('common.total')}</td><td className="num">{formatMoney(fromPaise(preview.dr))}</td><td className="num">{formatMoney(fromPaise(preview.cr))}</td></tr></tfoot>
            </table>
            {kind === 'JOURNAL' && preview.dr !== preview.cr && (
              <Alert type="warning" showIcon style={{ marginTop: 12 }} title={t('vouchers.difference', { amount: formatMoney(fromPaise(Math.abs(preview.dr - preview.cr))) })} />
            )}
            {preview.dr > 0 && <p className="muted small words">{amountInWords(preview.dr)}</p>}
            {fund && kind !== 'RECEIPT' && fund.kind !== 'BANK' && preview.dr > 0 && preview.dr > (toPaise(fund.balance) ?? 0) && (
              <Alert type="error" showIcon style={{ marginTop: 12 }} title={t('vouchers.notEnoughCash', { amount: formatMoney(fund.balance) })} />
            )}
            {bankOverdraw && <Alert type="warning" showIcon style={{ marginTop: 12 }} title={t('vouchers.bankBelowZero')} />}
            <Button type="primary" block size="large" htmlType="submit" loading={submit.isPending}
              disabled={!o?.businessDate || (kind === 'JOURNAL' && (preview.dr !== preview.cr || preview.dr === 0))} style={{ marginTop: 16 }}>
              {o?.postsDirectly ? t('vouchers.post') : t('vouchers.sendForApproval')}
            </Button>
          </Card>
        </div>
      </Form>

      <Modal open={done !== null} footer={null} closable={false} width={480}>
        {done && (done.status === 'POSTED' ? (
          <Result status="success" title={t('vouchers.posted', { no: done.voucherNo })} subTitle={`₹ ${formatMoney(done.amount)}`}
            extra={[
              <Button key="print" type="primary" icon={<PrinterOutlined />} onClick={() => nav(`/books/vouchers/${done.voucherId}`)}>{t('vouchers.openVoucher')}</Button>,
              <Button key="new" onClick={startNew}>{t('vouchers.another')}</Button>,
            ]} />
        ) : (
          <Result status="info" title={t('vouchers.sent')} subTitle={t('vouchers.sentHelp', { amount: formatMoney(done.amount) })}
            extra={[<Button key="new" type="primary" onClick={startNew}>{t('vouchers.another')}</Button>]} />
        ))}
      </Modal>
    </div>
  )
}

function FundPicker({ funds, value, onChange }: { funds: FundOption[]; value?: string; onChange?: (v: string) => void }) {
  const name = useLocalName()
  const { t } = useTranslation()
  if (funds.length === 0) return <Alert type="warning" showIcon title={t('vouchers.noFunds')} />
  return (
    <div className="fund-picker" role="radiogroup">
      {funds.map(f => (
        <button type="button" key={f.key} role="radio" aria-checked={value === f.key}
          className={`fund-option${value === f.key ? ' active' : ''}`} onClick={() => onChange?.(f.key)}>
          <span className="fund-icon">{FUND_ICON[f.kind]}</span>
          <span className="fund-text">
            <span>{name(f.nameEn, f.nameKn)}</span>
            <span className="muted small num">{f.accountNo ? `${f.accountNo} · ` : ''}₹ {formatMoney(f.balance)}</span>
          </span>
        </button>
      ))}
    </div>
  )
}

function initial(kind: VoucherKind, o?: VoucherOptions): Fields {
  const own = o?.funds.find(f => f.key === 'DRAWER')
  const cash = own ?? o?.funds.find(f => f.kind === 'SAFE')
  const bank = o?.funds.find(f => f.kind === 'BANK')
  switch (kind) {
    case 'PAYMENT': case 'RECEIPT': return { fund: cash?.key, lines: [{}], paymentMode: 'CHEQUE' }
    case 'TRANSFER': return { fund: cash?.key, toFund: bank?.key, paymentMode: 'OTHER' }
    default: return { lines: [{}, {}] }
  }
}

function groupHeads(heads: HeadOption[], name: (en?: string | null, kn?: string | null) => string) {
  const groups = new Map<string, { label: string; options: { value: string; label: string }[] }>()
  for (const h of heads) {
    const g = groups.get(h.groupCode) ?? { label: name(h.groupEn, h.groupKn), options: [] }
    g.options.push({ value: h.code, label: `${name(h.nameEn, h.nameKn)} · ${h.code}` })
    groups.set(h.groupCode, g)
  }
  return [...groups.values()]
}

interface PreviewRow { gl?: string; fund?: FundOption; dr: number; cr: number }

function buildPreview(kind: VoucherKind, v: Fields | undefined, funds: Map<string, FundOption>) {
  const rows: PreviewRow[] = []
  const fund = v?.fund ? funds.get(v.fund) : undefined
  if (kind === 'JOURNAL') {
    for (const l of v?.lines ?? []) {
      if (!l?.glCode && !l?.debit && !l?.credit) continue
      rows.push({ gl: l.glCode, dr: paise(l.debit), cr: paise(l.credit) })
    }
  } else if (kind === 'TRANSFER') {
    const amount = paise(v?.amount)
    const to = v?.toFund ? funds.get(v.toFund) : undefined
    if (to) rows.push({ fund: to, gl: glOf(to), dr: amount, cr: 0 })
    if (fund) rows.push({ fund, gl: glOf(fund), dr: 0, cr: amount })
  } else {
    let total = 0
    for (const l of v?.lines ?? []) {
      if (!l?.glCode && !l?.amount) continue
      const a = paise(l.amount)
      total += a
      rows.push(kind === 'PAYMENT' ? { gl: l.glCode, dr: a, cr: 0 } : { gl: l.glCode, dr: 0, cr: a })
    }
    if (fund) rows.push(kind === 'PAYMENT' ? { fund, gl: glOf(fund), dr: 0, cr: total } : { fund, gl: glOf(fund), dr: total, cr: 0 })
    // Money side first for receipts, the way the books write them
    if (kind === 'RECEIPT') rows.reverse()
  }
  return { rows, dr: rows.reduce((s, r) => s + r.dr, 0), cr: rows.reduce((s, r) => s + r.cr, 0) }
}

function glOf(f: FundOption) {
  return f.kind === 'DRAWER' ? '3102' : f.kind === 'SAFE' ? '3101' : f.key.slice(5)
}

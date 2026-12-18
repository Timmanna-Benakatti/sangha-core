import { ArrowLeftOutlined, CloseOutlined, UserAddOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Radio, Select, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { MemberHitLine } from '../../components/MemberSearch'
import { MEMBER_SEARCH_MIN, useMemberSearch } from '../../lib/memberSearch'
import type { LnApplyResult, LnQuote, LnScheme, MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey, rupees } from '../../lib/money'

const rs = (v: string | number) => `₹ ${formatMoney(String(v))}`

/** New member loan: the borrower, scheme, amount and months, the sureties, and the repayment schedule. */
export default function LoanNew() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const [picked, setPicked] = useState<number | null>(params.get('member') ? Number(params.get('member')) : null)
  if (!picked) return <MemberPicker title={t('ln.newTitle')} intro={t('ln.pickMember')} onPick={setPicked} />
  return <LoanForm memberId={picked} onOtherMember={() => setPicked(null)} />
}

/** Search members and add them as sureties. */
function SuretyFinder({ exclude, onAdd, disabled }: { exclude: number[]; onAdd: (id: number) => void; disabled: boolean }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const [term, setTerm] = useState('')
  const found = useMemberSearch(term, 8)
  const options = term.trim().length < MEMBER_SEARCH_MIN ? [] : (found.data?.items ?? []).filter(m => m.status === 'ACTIVE' && !exclude.includes(m.id))
    .map(m => ({ value: m.id, label: <MemberHitLine m={m} />, title: `${name(m.nameEn, m.nameKn)} ${m.memberNo}` }))
  return (
    <Select showSearch disabled={disabled} value={null} placeholder={<span><UserAddOutlined /> {t('ln.addSurety')}</span>} style={{ width: '100%' }}
      filterOption={false} onSearch={setTerm} options={options} loading={found.isFetching} onChange={(v: number) => { onAdd(v); setTerm('') }}
      notFoundContent={term.trim().length >= MEMBER_SEARCH_MIN ? t('fd.noMemberFound') : t('msearch.typeMore')} />
  )
}

function LoanForm({ memberId, onOtherMember }: { memberId: number; onOtherMember: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const { can } = useSession()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const schemes = useQuery({ queryKey: ['ln-schemes'], queryFn: () => api<LnScheme[]>('/loans/schemes') })
  const active = (schemes.data ?? []).filter(s => s.isActive)
  const [schemePick, setScheme] = useState<string | null>(null)
  const code = schemePick ?? active[0]?.code ?? null
  const scheme = active.find(s => s.code === code)
  const [amount, setAmount] = useState<number | null>(50000)
  const [monthsPick, setMonths] = useState<number | null>(null)
  const months = monthsPick ?? Math.min(24, scheme?.maxMonths ?? 24)
  const [purpose, setPurpose] = useState('')
  const [sureties, setSureties] = useState<number[]>([])
  const [to, setTo] = useState<'CASH' | 'SB'>('SB')
  const [showAll, setShowAll] = useState(false)
  const [key] = useState(() => newKey('loan'))
  const sanctions = can('loan.sanction')

  const bodyKey = JSON.stringify({ memberId, schemeCode: code, amount, months, sureties })
  const [debounced, setDebounced] = useState(bodyKey)
  useEffect(() => { const h = setTimeout(() => setDebounced(bodyKey), 300); return () => clearTimeout(h) }, [bodyKey])
  const body = JSON.parse(debounced) as { schemeCode: string | null; amount: number | null }
  const quote = useQuery({
    queryKey: ['ln-quote', debounced], queryFn: () => api<LnQuote>('/loans/quote', { body: JSON.parse(debounced) }),
    enabled: !!body.schemeCode && !!body.amount, placeholderData: p => p, retry: false,
  })
  const q = quote.data
  const apply = useMutation({
    mutationFn: () => api<LnApplyResult>('/loans', { body: { memberId, schemeCode: code, amount, months, purpose, sureties, disburseTo: to, remarks: null, idempotencyKey: key } }),
    onSuccess: r => { message.success(r.status === 'ACTIVE' ? t('ln.sanctionedOk', { no: r.accountNo }) : t('ln.sentOk')); nav(`/loans/${r.id}`) },
    onError: e => message.error(errorText(e)),
  })
  const m = member.data
  if (member.isLoading || schemes.isLoading) return <div className="page"><Skeleton active /></div>
  const checks = q?.sureties ?? []

  return (
    <div className="page page-wide">
      <div className="voucher-actions"><Button icon={<ArrowLeftOutlined />} onClick={onOtherMember}>{t('fd.otherMember')}</Button></div>
      <h1 className="page-title" style={{ marginBottom: 4 }}>{t('ln.newTitle')}</h1>
      {m && <p className="muted" style={{ marginTop: 0 }}><Link to={`/members/${m.id}`}>{name(m.nameEn, m.nameKn)}</Link> · <span className="num">{m.memberNo}</span>{m.phone ? ` · ${m.phone}` : ''}</p>}
      <div className="rd-new-grid">
        <div>
          <Card size="small" title={t('ln.scheme')}>
            <div className="scheme-cards" role="radiogroup" aria-label={t('ln.scheme')}>
              {active.map(s => (
                <button key={s.code} type="button" role="radio" aria-checked={code === s.code} className={`scheme-card${code === s.code ? ' active' : ''}`}
                  onClick={() => { setScheme(s.code); setMonths(null) }}>
                  <strong>{name(s.nameEn, s.nameKn)}</strong>
                  <span className="scheme-card-rate num">{Number(s.rate).toFixed(2)}%</span>
                  <span>{t('ln.upToAmount', { amount: rupees(s.maxAmount) })}</span>
                  <span className="muted small">{t('fd.months', { count: s.maxMonths })} · {t('ln.needsSureties', { count: s.minSureties })}</span>
                </button>
              ))}
            </div>
          </Card>
          <Card size="small" title={t('ln.amountTitle')} style={{ marginTop: 12 }}>
            <div className="form-row three">
              <label className="field"><span>{t('ln.amount')}</span>
                <InputNumber size="large" min={1} max={Number(scheme?.maxAmount ?? 0)} precision={0} step={5000} prefix="₹" value={amount} onChange={setAmount} style={{ width: '100%' }} /></label>
              <label className="field"><span>{t('ln.months')}</span>
                <InputNumber size="large" min={1} max={scheme?.maxMonths} precision={0} value={months} onChange={setMonths} style={{ width: '100%' }} /></label>
            </div>
            <label className="field"><span>{t('ln.purpose')} <span className="req-mark">*</span></span>
              <Input value={purpose} onChange={e => setPurpose(e.target.value)} maxLength={300} placeholder={t('ln.purposeHint')} /></label>
          </Card>
          <Card size="small" title={<span>{t('ln.sureties')} <span className="muted small">({t('ln.suretyRange', { min: scheme?.minSureties ?? 0, max: scheme?.maxSureties ?? 0 })})</span></span>} style={{ marginTop: 12 }}>
            {sureties.length === 0 && <p className="muted">{t('ln.noSureties')}</p>}
            <div className="ln-sureties">
              {sureties.map(id => {
                const c = checks.find(x => x.memberId === id)
                return (
                  <div key={id} className={`ln-surety${c?.problem ? ' is-bad' : ''}`}>
                    <div>
                      <strong>{c ? name(c.name, c.nameKn) : '…'}</strong> <span className="muted small num">{c?.memberNo}{c?.phone ? ` · ${c.phone}` : ''}</span>
                      <div className="small">{c?.problem ? <span className="debit">{c.problem}</span> : c && <span className="muted">{t('ln.guarantees', { count: c.guarantees })}</span>}</div>
                    </div>
                    <Button type="text" icon={<CloseOutlined />} aria-label={t('ln.removeSurety')} onClick={() => setSureties(s => s.filter(x => x !== id))} />
                  </div>
                )
              })}
            </div>
            <SuretyFinder exclude={[memberId, ...sureties]} disabled={sureties.length >= (scheme?.maxSureties ?? 0)} onAdd={id => setSureties(s => [...s, id])} />
            <p className="muted small" style={{ margin: '8px 0 0' }}>{t('ln.suretyRule')}</p>
          </Card>
        </div>
        <Card size="small" title={t('ln.repayment')} className="rd-quote">
          {!q ? <p className="muted">{t('ln.enterAmount')}</p> : (
            <>
              <dl className="fd-quote">
                <div><dt>{t('ln.rate')}</dt><dd className="num">{Number(q.rate).toFixed(2)}% {t('ln.reducing')}</dd></div>
                <div className="big"><dt>{t('ln.emi')}</dt><dd className="num">{rs(q.emi)} × {q.months}</dd></div>
                <div><dt>{t('ln.firstEmi')}</dt><dd className="num">{q.schedule[0] ? dayjs(q.schedule[0].dueOn).format('DD-MM-YYYY') : '—'}</dd></div>
                <div><dt>{t('ln.totalInterest')}</dt><dd className="num">{rs(q.totalInterest)}</dd></div>
                <div><dt>{t('ln.processing')}</dt><dd className="num">− {rs(q.processingFee)}</dd></div>
                <div className="big"><dt>{t('ln.netPayout')}</dt><dd className="num">{rs(q.netPayout)}</dd></div>
              </dl>
              <Table size="small" rowKey="seq" pagination={false} className="ln-mini-schedule" dataSource={showAll ? q.schedule : q.schedule.slice(0, 6)}
                columns={[
                  { title: '#', dataIndex: 'seq', width: 36 },
                  { title: t('ln.dueOn'), dataIndex: 'dueOn', render: v => <span className="num">{dayjs(v).format('DD-MM-YY')}</span> },
                  { title: t('ln.principal'), dataIndex: 'principal', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                  { title: t('ln.interest'), dataIndex: 'interest', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                  { title: t('ln.balance'), dataIndex: 'balance', align: 'right', render: v => <span className="num">{formatMoney(v)}</span> },
                ]} />
              {q.schedule.length > 6 && <Button type="link" size="small" onClick={() => setShowAll(v => !v)}>{showAll ? t('ln.showLess') : t('ln.showAll', { count: q.schedule.length })}</Button>}
              {q.problem && <Alert type="warning" showIcon title={q.problem} style={{ marginTop: 8 }} />}
            </>
          )}
          <div className="field-heading" style={{ marginTop: 12 }}>{t('ln.payTo')}</div>
          <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
            options={[{ value: 'SB', label: t('fd.toSb') }, { value: 'CASH', label: t('fd.toCash') }]} />
          <Button type="primary" size="large" block style={{ marginTop: 16 }} disabled={!q || !!q.problem || !purpose.trim()} loading={apply.isPending} onClick={() => apply.mutate()}>
            {sanctions ? t('ln.sanctionAndPay', { amount: formatMoney(q ? q.netPayout : '0') }) : t('ln.sendForSanction')}
          </Button>
          {!sanctions && <p className="muted small" style={{ margin: '6px 0 0' }}>{t('ln.managerSanctions')}</p>}
          {sureties.length > 0 && checks.some(c => c.problem) && <Tag color="red" style={{ marginTop: 8 }}>{t('ln.fixSureties')}</Tag>}
        </Card>
      </div>
    </div>
  )
}

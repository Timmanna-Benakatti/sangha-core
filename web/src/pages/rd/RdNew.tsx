import { ArrowLeftOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Radio, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberDetail, RdQuote, RdScheme, RdView } from '../../api/types'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'

/** New recurring deposit: the member, the scheme and monthly amount, what it grows to, and the first instalment. */
export default function RdNew() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const [picked, setPicked] = useState<number | null>(params.get('member') ? Number(params.get('member')) : null)
  if (!picked) return <MemberPicker title={t('rd.newTitle')} intro={t('rd.pickMember')} onPick={setPicked} />
  return <RdForm memberId={picked} onOtherMember={() => setPicked(null)} />
}

function RdForm({ memberId, onOtherMember }: { memberId: number; onOtherMember: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const schemes = useQuery({ queryKey: ['rd-schemes'], queryFn: () => api<RdScheme[]>('/rd/schemes') })
  const active = (schemes.data ?? []).filter(s => s.isActive)
  const [scheme, setScheme] = useState<string | null>(null)
  const code = scheme ?? active[0]?.code ?? null
  const [instalment, setInstalment] = useState<number | null>(1000)
  const [source, setSource] = useState<'CASH' | 'SB'>('CASH')
  const [key] = useState(() => newKey('rd'))
  // The quote follows the form after a short pause
  const bodyKey = JSON.stringify({ memberId, schemeCode: code, instalment })
  const [debounced, setDebounced] = useState(bodyKey)
  useEffect(() => { const h = setTimeout(() => setDebounced(bodyKey), 300); return () => clearTimeout(h) }, [bodyKey])
  const body = JSON.parse(debounced) as { memberId: number; schemeCode: string | null; instalment: number | null }
  const quote = useQuery({
    queryKey: ['rd-quote', debounced], queryFn: () => api<RdQuote>('/rd/quote', { body }),
    enabled: !!body.schemeCode && !!body.instalment, placeholderData: p => p, retry: false,
  })
  const q = quote.data
  const open = useMutation({
    mutationFn: () => api<RdView>('/rd', { body: { memberId, schemeCode: code, instalment, source, idempotencyKey: key } }),
    onSuccess: r => { message.success(t('rd.openedOk', { no: r.accountNo })); nav(`/rd/${r.accountNo}`) },
    onError: e => message.error(errorText(e)),
  })
  const m = member.data
  if (member.isLoading || schemes.isLoading) return <div className="page"><Skeleton active /></div>

  return (
    <div className="page page-wide">
      <div className="voucher-actions"><Button icon={<ArrowLeftOutlined />} onClick={onOtherMember}>{t('fd.otherMember')}</Button></div>
      <h1 className="page-title" style={{ marginBottom: 4 }}>{t('rd.newTitle')}</h1>
      {m && <p className="muted" style={{ marginTop: 0 }}><Link to={`/members/${m.id}`}>{name(m.nameEn, m.nameKn)}</Link> · <span className="num">{m.memberNo}</span>{m.phone ? ` · ${m.phone}` : ''}</p>}
      <div className="rd-new-grid">
        <div>
          <Card size="small" title={t('rd.scheme')}>
            <div className="scheme-cards" role="radiogroup" aria-label={t('rd.scheme')}>
              {active.map(s => (
                <button key={s.code} type="button" role="radio" aria-checked={code === s.code} className={`scheme-card${code === s.code ? ' active' : ''}`} onClick={() => setScheme(s.code)}>
                  <strong>{name(s.nameEn, s.nameKn)}</strong>
                  <span className="num">{Number(s.rate).toFixed(2)}% · {t('fd.months', { count: s.months })}</span>
                </button>
              ))}
            </div>
          </Card>
          <Card size="small" title={t('rd.amountTitle')} style={{ marginTop: 12 }}>
            <label className="field">
              <span>{t('rd.instalment')}</span>
              <InputNumber size="large" min={1} precision={0} step={100} prefix="₹" value={instalment} onChange={setInstalment} style={{ width: 240 }} />
            </label>
            <div className="rd-quick">
              {[500, 1000, 2000, 5000].map(v => <Button key={v} size="small" onClick={() => setInstalment(v)}>₹ {formatMoney(String(v))}</Button>)}
            </div>
            <p className="muted small">{t('rd.amountHint')}</p>
            <div className="field-heading" style={{ marginTop: 12 }}>{t('rd.firstFrom')}</div>
            <Radio.Group value={source} onChange={e => setSource(e.target.value)} optionType="button"
              options={[{ value: 'CASH', label: t('rd.fromCash') }, { value: 'SB', label: t('rd.fromSb') }]} />
          </Card>
        </div>
        <Card size="small" title={t('rd.whatItGrows')} className="rd-quote">
          {!q ? <p className="muted">{t('rd.enterAmount')}</p> : (
            <>
              <dl className="fd-quote">
                <div><dt>{t('rd.rate')}</dt><dd className="num">{Number(q.rate).toFixed(2)}%{q.premiumKind && <span className="muted small"> ({t(`fd.premium.${q.premiumKind}`, { rate: Number(q.premium).toFixed(2) })})</span>}</dd></div>
                <div><dt>{t('rd.everyMonth')}</dt><dd className="num">₹ {formatMoney(q.instalment)} × {q.months}</dd></div>
                <div><dt>{t('rd.firstDue')}</dt><dd className="num">{dayjs(q.openedOn).format('DD-MM-YYYY')} {t('rd.today')}</dd></div>
                <div><dt>{t('rd.maturityDate')}</dt><dd className="num">{dayjs(q.maturityDate).format('DD-MM-YYYY')}</dd></div>
                <div><dt>{t('rd.totalDeposit')}</dt><dd className="num">₹ {formatMoney(q.totalDeposit)}</dd></div>
                <div><dt>{t('rd.interest')}</dt><dd className="num credit">+ ₹ {formatMoney(q.interest)}</dd></div>
                <div className="big"><dt>{t('rd.maturityAmount')}</dt><dd className="num">₹ {formatMoney(q.maturityAmount)}</dd></div>
              </dl>
              <p className="muted small">{t('rd.termsHint', { fee: Number(active.find(s => s.code === q.schemeCode)?.lateFeePer100 ?? 0).toFixed(2), missed: active.find(s => s.code === q.schemeCode)?.maxMissed })}</p>
              {q.problem && <Alert type="warning" showIcon title={q.problem} />}
            </>
          )}
          <Button type="primary" size="large" block style={{ marginTop: 12 }} disabled={!q || !!q.problem || !instalment} loading={open.isPending} onClick={() => open.mutate()}>
            {t('rd.openAndCollect', { amount: formatMoney(String(instalment ?? 0)) })}
          </Button>
        </Card>
      </div>
    </div>
  )
}

import { ArrowLeftOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Empty, Input, InputNumber, List, Radio, Segmented, Skeleton, Tag } from 'antd'
import dayjs from 'dayjs'
import { useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useDrawer, useFdSchemes } from '../../api/queries'
import type { FdQuote, FdView, MemberDetail, MemberListResult } from '../../api/types'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, fromPaise, newKey, toPaise } from '../../lib/money'
import { tenureText } from './fdText'

/** Opening an FD for one member: pick a scheme, the amount and period, see exactly what they will get, then save. */
export default function FdOpen() {
  const { id: routeId } = useParams()
  const [picked, setPicked] = useState<number | null>(null)
  const id = routeId ?? (picked ? String(picked) : '')
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<MemberDetail>(`/members/${id}`), enabled: !!id })
  const schemes = useFdSchemes()
  const drawer = useDrawer()
  const [code, setCode] = useState<string | null>(null)
  const [amount, setAmount] = useState('')
  const [unit, setUnit] = useState<'months' | 'days'>('months')
  const [period, setPeriod] = useState<number | null>(null)
  const [source, setSource] = useState<'CASH' | 'SB'>('CASH')
  const [key] = useState(() => newKey('fd'))

  const active = useMemo(() => (schemes.data ?? []).filter(s => s.isActive), [schemes.data])
  const scheme = active.find(s => s.code === code)
  const fixed = scheme && scheme.minDays === scheme.maxDays
  const sb = member.data?.accounts.find(a => a.productKind === 'SAVINGS' && a.status === 'ACTIVE')

  // Choosing a scheme starts at its shortest period, in months when it runs a year or more
  const pick = (code: string) => {
    const s = active.find(x => x.code === code)
    setCode(code)
    if (!s) return
    const inMonths = s.minDays >= 365
    setUnit(inMonths ? 'months' : 'days')
    setPeriod(inMonths ? Math.ceil(s.minDays / 30.42) : s.minDays)
  }

  const paise = toPaise(amount) ?? 0
  const quoteInput = scheme && paise > 0 ? {
    memberId: Number(id), schemeCode: scheme.code, amount: fromPaise(paise),
    months: !fixed && unit === 'months' ? period : null, days: fixed ? scheme.minDays : unit === 'days' ? period : null,
  } : null
  const quote = useQuery({
    queryKey: ['fd-quote', quoteInput],
    queryFn: () => api<FdQuote>('/fd/quote', { body: quoteInput }),
    enabled: !!quoteInput && (fixed || !!period),
    retry: false,
  })

  const open = useMutation({
    mutationFn: () => api<FdView>('/fd', { body: { ...quoteInput, source, payoutAccountNo: sb?.accountNo ?? null, idempotencyKey: key } }),
    onSuccess: fd => { message.success(t('fd.opened', { no: fd.accountNo })); nav(`/fd/${fd.accountNo}`, { replace: true }) },
    onError: e => message.error(errorText(e)),
  })

  if (!id) return <PickMember onPick={setPicked} />
  if (member.isLoading || schemes.isLoading) return <div className="page"><Skeleton active /></div>
  const m = member.data
  if (!m) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>
  const q = quote.data
  const needsSb = scheme && scheme.interestMode !== 'CUMULATIVE' && !sb

  return (
    <div className="page fd-open" style={{ maxWidth: 1100 }}>
      <Button icon={<ArrowLeftOutlined />} onClick={() => routeId ? nav(-1) : setPicked(null)} className="no-print">
        {routeId ? t('common.back') : t('fd.otherMember')}
      </Button>
      <h1 className="page-title" style={{ marginTop: 12 }}>{t('fd.openTitle')}</h1>
      <p className="muted" style={{ marginTop: 0 }}>{name(m.nameEn, m.nameKn)} · <span className="num">{m.memberNo}</span></p>

      <div className="scheme-cards" role="radiogroup" aria-label={t('fd.scheme')}>
        {active.map(s => (
          <button key={s.code} type="button" role="radio" aria-checked={code === s.code} className={`scheme-card${code === s.code ? ' active' : ''}`} onClick={() => pick(s.code)}>
            <span className="scheme-rate num">{Number(s.rate).toFixed(2)}%</span>
            <strong>{name(s.nameEn, s.nameKn)}</strong>
            <span className="muted small">{tenureText(s, t)} · {t(`fd.modes.${s.interestMode}`)}</span>
            {Number(s.seniorExtra) > 0 && <span className="muted small">{t('fd.seniorPlus', { rate: Number(s.seniorExtra).toFixed(2) })}</span>}
          </button>
        ))}
      </div>

      {scheme && (
        <div className="voucher-grid" style={{ marginTop: 16 }}>
          <Card>
            <div className="form-row">
              <div>
                <div className="field-heading">{t('common.amount')}</div>
                <Input prefix="₹" inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} status={amount && !paise ? 'error' : undefined} aria-label={t('common.amount')} />
                <div className="muted small" style={{ marginTop: 4 }}>
                  {t('fd.limits', { min: formatMoney(scheme.minAmount) })}{scheme.maxAmount ? ` · ${t('fd.max', { max: formatMoney(scheme.maxAmount) })}` : ''}
                </div>
              </div>
              <div>
                <div className="field-heading">{t('fd.period')}</div>
                {fixed ? <div className="fd-fixed-period">{t('fd.days', { count: scheme.minDays })}</div> : (
                  <div style={{ display: 'flex', gap: 8 }}>
                    <InputNumber min={1} value={period} onChange={v => setPeriod(v)} style={{ width: 120 }} aria-label={t('fd.period')} />
                    <Segmented value={unit} onChange={v => { setUnit(v as 'months' | 'days'); setPeriod(null) }}
                      options={[{ value: 'months', label: t('fd.unitMonths') }, { value: 'days', label: t('fd.unitDays') }]} />
                  </div>
                )}
                <div className="muted small" style={{ marginTop: 4 }}>{tenureText(scheme, t)}</div>
              </div>
            </div>
            <div className="field-heading" style={{ marginTop: 16 }}>{t('fd.source')}</div>
            <Radio.Group value={source} onChange={e => setSource(e.target.value)} optionType="button"
              options={[
                { value: 'CASH', label: t('fd.sourceCash'), disabled: !drawer.data },
                { value: 'SB', label: sb ? t('fd.sourceSb', { no: sb.accountNo }) : t('fd.noSb'), disabled: !sb },
              ]} />
            {source === 'CASH' && !drawer.data && <p className="muted small">{t('errors.NO_CASH_DRAWER')}</p>}
            {source === 'SB' && sb && <p className="muted small">{t('fd.sbBalance', { amount: formatMoney(sb.balance) })}</p>}
            {scheme.interestMode !== 'CUMULATIVE' && sb && <p className="muted small">{t('fd.payoutTo', { no: sb.accountNo })}</p>}
            {needsSb && <Alert type="warning" showIcon title={t('fd.needsSb')} style={{ marginTop: 12 }} />}
          </Card>

          <Card className="posting-preview" title={t('fd.whatTheyGet')}>
            {quote.isError && <Alert type="error" showIcon title={errorText(quote.error)} />}
            {!q && !quote.isError && <p className="muted">{t('fd.fillToSee')}</p>}
            {q && (
              <dl className="fd-quote">
                <div><dt>{t('fd.rate')}</dt><dd className="num">{Number(q.rate).toFixed(2)}%
                  {q.premiumKind && <Tag color="green" style={{ marginLeft: 6 }}>{t(`fd.premium.${q.premiumKind}`, { rate: Number(q.premium).toFixed(2) })}</Tag>}</dd></div>
                <div><dt>{t('fd.opens')}</dt><dd className="num">{dayjs(q.openedOn).format('DD-MM-YYYY')}</dd></div>
                <div><dt>{t('fd.matures')}</dt><dd className="num">{dayjs(q.maturityDate).format('DD-MM-YYYY')} <span className="muted small">({t('fd.days', { count: q.tenureDays })})</span></dd></div>
                <div><dt>{t('fd.totalInterest')}</dt><dd className="num">₹ {formatMoney(q.totalInterest)}</dd></div>
                {q.periodicPayout && <div className="big"><dt>{t(`fd.every.${q.interestMode}`)}</dt><dd className="num">₹ {formatMoney(q.periodicPayout)}</dd></div>}
                <div className="big"><dt>{t('fd.maturityAmount')}</dt><dd className="num">₹ {formatMoney(q.maturityAmount)}</dd></div>
              </dl>
            )}
            {q && <p className="muted small words">{amountInWords(toPaise(q.principal) ?? 0)}</p>}
            <Button type="primary" size="large" block style={{ marginTop: 12 }} disabled={!q || !!needsSb} loading={open.isPending} onClick={() => open.mutate()}>
              {t('fd.open', { amount: q ? formatMoney(q.principal) : '' })}
            </Button>
          </Card>
        </div>
      )}
    </div>
  )
}

/** Opened from the FD menu: find the member first. */
function PickMember({ onPick }: { onPick: (id: number) => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const [q, setQ] = useState('')
  const [term, setTerm] = useState('')
  const found = useQuery({
    queryKey: ['members', 'fd-pick', term],
    queryFn: () => api<MemberListResult>(`/members?q=${encodeURIComponent(term)}&pageSize=10`),
    enabled: term.length > 0,
  })
  const items = (found.data?.items ?? []).filter(m => m.status === 'ACTIVE')
  return (
    <div className="page" style={{ maxWidth: 720 }}>
      <h1 className="page-title">{t('fd.openTitle')}</h1>
      <p className="muted" style={{ marginTop: 0 }}>{t('fd.pickMember')}</p>
      <Input.Search autoFocus size="large" placeholder={t('fd.pickSearch')} value={q} onChange={e => setQ(e.target.value)}
        onSearch={v => setTerm(v.trim())} enterButton={t('common.search')} aria-label={t('fd.pickSearch')} />
      {found.isError && <Alert type="error" showIcon title={errorText(found.error)} style={{ marginTop: 12 }} />}
      {term && !found.isLoading && items.length === 0 && <Empty style={{ marginTop: 24 }} description={t('fd.noMemberFound')} />}
      {items.length > 0 && (
        <Card styles={{ body: { padding: 0 } }} style={{ marginTop: 12 }}>
          <List dataSource={items} renderItem={m => (
            <List.Item style={{ padding: '12px 16px', cursor: 'pointer' }} onClick={() => onPick(m.id)}
              actions={[<Button key="pick" type="primary" onClick={e => { e.stopPropagation(); onPick(m.id) }}>{t('fd.choose')}</Button>]}>
              <List.Item.Meta title={name(m.nameEn, m.nameKn)}
                description={<span><span className="num">{m.memberNo}</span>{m.fatherOrSpouse ? ` · ${m.fatherOrSpouse}` : ''}{m.village ? ` · ${m.village}` : ''}{m.phone ? ` · ${m.phone}` : ''}</span>} />
            </List.Item>
          )} />
        </Card>
      )}
    </div>
  )
}

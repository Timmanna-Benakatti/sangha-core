import { ArrowLeftOutlined, DeleteOutlined, PlusOutlined, SafetyCertificateOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, InputNumber, Radio, Select, Skeleton, Tag } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession, useGoldRates, useGoldSchemes } from '../../api/queries'
import { GOLD_KINDS, type GoldItemInput, type GoldKind, type GoldOpenResult, type GoldQuote, type MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney, newKey } from '../../lib/money'
import type { PreparedImage } from '../../lib/image'
import { GoldPhotoPicker } from './GoldPhotos'
import { MAX_GOLD_PHOTOS } from './photos'

interface Row extends Omit<GoldItemInput, 'grossWeight' | 'deduction'> { key: number; grossWeight: number | null; deduction: number | null }
const CARATS = [24, 22, 20, 18]
const blank = (key: number): Row => ({ key, kind: 'CHAIN', description: null, pieces: 1, grossWeight: null, deduction: 0, carat: 22 })

/** New gold loan: the member, the ornaments as weighed, the valuation against today's rate, and how the loan is paid. */
export default function GoldNew() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const [picked, setPicked] = useState<number | null>(params.get('member') ? Number(params.get('member')) : null)
  if (!picked) return <MemberPicker title={t('gold.newTitle')} intro={t('gold.pickMember')} onPick={setPicked} />
  return <GoldForm memberId={picked} onOtherMember={() => setPicked(null)} />
}

function GoldForm({ memberId, onOtherMember }: { memberId: number; onOtherMember: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const { can } = useSession()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const schemes = useGoldSchemes()
  const rates = useGoldRates()
  const active = (schemes.data ?? []).filter(s => s.isActive)
  const [scheme, setScheme] = useState<string | null>(null)
  const schemeCode = scheme ?? active[0]?.code ?? null
  const [rows, setRows] = useState<Row[]>([blank(1)])
  const [amount, setAmount] = useState<number | null>(null)
  const [months, setMonths] = useState<number | null>(null)
  const [to, setTo] = useState<'CASH' | 'SB'>('CASH')
  const [packetTyped, setPacket] = useState<string | null>(null)
  const [photos, setPhotos] = useState<PreparedImage[]>([])
  // The next free packet number is offered; the clerk can type the number on the bag instead
  const nextPacket = useQuery({ queryKey: ['gold-next-packet'], queryFn: () => api<{ packetNo: string }>('/gold/next-packet') })
  const packet = packetTyped ?? nextPacket.data?.packetNo ?? ''
  const [appraiser, setAppraiser] = useState('')
  const [remarks, setRemarks] = useState('')
  const [key] = useState(() => newKey('gold'))
  const sanctions = can('loan.sanction')
  const session = useBranchSession()
  const today = session.data?.day?.businessDate ?? null

  // Only rows with a weight are valued; the quote follows the form after a short pause
  const items = rows.filter(r => (r.grossWeight ?? 0) > 0).map(r => ({
    kind: r.kind, description: r.description, pieces: r.pieces, grossWeight: r.grossWeight!, deduction: r.deduction ?? 0, carat: r.carat,
  }))
  // The form as text: it changes only when something in it does, and the quote waits for typing to pause
  const bodyKey = JSON.stringify({ schemeCode, items, amount, months })
  const [debouncedKey, setDebouncedKey] = useState(bodyKey)
  useEffect(() => { const h = setTimeout(() => setDebouncedKey(bodyKey), 350); return () => clearTimeout(h) }, [bodyKey])
  const debounced = JSON.parse(debouncedKey) as { schemeCode: string | null; items: typeof items; amount: number | null; months: number | null }
  const quote = useQuery({
    queryKey: ['gold-quote', debouncedKey],
    queryFn: () => api<GoldQuote>('/gold/quote', { body: debounced }),
    enabled: !!debounced.schemeCode && debounced.items.length > 0,
    placeholderData: prev => prev,
    retry: false,
  })
  const q = quote.data && debounced.items.length > 0 ? quote.data : null
  const valueOf = (i: number) => q?.items[i]?.value

  const submit = useMutation({
    mutationFn: () => api<GoldOpenResult>('/gold', {
      body: {
        memberId, schemeCode, amount: amount ?? Number(q?.eligible ?? 0), months, items, disburseTo: to,
        packetNo: packet || null, appraiser: appraiser || null, remarks: remarks || null, idempotencyKey: key,
        photos: photos.map(p => ({ contentType: p.contentType, base64: p.base64, caption: null })),
      },
    }),
    onSuccess: r => {
      message.success(r.status === 'ACTIVE' ? t('gold.sanctionedOk', { no: r.accountNo }) : t('gold.sentOk'))
      nav(`/gold/${r.id}`)
    },
    onError: e => message.error(errorText(e)),
  })

  const setRow = (k: number, patch: Partial<Row>) => setRows(rs => rs.map(r => r.key === k ? { ...r, ...patch } : r))
  const latest = rates.data?.[0]
  const m = member.data
  const rateIsOld = !!latest && !!today && latest.effectiveOn < today
  const lend = amount ?? (q ? Number(q.eligible) : 0)
  const canSubmit = !!q && !q.problem && items.length === rows.filter(r => r.grossWeight !== null).length && items.length > 0 && photos.length > 0 && !!packet.trim() && !submit.isPending

  if (member.isLoading || schemes.isLoading) return <div className="page"><Skeleton active /></div>

  return (
    <div className="page page-wide gold-new">
      <div className="voucher-actions">
        <Button icon={<ArrowLeftOutlined />} onClick={onOtherMember}>{t('fd.otherMember')}</Button>
      </div>
      <h1 className="page-title" style={{ marginBottom: 4 }}>{t('gold.newTitle')}</h1>
      {m && <p className="muted" style={{ marginTop: 0 }}><Link to={`/members/${m.id}`}>{name(m.nameEn, m.nameKn)}</Link> · <span className="num">{m.memberNo}</span>{m.phone ? ` · ${m.phone}` : ''}</p>}

      {!latest ? (
        <Alert type="error" showIcon title={t('gold.noRate')} action={can('settings.edit') || sanctions ? <Link to="/settings/gold"><Button size="small">{t('gold.setRate')}</Button></Link> : undefined} />
      ) : (
        <div className={`gold-rate-strip${rateIsOld ? ' is-old' : ''}`}>
          <SafetyCertificateOutlined />
          <span>{t('gold.rateToday')} <strong className="num">₹ {formatMoney(latest.rate22k)}</strong> {t('gold.perGram22')}</span>
          <span className="muted small">{t('gold.rateSet', { date: dayjs(latest.effectiveOn).format('DD-MM-YYYY'), by: latest.setBy })}</span>
          {rateIsOld && <Tag color="orange">{t('gold.rateOld')}</Tag>}
          {(sanctions || can('settings.edit')) && <Link to="/settings/gold" className="small">{t('gold.changeRate')}</Link>}
        </div>
      )}

      <div className="gold-new-grid">
        <div className="gold-new-main">
          <Card size="small" title={t('gold.scheme')}>
            <Radio.Group value={schemeCode} onChange={e => { setScheme(e.target.value); setMonths(null) }} className="gold-schemes">
              {active.map(s => (
                <Radio.Button key={s.code} value={s.code}>
                  <strong>{name(s.nameEn, s.nameKn)}</strong>
                  <span className="small muted">{Number(s.rate).toFixed(2)}% · {t('gold.upTo', { months: s.maxMonths })} · {t('gold.ltvShort', { ltv: Number(s.maxLtv) })}</span>
                </Radio.Button>
              ))}
            </Radio.Group>
          </Card>

          <Card size="small" title={t('gold.ornaments')} style={{ marginTop: 12 }}
            extra={<Button size="small" icon={<PlusOutlined />} onClick={() => setRows(rs => [...rs, blank(Math.max(...rs.map(r => r.key)) + 1)])}>{t('gold.addOrnament')}</Button>}>
            <div className="gold-items">
              <div className="gold-items-head">
                <span>{t('gold.kind')}</span><span>{t('gold.description')}</span><span>{t('gold.pieces')}</span>
                <span>{t('gold.gross')}</span><span>{t('gold.deduction')}</span><span>{t('gold.carat')}</span><span>{t('gold.net')}</span><span>{t('gold.value')}</span><span />
              </div>
              {rows.map((r, i) => {
                const net = (r.grossWeight ?? 0) - (r.deduction ?? 0)
                // This row's place among the rows that have a weight is its place in the valuation
                const idx = rows.slice(0, i).filter(x => (x.grossWeight ?? 0) > 0).length
                return (
                  <div key={r.key} className="gold-item-row">
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.kind')}</span>
                      <Select value={r.kind} onChange={(v: GoldKind) => setRow(r.key, { kind: v })} aria-label={t('gold.kind')}
                        options={GOLD_KINDS.map(k => ({ value: k, label: t(`gold.kinds.${k}`) }))} /></label>
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.description')}</span>
                      <Input value={r.description ?? ''} onChange={e => setRow(r.key, { description: e.target.value || null })} placeholder={t('gold.descriptionHint')} aria-label={t('gold.description')} /></label>
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.pieces')}</span>
                      <InputNumber min={1} max={99} value={r.pieces} onChange={v => setRow(r.key, { pieces: v ?? 1 })} aria-label={t('gold.pieces')} /></label>
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.gross')}</span>
                      <InputNumber min={0.001} max={2000} step={0.1} precision={3} value={r.grossWeight} onChange={v => setRow(r.key, { grossWeight: v })} placeholder="0.000" aria-label={t('gold.gross')} /></label>
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.deduction')}</span>
                      <InputNumber min={0} max={2000} step={0.1} precision={3} value={r.deduction} onChange={v => setRow(r.key, { deduction: v })} aria-label={t('gold.deduction')} /></label>
                    <label className="gold-cell"><span className="gold-cell-label">{t('gold.carat')}</span>
                      <Select value={r.carat} onChange={v => setRow(r.key, { carat: v })} options={CARATS.map(c => ({ value: c, label: `${c} ct` }))} aria-label={t('gold.carat')} /></label>
                    <span className="num">{net > 0 ? net.toFixed(3) : '—'}</span>
                    <span className="num">{(r.grossWeight ?? 0) > 0 && valueOf(idx) ? `₹ ${formatMoney(valueOf(idx)!)}` : '—'}</span>
                    <Button type="text" danger icon={<DeleteOutlined />} disabled={rows.length === 1} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))} aria-label={t('gold.remove')} />
                  </div>
                )
              })}
            </div>
            <p className="muted small" style={{ margin: '8px 0 0' }}>{t('gold.weighHint')}</p>
          </Card>

          <Card size="small" title={<span>{t('gold.p.title')} <span className="req-mark">*</span></span>} style={{ marginTop: 12 }}
            extra={<span className="muted small num">{photos.length} / {MAX_GOLD_PHOTOS}</span>}>
            <GoldPhotoPicker value={photos} onChange={setPhotos} />
          </Card>

          <Card size="small" title={t('gold.handling')} style={{ marginTop: 12 }}>
            <div className="form-row three">
              <label className="field"><span>{t('gold.packetNo')} <span className="req-mark">*</span></span>
                <Input value={packet} onChange={e => setPacket(e.target.value.toUpperCase())} maxLength={30} className="num gold-packet-input" status={packet.trim() ? undefined : 'error'} />
                <small className="muted">{t('gold.packetHint')}</small></label>
              <label className="field"><span>{t('gold.appraiser')}</span><Input value={appraiser} onChange={e => setAppraiser(e.target.value)} maxLength={120} /></label>
              <label className="field"><span>{t('gold.remarks')}</span><Input value={remarks} onChange={e => setRemarks(e.target.value)} maxLength={300} /></label>
            </div>
          </Card>
        </div>

        <aside className="gold-new-side">
          <Card size="small" title={t('gold.valuation')} className="gold-valuation">
            {!q && <p className="muted">{quote.isFetching ? t('gold.valuing') : t('gold.enterWeight')}</p>}
            {quote.isError && <Alert type="error" showIcon title={errorText(quote.error)} />}
            {q && (
              <>
                <dl className="fd-quote">
                  <div><dt>{t('gold.weights')}</dt><dd className="num">{Number(q.grossWeight).toFixed(3)} / {Number(q.netWeight).toFixed(3)} g</dd></div>
                  <div><dt>{t('gold.fine22')}</dt><dd className="num">{Number(q.fineWeight).toFixed(3)} g</dd></div>
                  <div><dt>{t('gold.goldValue')}</dt><dd className="num">₹ {formatMoney(q.goldValue)}</dd></div>
                </dl>
                <div className="gold-limits">
                  <div><span>{t('gold.ltvLimit', { ltv: Number(active.find(s => s.code === q.schemeCode)?.maxLtv ?? 0) })}</span><span className="num">₹ {formatMoney(q.ltvLimit)}</span></div>
                  {q.perGramLimit && <div><span>{t('gold.perGramLimit', { cap: formatMoney(active.find(s => s.code === q.schemeCode)?.perGramCap ?? '0') })}</span><span className="num">₹ {formatMoney(q.perGramLimit)}</span></div>}
                  {q.schemeLimit && <div><span>{t('gold.schemeLimit')}</span><span className="num">₹ {formatMoney(q.schemeLimit)}</span></div>}
                  <div className="is-total"><span>{t('gold.eligible')}</span><strong className="num">₹ {formatMoney(q.eligible)}</strong></div>
                </div>

                <label className="field" style={{ marginTop: 12 }}>
                  <span>{t('gold.loanAmount')}</span>
                  <InputNumber size="large" min={1} max={Number(q.eligible)} precision={0} value={amount ?? Number(q.eligible)} style={{ width: '100%' }}
                    onChange={v => setAmount(v)} prefix="₹" aria-label={t('gold.loanAmount')} />
                </label>
                {amount !== null && amount < Number(q.eligible) && <Button type="link" size="small" style={{ padding: 0 }} onClick={() => setAmount(null)}>{t('gold.useFull')}</Button>}
                <label className="field">
                  <span>{t('gold.months')}</span>
                  <InputNumber min={1} max={active.find(s => s.code === q.schemeCode)?.maxMonths} value={months ?? q.months} onChange={v => setMonths(v)} style={{ width: '100%' }} />
                </label>

                <dl className="fd-quote" style={{ marginTop: 8 }}>
                  <div><dt>{t('gold.rate')}</dt><dd className="num">{Number(q.rate).toFixed(2)}% {t('fd.perYear')}</dd></div>
                  <div><dt>{t('gold.monthlyInterest')}</dt><dd className="num">₹ {formatMoney(q.monthlyInterest)}</dd></div>
                  <div><dt>{t('gold.dueOn')}</dt><dd className="num">{dayjs(q.dueDate).format('DD-MM-YYYY')}</dd></div>
                  <div><dt>{t('gold.processingFee')}</dt><dd className="num">− ₹ {formatMoney(q.processingFee)}</dd></div>
                  <div><dt>{t('gold.appraisalFee')}</dt><dd className="num">− ₹ {formatMoney(q.appraisalFee)}</dd></div>
                  <div className="big"><dt>{t('gold.netPayout')}</dt><dd className="num">₹ {formatMoney(q.netPayout)}</dd></div>
                  {q.ltv && <div><dt>{t('gold.ltvNow')}</dt><dd className="num">{Number(q.ltv).toFixed(1)}%</dd></div>}
                </dl>
                {q.problem && <Alert type="warning" showIcon title={q.problem} style={{ marginTop: 8 }} />}
                <p className="muted small" style={{ margin: '8px 0 0' }}>{t('gold.termsHint', { penal: Number(q.penalRate).toFixed(2), days: q.minInterestDays })}</p>
              </>
            )}

            <div className="field-heading" style={{ marginTop: 12 }}>{t('gold.payBy')}</div>
            <Radio.Group value={to} onChange={e => setTo(e.target.value)} optionType="button"
              options={[{ value: 'CASH', label: t('fd.toCash') }, { value: 'SB', label: t('fd.toSb') }]} />

            <Button type="primary" size="large" block style={{ marginTop: 16 }} disabled={!canSubmit} loading={submit.isPending}
              onClick={() => submit.mutate()}>
              {sanctions ? t('gold.sanctionAndPay', { amount: formatMoney(q ? q.netPayout : '0') }) : t('gold.sendForSanction')}
            </Button>
            {q && !q.problem && photos.length === 0 && <Alert type="warning" showIcon style={{ marginTop: 8 }} title={t('gold.p.needOne')} />}
            {!sanctions && <p className="muted small" style={{ margin: '6px 0 0' }}>{t('gold.managerSanctions')}</p>}
            {lend > 0 && q && <p className="muted small" style={{ margin: '6px 0 0' }}>{t('gold.loanOf', { amount: formatMoney(String(lend)) })}</p>}
          </Card>
        </aside>
      </div>
    </div>
  )
}

import { ArrowLeftOutlined } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Select, Skeleton } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import type { MemberDetail } from '../../api/types'
import { MemberPicker } from '../../components/MemberPicker'
import { useErrorText, useLocalName } from '../../i18n'
import { formatMoney } from '../../lib/money'
import type { PgAgent, PgScheme, PgView } from './types'

/** New pigmy account: the member, the scheme, the daily amount and the agent who will collect. */
export default function PigmyNew() {
  const { t } = useTranslation()
  const [params] = useSearchParams()
  const [picked, setPicked] = useState<number | null>(params.get('member') ? Number(params.get('member')) : null)
  if (!picked) return <MemberPicker title={t('pg.newTitle')} intro={t('pg.pickMember')} onPick={setPicked} />
  return <PigmyForm memberId={picked} onOtherMember={() => setPicked(null)} />
}

function PigmyForm({ memberId, onOtherMember }: { memberId: number; onOtherMember: () => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const member = useQuery({ queryKey: ['member', String(memberId)], queryFn: () => api<MemberDetail>(`/members/${memberId}`) })
  const schemes = useQuery({ queryKey: ['pg-schemes'], queryFn: () => api<PgScheme[]>('/pigmy/schemes') })
  const agents = useQuery({ queryKey: ['pg-agents'], queryFn: () => api<PgAgent[]>('/pigmy/agents') })
  const active = (schemes.data ?? []).filter(s => s.isActive)
  const activeAgents = (agents.data ?? []).filter(a => a.isActive)
  const [scheme, setScheme] = useState<string | null>(null)
  const code = scheme ?? active[0]?.code ?? null
  const s = active.find(x => x.code === code)
  const [daily, setDaily] = useState<number | null>(50)
  const [agent, setAgent] = useState<number | null>(null)
  const agentId = agent ?? (activeAgents.length === 1 ? activeAgents[0].id : null)
  const open = useMutation({
    mutationFn: () => api<PgView>('/pigmy', { body: { memberId, schemeCode: code, dailyAmount: daily, agentId } }),
    onSuccess: r => { message.success(t('pg.openedOk', { no: r.accountNo })); nav(`/pigmy/${r.accountNo}`) },
    onError: e => message.error(errorText(e)),
  })
  const m = member.data
  if (member.isLoading || schemes.isLoading || agents.isLoading) return <div className="page"><Skeleton active /></div>
  const tooSmall = !!s && (daily ?? 0) < Number(s.minDaily)
  const months = s?.months ?? 12
  const roughly = (daily ?? 0) * 30 * months

  return (
    <div className="page page-wide">
      <div className="voucher-actions"><Button icon={<ArrowLeftOutlined />} onClick={onOtherMember}>{t('fd.otherMember')}</Button></div>
      <h1 className="page-title" style={{ marginBottom: 4 }}>{t('pg.newTitle')}</h1>
      {m && <p className="muted" style={{ marginTop: 0 }}><Link to={`/members/${m.id}`}>{name(m.nameEn, m.nameKn)}</Link> · <span className="num">{m.memberNo}</span>{m.phone ? ` · ${m.phone}` : ''}</p>}
      {activeAgents.length === 0 && <Alert type="warning" showIcon style={{ marginBottom: 12 }} title={t('pg.noAgents')} action={<Button size="small" onClick={() => nav('/pigmy/agents')}>{t('pg.agentsTitle')}</Button>} />}
      <div className="rd-new-grid">
        <div>
          <Card size="small" title={t('pg.scheme')}>
            <div className="scheme-cards" role="radiogroup" aria-label={t('pg.scheme')}>
              {active.map(x => (
                <button key={x.code} type="button" role="radio" aria-checked={code === x.code} className={`scheme-card${code === x.code ? ' active' : ''}`} onClick={() => setScheme(x.code)}>
                  <strong>{name(x.nameEn, x.nameKn)}</strong>
                  <span className="scheme-card-rate num">{Number(x.rate).toFixed(2)}%</span>
                  <span className="muted small">{t('fd.months', { count: x.months })} · {t('pg.fromDaily', { amount: Number(x.minDaily).toFixed(0) })}</span>
                </button>
              ))}
            </div>
          </Card>
          <Card size="small" title={t('pg.dailyTitle')} style={{ marginTop: 12 }}>
            <div className="form-row">
              <label className="field">
                <span>{t('pg.daily')}</span>
                <InputNumber size="large" min={1} precision={0} step={10} prefix="₹" value={daily} onChange={setDaily} style={{ width: '100%' }} />
              </label>
              <label className="field">
                <span>{t('pg.agent')}</span>
                <Select size="large" value={agentId} onChange={setAgent} placeholder={t('pg.pickAgent')}
                  options={activeAgents.map(a => ({ value: a.id, label: `${a.fullName}${a.area ? ` · ${a.area}` : ''}` }))} />
              </label>
            </div>
            <div className="rd-quick">
              {[10, 20, 50, 100, 200].map(v => <Button key={v} size="small" onClick={() => setDaily(v)}>₹ {v}</Button>)}
            </div>
            {tooSmall && <Alert type="warning" showIcon style={{ marginTop: 8 }} title={t('pg.tooSmall', { amount: Number(s!.minDaily).toFixed(0) })} />}
          </Card>
        </div>
        <Card size="small" title={t('pg.terms')} className="rd-quote">
          {s && (
            <dl className="fd-quote">
              <div><dt>{t('rd.rate')}</dt><dd className="num">{Number(s.rate).toFixed(2)}% {t('pg.onDaily')}</dd></div>
              <div><dt>{t('pg.runsTill')}</dt><dd className="num">{dayjs().add(months, 'month').format('DD-MM-YYYY')}</dd></div>
              <div><dt>{t('pg.ifEveryDay')}</dt><dd className="num">≈ ₹ {formatMoney(String(roughly))}</dd></div>
              <div><dt>{t('pg.earlyBefore', { months: s.prematureMinMonths })}</dt><dd>{t('pg.earlyNone', { pct: Number(s.prematureDeduction).toFixed(1) })}</dd></div>
              <div><dt>{t('pg.earlyAfter')}</dt><dd>{t('pg.earlyCut', { cut: Number(s.prematureRateCut).toFixed(1) })}</dd></div>
            </dl>
          )}
          <p className="muted small">{t('pg.openHint')}</p>
          <Button type="primary" size="large" block style={{ marginTop: 12 }} disabled={!code || !daily || !agentId || tooSmall} loading={open.isPending} onClick={() => open.mutate()}>
            {t('pg.open')}
          </Button>
        </Card>
      </div>
    </div>
  )
}

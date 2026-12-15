import { ArrowLeftOutlined, PrinterOutlined, StopOutlined, UserOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Modal, Radio, Select, Skeleton, Space, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { api } from '../../api/client'
import { useBranchSession, useDrawer, useFdSchemes } from '../../api/queries'
import type { FdCloseResult, FdClosureQuote, FdView } from '../../api/types'
import { useSession } from '../../auth/session'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText, useLocalName } from '../../i18n'
import { amountInWords, formatMoney, newKey, toPaise } from '../../lib/money'

/** One FD: the certificate to print and hand over, its interest schedule, and closing or renewing it. */
export default function FdPage() {
  const { accountNo = '' } = useParams()
  const { t, i18n } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { can } = useSession()
  const drawer = useDrawer()
  const session = useBranchSession()
  const today = session.data?.day?.businessDate
  const schemes = useFdSchemes()
  const fd = useQuery({ queryKey: ['fd', accountNo], queryFn: () => api<FdView>(`/fd/${accountNo}`) })
  const [params, setParams] = useSearchParams()
  const [closing, setClosing] = useState(params.get('close') === '1')
  const [to, setTo] = useState<'SB' | 'CASH' | 'RENEW'>('SB')
  const [renewCode, setRenewCode] = useState<string | null>(null)
  const [renewMonths, setRenewMonths] = useState<number | null>(12)
  const [key, setKey] = useState(() => newKey('fdclose'))
  const quote = useQuery({ queryKey: ['fd-closure', accountNo], queryFn: () => api<FdClosureQuote>(`/fd/${accountNo}/closure`), enabled: closing })

  useEffect(() => {
    const el = document.createElement('style')
    el.textContent = '@page { size: A5 portrait; margin: 8mm; }'
    document.head.appendChild(el)
    return () => el.remove()
  }, [])

  const close = useMutation({
    mutationFn: () => {
      const s = schemes.data?.find(x => x.code === (renewCode ?? f?.schemeCode))
      const fixed = s && s.minDays === s.maxDays
      return api<FdCloseResult>(`/fd/${accountNo}/close`, {
        body: { to, renewSchemeCode: to === 'RENEW' ? renewCode ?? f?.schemeCode : null, renewMonths: to === 'RENEW' && !fixed ? renewMonths : null, renewDays: null, idempotencyKey: key },
      })
    },
    onSuccess: r => {
      setClosing(false); setKey(newKey('fdclose'))
      void qc.invalidateQueries({ queryKey: ['fd'] }); void qc.invalidateQueries({ queryKey: ['member'] })
      message.success(r.newAccountNo ? t('fd.renewedOk', { no: r.newAccountNo }) : t('fd.closedOk', { amount: formatMoney(r.payable) }))
      if (r.newAccountNo) nav(`/fd/${r.newAccountNo}`)
    },
    onError: e => message.error(errorText(e)),
  })

  if (fd.isLoading) return <div className="page"><Skeleton active /></div>
  const f = fd.data
  if (!f) return <div className="page"><Alert type="error" showIcon title={errorText(fd.error)} /></div>
  const q = quote.data
  const both = (key: string) => i18n.language === 'kn' ? `${t(key, { lng: 'kn' })} / ${t(key, { lng: 'en' })}` : `${t(key, { lng: 'en' })} / ${t(key, { lng: 'kn' })}`

  return (
    <div className="page voucher-page">
      <div className="voucher-actions no-print">
        <Button icon={<ArrowLeftOutlined />} onClick={() => nav(-1)}>{t('common.back')}</Button>
        <Space wrap>
          <Link to={`/members/${f.memberId}`}><Button icon={<UserOutlined />}>{t('fd.member')}</Button></Link>
          {f.status === 'ACTIVE' && can('txn.post') && <Button danger icon={<StopOutlined />} onClick={() => { setTo('SB'); setRenewCode(null); setClosing(true) }}>{t('fd.closeOrRenew')}</Button>}
          <Button type="primary" icon={<PrinterOutlined />} onClick={() => window.print()}>{t('fd.printCertificate')}</Button>
        </Space>
      </div>

      {f.status === 'CLOSED' && (
        <Alert className="no-print" type="info" showIcon style={{ marginBottom: 12 }}
          title={<>{t(f.closureType === 'PREMATURE' ? 'fd.closedEarly' : 'fd.closedMaturity', { date: dayjs(f.closedOn).format('DD-MM-YYYY') })}
            {f.closeVoucherId && <> · <Link to={`/books/vouchers/${f.closeVoucherId}`}>{f.closeVoucherNo}</Link></>}
            {f.renewedTo && <> · {t('fd.renewedAs')} <Link to={`/fd/${f.renewedTo}`}>{f.renewedTo}</Link></>}</>} />
      )}

      <article className={`voucher-sheet fd-certificate${f.status === 'CLOSED' ? ' is-reversed is-closed' : ''}`}>
        <Letterhead branch={{ code: f.branchCode }} />
        <div className="voucher-title-row"><div className="voucher-title">{both('fd.certificate')}</div></div>
        <dl className="voucher-meta">
          <div><dt>{t('fd.fdNo')}</dt><dd className="num">{f.accountNo}</dd></div>
          <div><dt>{t('fd.opens')}</dt><dd className="num">{dayjs(f.openedOn).format('DD-MM-YYYY')}</dd></div>
          <div className="wide"><dt>{t('fd.depositor')}</dt><dd>{name(f.memberName, f.memberNameKn)} · <span className="num">{f.memberNo}</span>{f.fatherOrSpouse ? ` · ${f.fatherOrSpouse}` : ''}</dd></div>
          <div className="wide"><dt>{t('fd.scheme')}</dt><dd>{name(f.schemeNameEn, f.schemeNameKn)} · {t(`fd.modes.${f.interestMode}`)}</dd></div>
        </dl>
        <table className="voucher-table fd-terms">
          <tbody>
            <tr><td>{t('fd.principal')}</td><td className="num">₹ {formatMoney(f.principal)}</td></tr>
            <tr><td>{t('fd.rate')}{f.premiumKind && <span className="muted small"> ({t(`fd.premium.${f.premiumKind}`, { rate: Number(f.premium).toFixed(2) })})</span>}</td><td className="num">{Number(f.rate).toFixed(2)}% {t('fd.perYear')}</td></tr>
            <tr><td>{t('fd.period')}</td><td className="num">{t('fd.days', { count: f.tenureDays })}</td></tr>
            <tr><td>{t('fd.matures')}</td><td className="num">{dayjs(f.maturityDate).format('DD-MM-YYYY')}</td></tr>
            {f.interestMode !== 'CUMULATIVE' && f.schedule[0] && <tr><td>{t(`fd.every.${f.interestMode}`)}</td><td className="num">₹ {formatMoney(f.schedule[0].interest)} → {f.payoutAccountNo}</td></tr>}
            <tr className="strong"><td>{t('fd.maturityAmount')}</td><td className="num">₹ {formatMoney(f.maturityAmount)}</td></tr>
          </tbody>
        </table>
        <p className="voucher-words">{amountInWords(toPaise(f.principal) ?? 0)}</p>
        <p className="muted small fd-fineprint">{t('fd.terms')}</p>
        <footer className="voucher-signs three">
          <div><span /> {t('fd.sign.clerk')}</div>
          <div><span /> {t('vouchers.sign.secretary')}</div>
          <div><span /> {t('fd.sign.depositor')}</div>
        </footer>
        {f.openVoucherNo && <div className="voucher-printed muted small">{t('fd.receiptRef', { no: f.openVoucherNo })}</div>}
      </article>

      {f.interestMode !== 'CUMULATIVE' && (
        <Card className="no-print" title={t('fd.schedule')} style={{ marginTop: 16 }}>
          <Table size="small" rowKey="no" pagination={false} dataSource={f.schedule} scroll={{ y: 320 }}
            columns={[
              { title: '#', dataIndex: 'no', width: 50 },
              { title: t('fd.periodCol'), render: (_, p) => <span className="num">{dayjs(p.from).format('DD-MM-YYYY')} – {dayjs(p.to).format('DD-MM-YYYY')}</span> },
              { title: t('fd.interest'), align: 'right', render: (_, p) => <span className="num">₹ {formatMoney(p.interest)}</span> },
              { title: '', width: 110, render: (_, p) => !dayjs(p.to).isAfter(dayjs(f.paidTill)) ? <Tag color="green">{t('fd.paid')}</Tag>
                : today && !dayjs(p.to).isAfter(dayjs(today)) ? <Tag color="orange">{t('fd.due')}</Tag> : <span className="muted small">{t('fd.upcoming')}</span> },
            ]} />
        </Card>
      )}

      <Modal open={closing && f.status === 'ACTIVE'} onCancel={() => { setClosing(false); if (params.has('close')) setParams({}, { replace: true }) }} title={t('fd.closeTitle', { no: f.accountNo })} width={560}
        okText={to === 'RENEW' ? t('fd.renew') : t('fd.closeAndPay')} okButtonProps={{ danger: q?.type === 'PREMATURE', disabled: !q?.allowed, loading: close.isPending }}
        onOk={() => close.mutate()}>
        {quote.isLoading && <Skeleton active />}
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
                {(() => {
                  const s = schemes.data?.find(x => x.code === (renewCode ?? f.schemeCode))
                  return s && s.minDays !== s.maxDays
                    ? <InputNumber min={1} value={renewMonths} onChange={setRenewMonths} addonAfter={t('fd.unitMonths')} aria-label={t('fd.period')} />
                    : <span className="muted">{s ? t('fd.days', { count: s.minDays }) : ''}</span>
                })()}
              </div>
            )}
            {q.type === 'MATURITY' && to !== 'RENEW' && <p className="muted small" style={{ marginTop: 8 }}>{t('fd.renewHint')}</p>}
          </>
        )}
      </Modal>
    </div>
  )
}

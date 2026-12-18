import { EyeOutlined, PrinterOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, DatePicker, Empty, Segmented, Skeleton, Space, Tag, Tooltip } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { Fragment, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import type { Passbook, PassbookAccount, PassbookEntry } from '../../api/types'
import { Money } from '../../components/Money'
import { useErrorText, useLocalName } from '../../i18n'
import { isLoan } from './shared'

type View = 'txn' | 'book'

/** All of a member's accounts, or just one when `account` is given (from that account's card). */
export function PassbookTab({ memberId, account, onAllAccounts }: { memberId: string; account?: string | null; onAllAccounts?: () => void }) {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const [view, setView] = useState<View>('txn')
  const [range, setRange] = useState<[Dayjs | null, Dayjs | null] | null>(null)
  const from = range?.[0]?.format('YYYY-MM-DD')
  const to = range?.[1]?.format('YYYY-MM-DD')

  const book = useQuery({
    queryKey: ['passbook', memberId, from, to],
    queryFn: () => api<Passbook>(`/members/${memberId}/passbook?${new URLSearchParams({ ...(from ? { from } : {}), ...(to ? { to } : {}) })}`),
  })

  // One account only: keep the vouchers that touch it, and only its lines
  const data = book.data && account ? {
    ...book.data,
    accounts: book.data.accounts.filter(a => a.accountNo === account),
    entries: book.data.entries
      .filter(e => e.lines.some(l => l.accountNo === account))
      .map(e => ({ ...e, lines: e.lines.filter(l => l.accountNo === account) })),
  } : book.data

  return (
    <div className="passbook">
      <div className="passbook-bar no-print">
        <Segmented<View>
          value={view} onChange={setView}
          options={[{ value: 'txn', label: t('member.pb.byTxn') }, { value: 'book', label: t('member.pb.book') }]}
        />
        <Space wrap>
          <DatePicker.RangePicker
            value={range} onChange={v => setRange(v)} format="DD-MM-YYYY" allowEmpty={[true, true]}
            placeholder={[t('member.pb.from'), t('member.pb.to')]}
          />
          <Button icon={<PrinterOutlined />} onClick={() => window.print()}>{t('common.print')}</Button>
        </Space>
      </div>
      {account && (
        <Alert type="info" showIcon className="no-print" style={{ marginBottom: 12 }}
          title={<>{t('member.pb.onlyAccount')} <span className="num">{account}</span></>}
          action={onAllAccounts && <Button size="small" onClick={onAllAccounts}>{t('member.pb.allAccounts')}</Button>} />
      )}
      {(from || to) && (
        <div className="print-only passbook-print-head">
          {t('member.pb.period')}: {from ? dayjs(from).format('DD-MM-YYYY') : '…'} – {to ? dayjs(to).format('DD-MM-YYYY') : '…'}
        </div>
      )}

      {book.isLoading && <Skeleton active />}
      {book.isError && <Alert type="error" showIcon title={errorText(book.error)} />}
      {data && (data.entries.length === 0
        ? <Empty style={{ margin: '40px 0' }} description={t('member.pb.empty')} />
        : view === 'txn' ? <ByTransaction data={data} /> : <BookView data={data} />)}
    </div>
  )
}

/** One row per voucher, its lines beneath: what a clerk needs to answer "what was this ₹305?". */
function ByTransaction({ data }: { data: Passbook }) {
  const { t } = useTranslation()
  const nav = useNavigate()
  const name = useLocalName()
  const accounts = new Map(data.accounts.map(a => [a.accountNo, a]))
  const entries = [...data.entries].reverse() // newest first on screen

  return (
    <div className="table-scroll">
      <table className="pb-table">
        <thead>
          <tr>
            <th>{t('member.pb.date')}</th>
            <th>{t('member.pb.details')}</th>
            <th>{t('member.pb.account')}</th>
            <th className="r">{t('member.pb.debit')}</th>
            <th className="r">{t('member.pb.credit')}</th>
            <th className="r">{t('member.pb.balance')}</th>
            <th className="c no-print"><span className="sr-only">{t('receipt.view')}</span></th>
          </tr>
        </thead>
        <tbody>
          {entries.map(e => (
            <Fragment key={e.voucherId}>
              {e.lines.map((l, i) => {
                const acct = accounts.get(l.accountNo)
                return (
                  <tr key={i} className={`${i === 0 ? 'pb-first' : ''}${e.reversed ? ' pb-reversed' : ''}`}>
                    {i === 0 && (
                      <td rowSpan={e.lines.length} className="pb-date">
                        <div>{dayjs(e.businessDate).format('DD MMM YYYY')}</div>
                        <div className="muted small">{dayjs(e.postedAt).format('h:mm a')}</div>
                      </td>
                    )}
                    {i === 0 && (
                      <td rowSpan={e.lines.length} className="pb-what">
                        <div>
                          <strong>{t(`events.${e.eventCode}`, { defaultValue: e.eventCode })}</strong>{' '}
                          <Tag>{modeLabel(e, t)}</Tag>
                          {e.reversed && <Tag color="red">{t('member.pb.reversed')}</Tag>}
                          {e.isReversal && <Tag color="orange">{t('member.pb.reversal')}</Tag>}
                        </div>
                        <div className="muted small"><span className="num">{e.voucherNo}</span> · {e.makerName}</div>
                        {e.narration && <div className="small">{e.narration}</div>}
                      </td>
                    )}
                    <td>
                      <div>{acct ? name(acct.nameEn, acct.nameKn) : l.productKind}</div>
                      <div className="num muted small">{l.accountNo}</div>
                    </td>
                    <td className="r"><Money value={l.debit} tone="dr" /></td>
                    <td className="r"><Money value={l.credit} tone="cr" /></td>
                    <td className="r">
                      <Money value={l.balance} />
                      {isLoan(l.productKind) && <div className="muted small">{t('member.outstanding')}</div>}
                    </td>
                    {i === 0 && (
                      <td rowSpan={e.lines.length} className="c pb-view no-print">
                        <Tooltip title={t('receipt.view')}>
                          <Button shape="circle" icon={<EyeOutlined />} aria-label={`${t('receipt.view')} ${e.voucherNo}`} onClick={() => nav(`/vouchers/${e.voucherId}`)} />
                        </Tooltip>
                      </td>
                    )}
                  </tr>
                )
              })}
            </Fragment>
          ))}
        </tbody>
      </table>
    </div>
  )
}

/**
 * The printed-passbook layout: one block of columns per account the member holds,
 * oldest first, with the opening balance when a from-date is chosen.
 */
function BookView({ data }: { data: Passbook }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const used = new Set(data.entries.flatMap(e => e.lines.map(l => l.accountNo)))
  const cols = data.accounts.filter(a => used.has(a.accountNo) || Number(a.openingBalance) !== 0)
  const heads = (a: PassbookAccount) => isLoan(a.productKind)
    ? [t('member.pb.given'), t('member.pb.repaid'), t('member.outstanding')]
    : [t('member.pb.credit'), t('member.pb.debit'), t('member.pb.balance')]

  return (
    <div className="table-scroll">
      <table className="pb-table pb-book">
        <thead>
          <tr>
            <th rowSpan={2}>#</th>
            <th rowSpan={2}>{t('member.pb.date')}</th>
            <th rowSpan={2}>{t('member.pb.voucher')}</th>
            {cols.map(a => (
              <th key={a.accountNo} colSpan={3} className="pb-acct-head">
                {name(a.nameEn, a.nameKn)}<div className="num muted small">{a.accountNo}</div>
              </th>
            ))}
          </tr>
          <tr>{cols.map(a => heads(a).map((h, i) => <th key={a.accountNo + i} className="r small">{h}</th>))}</tr>
        </thead>
        <tbody>
          {data.from && (
            <tr className="pb-opening">
              <td />
              <td>{dayjs(data.from).format('DD-MM-YYYY')}</td>
              <td>{t('member.pb.opening')}</td>
              {cols.map(a => <Fragment key={a.accountNo}><td /><td /><td className="r"><Money value={a.openingBalance} /></td></Fragment>)}
            </tr>
          )}
          {data.entries.map((e, n) => (
            <tr key={e.voucherId} className={e.reversed ? 'pb-reversed' : ''}>
              <td className="muted">{n + 1}</td>
              <td>{dayjs(e.businessDate).format('DD-MM-YYYY')}</td>
              <td className="num"><Link to={`/vouchers/${e.voucherId}`}>{e.voucherNo.split('/').pop()}</Link></td>
              {cols.map(a => {
                const l = e.lines.find(x => x.accountNo === a.accountNo)
                if (!l) return <Fragment key={a.accountNo}><td /><td /><td /></Fragment>
                // Deposit accounts: credit first (money in). Loans: debit first (loan given).
                const [first, second] = isLoan(a.productKind) ? [l.debit, l.credit] : [l.credit, l.debit]
                return (
                  <Fragment key={a.accountNo}>
                    <td className="r"><Money value={first} tone={isLoan(a.productKind) ? 'dr' : 'cr'} /></td>
                    <td className="r"><Money value={second} tone={isLoan(a.productKind) ? 'cr' : 'dr'} /></td>
                    <td className="r"><Money value={l.balance} /></td>
                  </Fragment>
                )
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function modeLabel(e: PassbookEntry, t: (k: string) => string) {
  return e.voucherType === 'RECEIPT' || e.voucherType === 'PAYMENT' ? t('member.pb.cash') : t('member.pb.transfer')
}

import { EyeOutlined, FileTextOutlined, RightOutlined } from '@ant-design/icons'
import { Alert, Button, Card, Col, Empty, Row, Tag } from 'antd'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import type { Account, DuplicateMatch, MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { Money } from '../../components/Money'
import { useLocalName } from '../../i18n'
import { fromPaise, toPaise } from '../../lib/money'
import { isLoan } from './shared'

export function AccountsTab({ m, sameMobile, onPassbook }: { m: MemberDetail; sameMobile: DuplicateMatch[]; onPassbook: (accountNo?: string) => void }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const nav = useNavigate()
  const { can } = useSession()

  const deposits = m.accounts.filter(a => !isLoan(a.productKind))
  const loans = m.accounts.filter(a => isLoan(a.productKind))
  const sum = (list: Account[]) => fromPaise(list.reduce((s, a) => s + (toPaise(a.balance) ?? 0), 0))

  return (
    <div className="member-accounts">
      <Row gutter={[16, 16]}>
        <Col xs={24} md={12}>
          <div className="total-tile">
            <div className="stat-label">{t('member.savingsTotal')}</div>
            <div className="total-figure"><Money value={sum(deposits)} /></div>
            <div className="muted">{t('member.savingsHint')}</div>
          </div>
        </Col>
        <Col xs={24} md={12}>
          <div className={`total-tile${loans.length ? ' total-tile-loan' : ''}`}>
            <div className="stat-label">{t('member.loansTotal')}</div>
            <div className="total-figure">{loans.length ? <Money value={sum(loans)} /> : <span className="muted">{t('member.noLoans')}</span>}</div>
            <div className="muted">{t('member.loansHint')}</div>
          </div>
        </Col>
      </Row>

      {sameMobile.length > 0 && (
        <Alert
          type="warning" showIcon style={{ marginTop: 16 }}
          title={t('member.sameMobile', { count: sameMobile.length })}
          description={<>
            <div>{t('member.sameMobileHint')}</div>
            <div className="same-mobile-list">
              {sameMobile.map(d => <Link key={d.id} to={`/members/${d.id}`}><span className="num">{d.memberNo}</span> {d.nameEn}</Link>)}
            </div>
          </>}
        />
      )}

      {m.accounts.length === 0
        ? <Empty style={{ marginTop: 32 }} description={t('member.noAccounts')} />
        : (
          <div className="account-list">
            {[...deposits, ...loans].map(a => {
              // The whole card opens the loan or deposit; savings and shares open their own passbook
              const open = () => a.link ? nav(a.link) : onPassbook(a.accountNo)
              return (
                <Card key={a.accountNo} size="small" hoverable onClick={open}
                  className={`${isLoan(a.productKind) ? 'account-card loan' : 'account-card'} clickable`}
                  role="link" tabIndex={0} aria-label={`${name(a.productNameEn, a.productNameKn)} ${a.accountNo}`}
                  onKeyDown={e => { if (e.key === 'Enter') open() }}>
                  <div className="account-card-main">
                    <div>
                      <div className="account-product">{name(a.productNameEn, a.productNameKn)}</div>
                      <div className="num muted">{a.accountNo}{a.status !== 'ACTIVE' && <Tag style={{ marginLeft: 8 }}>{t(`member.acStatus.${a.status}`)}</Tag>}</div>
                    </div>
                    <div className="account-balance">
                      <div className="stat-label">{isLoan(a.productKind) ? t('member.outstanding') : t('member.balance')}</div>
                      <strong><Money value={a.balance} /></strong>
                    </div>
                    <RightOutlined className="account-card-go" aria-hidden />
                  </div>
                  <div className="account-card-actions" onClick={e => e.stopPropagation()}>
                    {a.link && <Button size="small" icon={<EyeOutlined />} onClick={() => nav(a.link!)}>{t(isLoan(a.productKind) ? 'member.viewLoan' : 'member.viewDetails')}</Button>}
                    <Button size="small" type="link" icon={<FileTextOutlined />} onClick={() => onPassbook(a.accountNo)}>{t('member.viewPassbook')}</Button>
                    {a.productKind === 'SAVINGS' && can('txn.post') && a.status === 'ACTIVE' &&
                      <Button size="small" onClick={() => nav(`/counter?account=${a.accountNo}`)}>{t('member.openCounter')}</Button>}
                  </div>
                </Card>
              )
            })}
          </div>
        )}
    </div>
  )
}

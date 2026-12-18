import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'

/**
 * In a pay or close window: the member brought a cheque. A cheque is not taken here; it goes into the cheque register,
 * and once the bank credits it to the member's savings, the loan is paid from savings in this same window.
 */
export function ChequeHint({ memberId, accountNo, closing, amount }: { memberId: number; accountNo: string | null; closing: boolean; amount: string | number }) {
  const { t } = useTranslation()
  const q = new URLSearchParams({ member: String(memberId), purpose: closing ? 'LOAN_CLOSE' : 'LOAN_PAYMENT', amount: String(amount) })
  if (accountNo) q.set('for', accountNo)
  return (
    <p className="muted small" style={{ margin: '10px 0 0' }}>
      {t('chq.hint')} <Link to={`/cheques/new?${q}`}>{t('chq.hintLink')}</Link>
    </p>
  )
}

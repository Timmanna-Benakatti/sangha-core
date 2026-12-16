import type { GoldView } from '../../api/types'

/** Each gold loan register has its own address, so the menu can link straight to it. */
export const GOLD_PATHS: Record<GoldView, string> = {
  ACTIVE: '/gold', PENDING: '/gold/pending', OVERDUE: '/gold/overdue', SOON: '/gold/due-soon', CLOSED: '/gold/closed', ALL: '/gold/all',
}

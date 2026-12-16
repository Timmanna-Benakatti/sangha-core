import type { RdViewKind } from '../../api/types'

export const RD_PATHS: Record<RdViewKind, string> = {
  ACTIVE: '/rd', DUE: '/rd/due', DEFAULT: '/rd/stopped', MATURED: '/rd/matured', CLOSED: '/rd/closed', ALL: '/rd/all',
}

import type { ThemeConfig } from 'antd'

// Palette drawn from the co-operative's own world: passbook green covers,
// ledger ink, and marigold for the one thing staff must always notice (the business day).
export const colors = {
  ledger: '#1E5B4F',
  ledgerDark: '#163F37',
  ink: '#18211F',
  paper: '#F5F7F4',
  rule: '#D7DDD6',
  marigold: '#F4C04E',
  credit: '#1F7A4D',
  debit: '#B3261E',
}

export const fontFamily = "'IBM Plex Sans', 'Noto Sans Kannada', system-ui, sans-serif"

export const theme: ThemeConfig = {
  token: {
    colorPrimary: colors.ledger,
    colorText: colors.ink,
    colorBgLayout: colors.paper,
    colorBorderSecondary: colors.rule,
    colorSuccess: colors.credit,
    colorSuccessBg: '#E9F4EE',
    colorSuccessBorder: '#B9DBC7',
    colorError: colors.debit,
    colorWarning: '#B26B00',
    fontFamily,
    fontSize: 15,
    borderRadius: 6,
    controlHeight: 38,
  },
  components: {
    Layout: { siderBg: colors.ledgerDark, headerBg: '#FFFFFF', headerHeight: 60, headerPadding: '0 24px' },
    Menu: {
      darkItemBg: colors.ledgerDark,
      darkItemSelectedBg: colors.ledger,
      darkItemColor: 'rgba(255,255,255,0.78)',
      itemHeight: 44,
    },
    Table: { headerBg: '#EEF2ED', rowHoverBg: '#F3F7F2' },
    Card: { headerFontSize: 16 },
  },
}

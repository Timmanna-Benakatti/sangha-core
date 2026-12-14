import type { Messages } from './en'

// Kannada interface text. Have the sangha's staff review terms before go-live;
// office usage differs (for example ಜಮಾ / ಖರ್ಚು vs ಜಮೆ / ನಾವೆ).
const kn: Messages = {
  app: { name: 'ಸಂಘ', tagline: 'ಪತ್ತಿನ ಸಹಕಾರಿ ಸಂಘ' },
  common: {
    save: 'ಉಳಿಸಿ', cancel: 'ರದ್ದುಮಾಡಿ', search: 'ಹುಡುಕಿ', back: 'ಹಿಂದಕ್ಕೆ', print: 'ಮುದ್ರಿಸಿ', close: 'ಮುಚ್ಚಿ',
    loading: 'ಲೋಡ್ ಆಗುತ್ತಿದೆ…', retry: 'ಮತ್ತೆ ಪ್ರಯತ್ನಿಸಿ', yes: 'ಹೌದು', no: 'ಇಲ್ಲ', optional: 'ಐಚ್ಛಿಕ',
    amount: 'ಮೊತ್ತ', date: 'ದಿನಾಂಕ', narration: 'ಟಿಪ್ಪಣಿ', balance: 'ಶಿಲ್ಕು', status: 'ಸ್ಥಿತಿ',
    debit: 'ಖರ್ಚು', credit: 'ಜಮಾ', total: 'ಒಟ್ಟು', rupees: '₹',
  },
  lang: { kn: 'ಕನ್ನಡ', en: 'English', switch: 'ಭಾಷೆ' },
  login: {
    title: 'ಲಾಗಿನ್', sangha: 'ಸಂಘದ ಕೋಡ್', username: 'ಬಳಕೆದಾರ ಹೆಸರು', password: 'ಪಾಸ್‌ವರ್ಡ್',
    submit: 'ಲಾಗಿನ್ ಮಾಡಿ', sanghaHelp: 'ನಿರ್ವಾಹಕರು ನೀಡಿದ ಕೋಡ್, ಉದಾ: sadguru-sai',
  },
  nav: {
    today: 'ಇಂದು', counter: 'ಕೌಂಟರ್', members: 'ಸದಸ್ಯರು', admit: 'ಸದಸ್ಯರ ಸೇರ್ಪಡೆ',
    approvals: 'ಅನುಮೋದನೆಗಳು', trialBalance: 'ತಾಳೆ ಪಟ್ಟಿ', dayBook: 'ದಿನವಹಿ', signOut: 'ಲಾಗ್ ಔಟ್',
    branch: 'ಶಾಖೆ',
  },
  day: {
    open: 'ದಿನ ತೆರೆದಿದೆ', closed: 'ದಿನ ಮುಚ್ಚಿದೆ', none: 'ಇನ್ನೂ ವ್ಯವಹಾರ ದಿನ ತೆರೆದಿಲ್ಲ',
    openDay: 'ದಿನ ತೆರೆಯಿರಿ', closeDay: 'ದಿನ ಮುಚ್ಚಿರಿ', date: 'ವ್ಯವಹಾರ ದಿನಾಂಕ',
    closeConfirm: '{{date}} ಮುಚ್ಚಬೇಕೆ? ಮುಚ್ಚಿದ ನಂತರ ಈ ದಿನಕ್ಕೆ ಯಾರೂ ವ್ಯವಹಾರ ಬರೆಯಲಾಗದು.',
    opened: 'ವ್ಯವಹಾರ ದಿನ {{date}} ತೆರೆಯಲಾಗಿದೆ', closedMsg: 'ವ್ಯವಹಾರ ದಿನ {{date}} ಮುಚ್ಚಲಾಗಿದೆ',
    notOpenHint: 'ವ್ಯವಸ್ಥಾಪಕರು ದಿನ ತೆರೆಯುವವರೆಗೆ ವ್ಯವಹಾರಗಳು ನಿಂತಿವೆ.',
  },
  today: {
    greeting: 'ನಮಸ್ಕಾರ, {{name}}', drawer: 'ನಿಮ್ಮ ಬಳಿ ಇರುವ ನಗದು', noDrawer: 'ಈ ಶಾಖೆಯಲ್ಲಿ ನಿಮಗೆ ನಗದು ಪೆಟ್ಟಿಗೆ ಇಲ್ಲ',
    pending: 'ಅನುಮೋದನೆಗೆ ಕಾಯುತ್ತಿವೆ', quick: 'ಇಲ್ಲಿಂದ ಪ್ರಾರಂಭಿಸಿ',
  },
  counter: {
    title: 'ಕೌಂಟರ್', find: 'ಖಾತೆ ಸಂಖ್ಯೆ', findPlaceholder: 'SB-KLD-000001', lookup: 'ಖಾತೆ ಹುಡುಕಿ',
    deposit: 'ಜಮಾ', withdraw: 'ಹಿಂಪಡೆ', available: 'ಹಿಂಪಡೆಯಬಹುದಾದ ಮೊತ್ತ', minNote: 'ಕನಿಷ್ಠ ಶಿಲ್ಕು ಉಳಿಯುತ್ತದೆ',
    confirmDeposit: '{{name}} ಅವರಿಂದ {{amount}} ನಗದು ಪಡೆಯಬೇಕೆ?', confirmWithdraw: '{{name}} ಅವರಿಗೆ {{amount}} ನಗದು ಪಾವತಿಸಬೇಕೆ?',
    posted: 'ಆಯಿತು. ಓಚರ್ {{voucher}}', pendingApproval: 'ಅನುಮೋದನೆಗೆ ಕಳುಹಿಸಲಾಗಿದೆ. ವ್ಯವಸ್ಥಾಪಕರು ಅನುಮೋದಿಸಿದ ನಂತರವೇ ಪಾವತಿಸಿ.',
    newBalance: 'ಹೊಸ ಶಿಲ್ಕು', inWords: 'ಅಕ್ಷರಗಳಲ್ಲಿ', invalidAmount: '1500 ಅಥವಾ 1500.50 ರೀತಿ ಮೊತ್ತ ನಮೂದಿಸಿ',
    onlySavings: 'ಇಲ್ಲಿ ಜಮಾ ಮತ್ತು ಹಿಂಪಡೆತ ಉಳಿತಾಯ ಖಾತೆಗಳಿಗೆ ಮಾತ್ರ.', statement: 'ಖಾತೆ ವಿವರಣೆ',
    another: 'ಮುಂದಿನ ಗ್ರಾಹಕ',
  },
  members: {
    title: 'ಸದಸ್ಯರು', searchPlaceholder: 'ಹೆಸರು, ಸದಸ್ಯ ಸಂಖ್ಯೆ, ಫೋನ್ ಅಥವಾ ಖಾತೆ ಸಂಖ್ಯೆ', memberNo: 'ಸದಸ್ಯ ಸಂ.',
    name: 'ಹೆಸರು', phone: 'ಫೋನ್', joined: 'ಸೇರಿದ ದಿನಾಂಕ', accounts: 'ಖಾತೆಗಳು', empty: 'ಯಾವ ಸದಸ್ಯರೂ ಸಿಗಲಿಲ್ಲ. ಕಾಗುಣಿತ ಪರಿಶೀಲಿಸಿ ಅಥವಾ ಹೊಸ ಸದಸ್ಯರನ್ನು ಸೇರಿಸಿ.',
    homeBranch: 'ಮೂಲ ಶಾಖೆ', aadhaar: 'ಆಧಾರ್ (ಕೊನೆಯ 4)', fatherOrSpouse: 'ತಂದೆ ಅಥವಾ ಪತಿ/ಪತ್ನಿ',
  },
  admit: {
    title: 'ಸದಸ್ಯರ ಸೇರ್ಪಡೆ', person: 'ಸದಸ್ಯರ ವಿವರ', nameEn: 'ಹೆಸರು (ಇಂಗ್ಲಿಷ್)', nameKn: 'ಹೆಸರು (ಕನ್ನಡ)',
    gender: 'ಲಿಂಗ', male: 'ಪುರುಷ', female: 'ಮಹಿಳೆ', other: 'ಇತರೆ', dob: 'ಹುಟ್ಟಿದ ದಿನಾಂಕ', phone: 'ಮೊಬೈಲ್ ಸಂಖ್ಯೆ',
    address: 'ವಿಳಾಸ', fatherOrSpouse: 'ತಂದೆ ಅಥವಾ ಪತಿ/ಪತ್ನಿ ಹೆಸರು', kyc: 'ಕೆವೈಸಿ', aadhaar: 'ಆಧಾರ್, ಕೊನೆಯ 4 ಅಂಕಿಗಳು ಮಾತ್ರ',
    pan: 'ಪ್ಯಾನ್', nominee: 'ನಾಮನಿರ್ದೇಶಿತರು', nomineeName: 'ನಾಮನಿರ್ದೇಶಿತರ ಹೆಸರು', relationship: 'ಸಂಬಂಧ',
    money: 'ಷೇರು ಮತ್ತು ಉಳಿತಾಯ', shares: 'ಷೇರುಗಳ ಸಂಖ್ಯೆ', savings: 'ಉಳಿತಾಯ ಖಾತೆ ಆರಂಭಿಕ ಜಮಾ',
    collect: 'ನಗದು ಪಡೆಯಬೇಕಾದ ಮೊತ್ತ', shareValue: 'ಷೇರು, {{count}} × ₹{{face}}', fee: 'ಪ್ರವೇಶ ಶುಲ್ಕ',
    submit: 'ಸೇರಿಸಿ ಮತ್ತು ನಗದು ಪಡೆಯಿರಿ', done: '{{name}} ಈಗ ಸದಸ್ಯ ಸಂಖ್ಯೆ {{no}}',
    phoneRule: '6, 7, 8 ಅಥವಾ 9 ರಿಂದ ಆರಂಭವಾಗುವ 10 ಅಂಕಿಗಳು', aadhaarRule: 'ಕೊನೆಯ 4 ಅಂಕಿಗಳು ಮಾತ್ರ', panRule: 'ಉದಾ: ABCDE1234F',
    joinedOn: 'ಸೇರ್ಪಡೆ ದಿನಾಂಕ',
  },
  approvals: {
    title: 'ಅನುಮೋದನೆಗಳು', empty: 'ಅನುಮೋದನೆಗೆ ಯಾವುದೂ ಕಾಯುತ್ತಿಲ್ಲ.', approve: 'ಅನುಮೋದಿಸಿ ಮತ್ತು ಬರೆಯಿರಿ', reject: 'ತಿರಸ್ಕರಿಸಿ',
    rejectReason: 'ತಿರಸ್ಕರಿಸಲು ಕಾರಣ?', approved: 'ಅನುಮೋದಿಸಲಾಗಿದೆ. ಓಚರ್ {{voucher}}', rejected: 'ತಿರಸ್ಕರಿಸಲಾಗಿದೆ',
    maker: 'ಕೋರಿದವರು', kinds: { SB_WITHDRAWAL_CASH: 'ಉಳಿತಾಯ ಹಿಂಪಡೆತ (ನಗದು)' },
  },
  reports: {
    trialBalance: 'ತಾಳೆ ಪಟ್ಟಿ', consolidated: 'ಎಲ್ಲ ಶಾಖೆಗಳು', thisBranch: 'ಈ ಶಾಖೆ', gl: 'ಲೆಕ್ಕ ಶೀರ್ಷಿಕೆ',
    balanced: 'ಖರ್ಚು ಮತ್ತು ಜಮಾ ತಾಳೆಯಾಗಿವೆ', unbalanced: 'ಖರ್ಚು ಮತ್ತು ಜಮಾ ತಾಳೆಯಾಗಿಲ್ಲ',
    dayBook: 'ದಿನವಹಿ', noVouchers: 'ಈ ದಿನ ಯಾವ ಓಚರ್‌ಗಳೂ ಇಲ್ಲ.', voucher: 'ಓಚರ್', maker: 'ಬರೆದವರು', checker: 'ಅನುಮೋದಿಸಿದವರು',
    reverses: '{{no}} ರದ್ದತಿ',
  },
  events: {
    SB_DEPOSIT_CASH: 'ನಗದು ಜಮಾ', SB_WITHDRAWAL_CASH: 'ನಗದು ಹಿಂಪಡೆತ', SHARE_PURCHASE: 'ಷೇರು',
    MEMBER_ADMISSION: 'ಸದಸ್ಯ ಸೇರ್ಪಡೆ', REVERSAL: 'ರದ್ದತಿ',
  },
  errors: {
    NETWORK: 'ಸರ್ವರ್ ಸಂಪರ್ಕ ಸಿಗಲಿಲ್ಲ. ಸಂಪರ್ಕ ಪರಿಶೀಲಿಸಿ ಮತ್ತೆ ಪ್ರಯತ್ನಿಸಿ.',
    INVALID_LOGIN: 'ಸಂಘದ ಕೋಡ್, ಬಳಕೆದಾರ ಹೆಸರು ಅಥವಾ ಪಾಸ್‌ವರ್ಡ್ ತಪ್ಪಾಗಿದೆ.',
    ACCOUNT_LOCKED: 'ಹಲವು ಬಾರಿ ತಪ್ಪು ಪಾಸ್‌ವರ್ಡ್. ಖಾತೆ ತೆರೆಯಲು ನಿರ್ವಾಹಕರನ್ನು ಕೇಳಿ.',
    FORBIDDEN: 'ನಿಮ್ಮ ಹುದ್ದೆಗೆ ಇದಕ್ಕೆ ಅನುಮತಿ ಇಲ್ಲ.',
    NOT_FOUND: 'ಸಿಗಲಿಲ್ಲ. ಸಂಖ್ಯೆ ಪರಿಶೀಲಿಸಿ.',
    DAY_NOT_OPEN: 'ವ್ಯವಹಾರ ದಿನ ತೆರೆದಿಲ್ಲ. ವ್ಯವಸ್ಥಾಪಕರಿಗೆ ತೆರೆಯಲು ಹೇಳಿ.',
    MIN_BALANCE: 'ಇದರಿಂದ ಖಾತೆ ಕನಿಷ್ಠ ಶಿಲ್ಕಿಗಿಂತ ಕಡಿಮೆಯಾಗುತ್ತದೆ.',
    INSUFFICIENT_BALANCE: 'ಇದಕ್ಕೆ ಸಾಕಷ್ಟು ಶಿಲ್ಕು ಇಲ್ಲ.',
    NO_CASH_DRAWER: 'ಈ ಶಾಖೆಯಲ್ಲಿ ನಿಮಗೆ ನಗದು ಪೆಟ್ಟಿಗೆ ಇಲ್ಲ. ವ್ಯವಸ್ಥಾಪಕರನ್ನು ಕೇಳಿ.',
    PENDING_APPROVALS: 'ದಿನ ಮುಚ್ಚುವ ಮೊದಲು ಕಾಯುತ್ತಿರುವ ಕೋರಿಕೆಗಳನ್ನು ಅನುಮೋದಿಸಿ ಅಥವಾ ತಿರಸ್ಕರಿಸಿ.',
    BOOKS_OUT_OF_BALANCE: 'ಲೆಕ್ಕಗಳು ತಾಳೆಯಾಗುತ್ತಿಲ್ಲ. ದಿನ ಮುಚ್ಚಬೇಡಿ; ಸಹಾಯಕ್ಕೆ ಕರೆ ಮಾಡಿ.',
    OTHER_BRANCH_ACCOUNT: 'ಈ ಖಾತೆ ಬೇರೆ ಶಾಖೆಗೆ ಸೇರಿದೆ.',
    SHARES_OUT_OF_RANGE: 'ಷೇರುಗಳ ಸಂಖ್ಯೆ ಅನುಮತಿಸಿದ ಮಿತಿಯ ಹೊರಗಿದೆ.',
    MIN_OPENING: 'ಉಳಿತಾಯ ಆರಂಭಿಕ ಜಮಾ ಕನಿಷ್ಠ ಮೊತ್ತಕ್ಕಿಂತ ಕಡಿಮೆ ಇದೆ.',
    ALREADY_REVERSED: 'ಈ ಓಚರ್ ಈಗಾಗಲೇ ರದ್ದಾಗಿದೆ.',
    CHECKER_IS_MAKER: 'ನಿಮ್ಮದೇ ಕೋರಿಕೆಯನ್ನು ನೀವು ಅನುಮೋದಿಸಲಾಗದು.',
    INVALID_AMOUNT: 'ಸೊನ್ನೆಗಿಂತ ಹೆಚ್ಚಿನ, ಗರಿಷ್ಠ ಎರಡು ದಶಮಾಂಶದ ಮೊತ್ತ ನಮೂದಿಸಿ.',
    UNSUPPORTED_PRODUCT: 'ಈ ಖಾತೆಯ ಪ್ರಕಾರವನ್ನು ಕೌಂಟರ್‌ನಲ್ಲಿ ಇನ್ನೂ ನಿರ್ವಹಿಸಲಾಗದು.',
    SERVER_ERROR: 'ಸರ್ವರ್‌ನಲ್ಲಿ ತೊಂದರೆಯಾಗಿದೆ. ಅದನ್ನು ದಾಖಲಿಸಲಾಗಿದೆ.',
  },
}

export default kn

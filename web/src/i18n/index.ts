import i18n from 'i18next'
import { initReactI18next, useTranslation } from 'react-i18next'
import { ApiError } from '../api/client'
import en from './en'
import kn from './kn'

const saved = (() => {
  try { return localStorage.getItem('sangha.lang') } catch { return null }
})()

void i18n.use(initReactI18next).init({
  resources: { en: { translation: en }, kn: { translation: kn } },
  lng: saved === 'en' || saved === 'kn' ? saved : 'kn',
  fallbackLng: 'en',
  interpolation: { escapeValue: false },
})

export function setLanguage(lang: 'kn' | 'en') {
  void i18n.changeLanguage(lang)
  document.documentElement.lang = lang
  try { localStorage.setItem('sangha.lang', lang) } catch { /* private mode */ }
}

/** Pick the Kannada or English field of a record by the current language. */
export function useLocalName() {
  const { i18n: inst } = useTranslation()
  return (en: string | null | undefined, kn: string | null | undefined) =>
    (inst.language === 'kn' ? kn || en : en || kn) ?? ''
}

/** Message for an error in the current language: known codes are translated, others show the server's text. */
export function useErrorText() {
  const { t, i18n: inst } = useTranslation()
  return (err: unknown) => {
    if (err instanceof ApiError) {
      const key = `errors.${err.code}`
      const text = inst.exists(key) ? t(key, { detail: err.message }) : err.message
      // Server faults and unexpected replies carry the reference to quote; refusals (balance, rules) explain themselves
      const unexpected = err.status >= 500 || err.code === 'BAD_REQUEST' || err.code.startsWith('HTTP_')
      return unexpected && err.ref ? `${text} ${t('errors.reference', { ref: err.ref })}` : text
    }
    return err instanceof Error ? err.message : String(err)
  }
}

export default i18n

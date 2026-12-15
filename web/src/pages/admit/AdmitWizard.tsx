import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, Button, Card, Form, Result, Space, Steps, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useAdmissionCharges, useBranchSession } from '../../api/queries'
import type { AdmissionCharge, AdmitMemberRequest, DuplicateMatch, MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import type { SlotValue } from '../../components/DocumentSlot'
import { useErrorText } from '../../i18n'
import { formatMoney, fromPaise, newKey, toPaise } from '../../lib/money'
import { StepAddress, StepDocuments, StepFamily, StepMember, StepMembership, StepReferences, StepReview } from './steps'

export interface Product { code: string; kind: string; rules: Record<string, number | string> }

export interface FamilyRow {
  name?: string; relationship?: string; age?: number; phone?: string
  isDependent?: boolean; isNominee?: boolean; nomineePercent?: number; linkedMemberNo?: string
}

export interface WizardValues {
  nameEn?: string; nameKn?: string; fatherOrSpouse?: string; motherName?: string; gender?: 'M' | 'F' | 'O'
  dateOfBirth?: Dayjs; maritalStatus?: string; occupation?: string; monthlyIncome?: number
  phone?: string; whatsappSame?: boolean; whatsapp?: string; email?: string
  current?: AdmitMemberRequest['currentAddress']; permanentSame?: boolean; permanent?: AdmitMemberRequest['currentAddress']
  family?: FamilyRow[]
  aadhaarLast4?: string; pan?: string; voterId?: string
  docs?: Partial<Record<'PHOTO' | 'SIGNATURE' | 'AADHAAR' | 'PAN' | 'VOTER' | 'DL', SlotValue | null>>
  references?: { name?: string; phone?: string; relationship?: string; linkedMemberNo?: string }[]
  bank?: { bankName?: string; holderName?: string; accountNo?: string; ifsc?: string }
  referrerMemberNo?: string
  shares?: number; savings?: string; oldAccountNo?: string; optionalCharges?: string[]
}

const STEP_KEYS = ['member', 'address', 'family', 'documents', 'references', 'membership', 'review'] as const

/** Draft text is kept on this computer so a refresh or power cut doesn't lose the form. Pictures are not kept. */
function draftKey(userId?: number, branchId?: number) { return `sangha.admitDraft.${userId}.${branchId}` }

function toDraft(v: WizardValues) {
  const { docs: _docs, dateOfBirth, ...rest } = v
  return JSON.stringify({ ...rest, dateOfBirth: dateOfBirth?.format('YYYY-MM-DD') })
}

function fromDraft(raw: string): WizardValues {
  const d = JSON.parse(raw)
  return { ...d, dateOfBirth: d.dateOfBirth ? dayjs(d.dateOfBirth) : undefined }
}

const clean = (s?: string) => (s && s.trim() ? s.trim() : undefined)

/**
 * What the new member pays today: shares, the sangha's admission charges (every mandatory one plus the
 * optional ones ticked), and any savings opening deposit.
 */
export function shareMath(products: Product[] | undefined, shares?: number, savings?: string,
  charges?: AdmissionCharge[], chosen?: string[]) {
  const share = products?.find(p => p.kind === 'SHARE')?.rules ?? {}
  const sb = products?.find(p => p.kind === 'SAVINGS')?.rules ?? {}
  const face = Number(share.face_value ?? 0)
  const applied = (charges ?? []).filter(c => c.isActive && (c.mandatory || (chosen ?? []).includes(c.code)))
  const chargesPaise = applied.reduce((sum, c) => sum + (toPaise(c.amount) ?? 0), 0)
  const savingsPaise = savings ? toPaise(savings) ?? 0 : 0
  const count = shares ?? Number(share.min_shares ?? 1)
  return {
    face, fee: chargesPaise / 100, charges: applied, count, savingsPaise,
    minShares: Number(share.min_shares ?? 1), maxShares: Number(share.max_shares ?? 10000),
    minOpening: Number(sb.min_opening ?? 0),
    totalPaise: Math.round(count * face * 100) + chargesPaise + savingsPaise,
  }
}

export default function AdmitWizard() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const qc = useQueryClient()
  const { auth, branch } = useSession()
  const session = useBranchSession()
  const [form] = Form.useForm<WizardValues>()
  const [step, setStep] = useState(0)
  const [reached, setReached] = useState(0)
  const [restored, setRestored] = useState(false)
  const [duplicates, setDuplicates] = useState<DuplicateMatch[] | null>(null)
  const [duplicateAck, setDuplicateAck] = useState(false)
  const [done, setDone] = useState<MemberDetail | null>(null)
  const [stepError, setStepError] = useState<string | null>(null)
  const [key, setKey] = useState(() => newKey('adm'))
  const saveTimer = useRef<number>(0)
  const top = useRef<HTMLDivElement>(null)

  const products = useQuery({ queryKey: ['products'], queryFn: () => api<Product[]>('/products') })
  const storageKey = draftKey(auth?.user.id, branch?.id)
  const day = session.data?.day
  const dayOpen = day?.state === 'OPEN'

  // Restore an unfinished admission once
  useEffect(() => {
    const raw = localStorage.getItem(storageKey)
    if (raw) {
      try { form.setFieldsValue(fromDraft(raw)); setRestored(true) } catch { localStorage.removeItem(storageKey) }
    }
  }, [storageKey, form])

  // Default the share count to the product minimum when the rules arrive
  useEffect(() => {
    if (products.data && form.getFieldValue('shares') === undefined) {
      form.setFieldsValue({ shares: shareMath(products.data).minShares })
    }
  }, [products.data, form])

  // Tick the optional charges the sangha collects by default
  const charges = useAdmissionCharges()
  const defaultCharges = useMemo(() => (charges.data ?? []).filter(c => c.isActive && !c.mandatory && c.defaultOn).map(c => c.code), [charges.data])
  useEffect(() => {
    if (charges.data && form.getFieldValue('optionalCharges') === undefined) form.setFieldsValue({ optionalCharges: defaultCharges })
  }, [charges.data, defaultCharges, form])

  const saveDraft = useCallback(() => {
    window.clearTimeout(saveTimer.current)
    saveTimer.current = window.setTimeout(() => {
      try { localStorage.setItem(storageKey, toDraft(form.getFieldsValue(true))) } catch { /* storage full or blocked */ }
    }, 400)
  }, [form, storageKey])

  const startOver = () => {
    localStorage.removeItem(storageKey)
    form.resetFields()
    form.setFieldsValue({ shares: shareMath(products.data).minShares, permanentSame: true, whatsappSame: true, optionalCharges: defaultCharges })
    setRestored(false); setStep(0); setReached(0); setDuplicates(null); setDuplicateAck(false); setKey(newKey('adm'))
  }

  const go = (n: number) => {
    setStepError(null)
    setStep(n)
    setReached(r => Math.max(r, n))
    top.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
  }

  /** Extra checks a field rule can't express, per step */
  const stepProblem = (i: number, v: WizardValues): string | null => {
    if (STEP_KEYS[i] === 'family') {
      const nominees = (v.family ?? []).filter(f => f?.isNominee)
      const sum = nominees.reduce((s, f) => s + (Number(f.nomineePercent) || 0), 0)
      if (nominees.length && sum !== 100) return t('wizard.family.sumRule', { sum })
    }
    return null
  }

  const next = async () => {
    try {
      await form.validateFields()
    } catch {
      return
    }
    const v: WizardValues = form.getFieldsValue(true)
    const problem = stepProblem(step, v)
    if (problem) { setStepError(problem); return }

    if (STEP_KEYS[step] === 'member' && !duplicateAck) {
      const params = new URLSearchParams()
      if (v.phone) params.set('phone', v.phone)
      if (v.dateOfBirth) params.set('dateOfBirth', v.dateOfBirth.format('YYYY-MM-DD'))
      if (v.nameEn) params.set('name', v.nameEn)
      try {
        const found = await api<DuplicateMatch[]>(`/members/duplicates?${params}`)
        if (found.length) { setDuplicates(found); return }
      } catch { /* the server checks again on admission; don't block here */ }
    }
    go(step + 1)
  }

  const admit = useMutation({
    mutationFn: () => {
      const v: WizardValues = form.getFieldsValue(true)
      const docs = Object.entries(v.docs ?? {}).filter(([, d]) => d) as [string, SlotValue][]
      const bankFilled = v.bank && Object.values(v.bank).some(x => x && String(x).trim())
      const body: AdmitMemberRequest = {
        nameEn: v.nameEn!.trim(), nameKn: clean(v.nameKn), fatherOrSpouse: v.fatherOrSpouse!.trim(),
        motherName: clean(v.motherName), gender: v.gender!, dateOfBirth: v.dateOfBirth!.format('YYYY-MM-DD'),
        maritalStatus: v.maritalStatus, occupation: clean(v.occupation),
        monthlyIncome: v.monthlyIncome !== undefined && v.monthlyIncome !== null ? fromPaise(Math.round(v.monthlyIncome * 100)) : undefined,
        phone: v.phone!, whatsapp: v.whatsappSame ? v.phone : clean(v.whatsapp), email: clean(v.email),
        oldAccountNo: clean(v.oldAccountNo),
        currentAddress: { ...v.current, state: v.current?.state || 'Karnataka' },
        permanentSameAsCurrent: v.permanentSame !== false,
        permanentAddress: v.permanentSame === false ? v.permanent : undefined,
        family: (v.family ?? []).filter(f => f?.name).map(f => ({
          name: f.name!.trim(), relationship: f.relationship!.trim(), age: f.age, phone: clean(f.phone),
          isDependent: !!f.isDependent, isNominee: !!f.isNominee,
          nomineePercent: f.isNominee ? Number(f.nomineePercent) : undefined, linkedMemberNo: clean(f.linkedMemberNo),
        })),
        aadhaarLast4: clean(v.aadhaarLast4), pan: clean(v.pan)?.toUpperCase(), voterId: clean(v.voterId)?.toUpperCase(),
        documents: docs.map(([kind, d]) => ({ kind, contentType: d.contentType, base64: d.base64, aadhaarMasked: kind === 'AADHAAR' ? !!d.masked : undefined })),
        references: (v.references ?? []).filter(r => r?.name).map(r => ({
          name: r.name!.trim(), phone: clean(r.phone), relationship: clean(r.relationship), linkedMemberNo: clean(r.linkedMemberNo),
        })),
        bank: bankFilled ? {
          bankName: v.bank!.bankName!.trim(), holderName: v.bank!.holderName!.trim(),
          accountNo: v.bank!.accountNo!.trim(), ifsc: v.bank!.ifsc!.trim().toUpperCase(),
        } : undefined,
        referrerMemberNo: clean(v.referrerMemberNo),
        joinedOn: day!.businessDate,
        shares: v.shares!,
        savingsOpeningDeposit: v.savings && toPaise(v.savings) ? fromPaise(toPaise(v.savings)!) : undefined,
        optionalCharges: v.optionalCharges ?? [],
        idempotencyKey: key,
      }
      return api<MemberDetail>('/members', { body })
    },
    onSuccess: m => {
      localStorage.removeItem(storageKey)
      setDone(m)
      void qc.invalidateQueries({ queryKey: ['members'] })
      void qc.invalidateQueries({ queryKey: ['drawer'] })
    },
  })

  // preserve: keep watching these after their step is no longer on screen (the review step needs them)
  const shares = Form.useWatch('shares', { form, preserve: true })
  const savings = Form.useWatch('savings', { form, preserve: true })
  const chosen = Form.useWatch('optionalCharges', { form, preserve: true }) as string[] | undefined
  const money = useMemo(() => shareMath(products.data, shares, savings, charges.data, chosen), [products.data, shares, savings, charges.data, chosen])
  const isLast = step === STEP_KEYS.length - 1

  if (done) {
    return (
      <div className="page" style={{ maxWidth: 720 }}>
        <Card>
          <Result
            status="success"
            title={t('wizard.done.title', { name: done.nameEn })}
            subTitle={<span className="num" style={{ fontSize: 18 }}>{t('wizard.done.memberNo')}: {done.memberNo}</span>}
            extra={[
              <Button key="view" type="primary" size="large" onClick={() => nav(`/members/${done.id}`)}>{t('wizard.done.view')}</Button>,
              <Button key="again" size="large" onClick={() => { setDone(null); startOver() }}>{t('wizard.done.another')}</Button>,
            ]}
          />
        </Card>
      </div>
    )
  }

  return (
    <div className="page wizard" ref={top}>
      <h1 className="page-title">{t('admit.title')}</h1>
      {!dayOpen && session.isSuccess && <Alert type="warning" showIcon title={t('day.notOpenHint')} style={{ marginBottom: 16 }} />}
      {restored && (
        <Alert type="info" showIcon style={{ marginBottom: 16 }} title={t('wizard.draftRestored')}
          action={<Button size="small" onClick={startOver}>{t('wizard.startOver')}</Button>} closable onClose={() => setRestored(false)} />
      )}

      <Steps
        className="wizard-steps no-print"
        current={step}
        size="small"
        responsive
        onChange={i => i <= reached && go(i)}
        items={STEP_KEYS.map((k, i) => ({ title: t(`wizard.steps.${k}`), disabled: i > reached }))}
      />

      <Form<WizardValues>
        form={form}
        layout="vertical"
        requiredMark={(label, { required }) => <>{label}{required && <span className="req" aria-hidden> *</span>}</>}
        initialValues={{ permanentSame: true, whatsappSame: true, family: [{}], references: [] }}
        onValuesChange={changed => {
          saveDraft()
          // A corrected mobile, date of birth or name needs a fresh duplicate check
          if ('phone' in changed || 'dateOfBirth' in changed || 'nameEn' in changed) { setDuplicates(null); setDuplicateAck(false) }
        }}
        onFinish={() => (isLast ? admit.mutate() : void next())}
        scrollToFirstError={{ block: 'center' }}
      >
        <Card className="wizard-card">
          <div className="wizard-progress muted">{t('wizard.stepOf', { n: step + 1, total: STEP_KEYS.length })}</div>
          {STEP_KEYS[step] === 'member' && <StepMember duplicates={duplicates} onAcknowledge={() => { setDuplicateAck(true); setDuplicates(null); go(1) }} />}
          {STEP_KEYS[step] === 'address' && <StepAddress />}
          {STEP_KEYS[step] === 'family' && <StepFamily />}
          {STEP_KEYS[step] === 'documents' && <StepDocuments />}
          {STEP_KEYS[step] === 'references' && <StepReferences />}
          {STEP_KEYS[step] === 'membership' && <StepMembership money={money} charges={charges.data ?? []} branchName={branch ? `${branch.nameEn} (${branch.code})` : ''} businessDate={day?.businessDate} />}
          {STEP_KEYS[step] === 'review' && <StepReview values={form.getFieldsValue(true)} money={money} onEdit={go} />}

          {stepError && <Alert type="error" showIcon title={stepError} style={{ marginTop: 16 }} />}
          {admit.error && <Alert type="error" showIcon title={errorText(admit.error)} style={{ marginTop: 16 }} />}
        </Card>

        <div className="wizard-footer">
          <Button size="large" onClick={() => go(step - 1)} disabled={step === 0}>{t('wizard.back')}</Button>
          <Typography.Text type="secondary" className="wizard-saved">{t('wizard.draftSaved')}</Typography.Text>
          <Space>
            <Button
              type="primary" size="large" htmlType="submit"
              loading={admit.isPending}
              disabled={(isLast && (!dayOpen || !products.isSuccess)) || !!duplicates}
              style={{ minWidth: 160 }}
            >
              {isLast ? t('wizard.review.submit', { amount: `₹ ${formatMoney(fromPaise(money.totalPaise))}` }) : t('wizard.next')}
            </Button>
          </Space>
        </div>
      </Form>
    </div>
  )
}

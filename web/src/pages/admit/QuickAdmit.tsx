import { CheckCircleFilled } from '@ant-design/icons'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Checkbox, Col, DatePicker, Form, Input, InputNumber, Radio, Result, Row, Space } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate } from 'react-router-dom'
import { api } from '../../api/client'
import { useAdmissionCharges, useBranchSession } from '../../api/queries'
import type { AdmitMemberRequest, DuplicateMatch, MemberDetail } from '../../api/types'
import { useErrorText } from '../../i18n'
import { fromPaise, newKey, toPaise } from '../../lib/money'
import { shareMath, type Product } from './AdmitWizard'
import { CashSummary, ChargePicker } from './steps'

const PHONE = /^[6-9]\d{9}$/

interface QuickValues {
  nameEn?: string; nameKn?: string; fatherOrSpouse?: string; gender?: 'M' | 'F' | 'O'; dateOfBirth?: Dayjs
  phone?: string; line?: string; villageCity?: string; shares?: number; savings?: string; optionalCharges?: string[]
}

/**
 * Admission on one screen: only what the law and the books need today (who, how to reach them,
 * where they live, shares and cash). Everything else is added later from the member's Profile tab.
 */
export default function QuickAdmit() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const nav = useNavigate()
  const [form] = Form.useForm<QuickValues>()
  const session = useBranchSession()
  const products = useQuery({ queryKey: ['products'], queryFn: () => api<Product[]>('/products') })
  const day = session.data?.day
  const dayOpen = day?.state === 'OPEN'
  const key = useRef(newKey('admit'))
  const [duplicates, setDuplicates] = useState<DuplicateMatch[] | null>(null)
  const [ack, setAck] = useState(false)

  const shares = Form.useWatch('shares', form)
  const savings = Form.useWatch('savings', form)
  const dob = Form.useWatch('dateOfBirth', form)
  const charges = useAdmissionCharges()
  const chosen = Form.useWatch('optionalCharges', form)
  const money = useMemo(() => shareMath(products.data, shares, savings, charges.data, chosen), [products.data, shares, savings, charges.data, chosen])
  const defaultCharges = useMemo(() => (charges.data ?? []).filter(c => c.isActive && !c.mandatory && c.defaultOn).map(c => c.code), [charges.data])
  useEffect(() => {
    if (charges.data && form.getFieldValue('optionalCharges') === undefined) form.setFieldsValue({ optionalCharges: defaultCharges })
  }, [charges.data, defaultCharges, form])

  // Start with the minimum shares the bye-laws allow, once the share product is known
  useEffect(() => {
    if (products.data && form.getFieldValue('shares') === undefined) form.setFieldsValue({ shares: shareMath(products.data).minShares })
  }, [products.data, form])

  const admit = useMutation({
    mutationFn: async () => {
      const v = await form.validateFields()
      if (!ack) {
        const q = new URLSearchParams({ phone: v.phone!, dateOfBirth: v.dateOfBirth!.format('YYYY-MM-DD'), name: v.nameEn!.trim() })
        const found = await api<DuplicateMatch[]>(`/members/duplicates?${q}`)
        if (found.length) { setDuplicates(found); return null }
      }
      const body: AdmitMemberRequest = {
        nameEn: v.nameEn!.trim(), nameKn: v.nameKn?.trim() || undefined, fatherOrSpouse: v.fatherOrSpouse!.trim(),
        gender: v.gender!, dateOfBirth: v.dateOfBirth!.format('YYYY-MM-DD'), phone: v.phone!, whatsapp: v.phone!,
        currentAddress: { line: v.line!.trim(), villageCity: v.villageCity!.trim(), state: 'Karnataka' },
        permanentSameAsCurrent: true, family: [], documents: [], references: [],
        joinedOn: day!.businessDate, shares: v.shares!,
        savingsOpeningDeposit: v.savings && toPaise(v.savings) ? fromPaise(toPaise(v.savings)!) : undefined,
        optionalCharges: v.optionalCharges ?? [],
        idempotencyKey: key.current,
      }
      return api<MemberDetail>('/members', { body })
    },
  })

  if (admit.data) {
    const m = admit.data
    return (
      <div className="page">
        <Card>
          <Result
            icon={<CheckCircleFilled style={{ color: '#1F7A4D' }} />}
            title={`${t('wizard.done.title', { name: m.nameEn })} · ${m.memberNo}`}
            subTitle={t('quick.doneHint')}
            extra={[
              m.admissionVoucherId && <Button key="r" type="primary" size="large" onClick={() => nav(`/vouchers/${m.admissionVoucherId}`)}>{t('quick.printReceipt')}</Button>,
              <Button key="p" size="large" onClick={() => nav(`/members/${m.id}?tab=profile`)}>{t('quick.addDetails')}</Button>,
              <Button key="n" size="large" onClick={() => { form.resetFields(); form.setFieldsValue({ shares: money.minShares, optionalCharges: defaultCharges }); key.current = newKey('admit'); setDuplicates(null); setAck(false); admit.reset() }}>{t('wizard.done.another')}</Button>,
            ]}
          />
        </Card>
      </div>
    )
  }

  const req = [{ required: true, message: t('wizard.required') }]
  return (
    <div className="page quick-admit">
      <div className="members-head">
        <h1 className="page-title" style={{ margin: 0 }}>{t('quick.title')}</h1>
        <Link to="/members/new">{t('quick.fullInstead')}</Link>
      </div>
      <p className="muted" style={{ marginTop: 4 }}>{t('quick.intro')}</p>
      {!dayOpen && session.isSuccess && <Alert type="warning" showIcon title={t('day.notOpenHint')} style={{ marginBottom: 16 }} />}

      <Form<QuickValues> form={form} layout="vertical" initialValues={{ shares: undefined }}
        onValuesChange={c => { if ('phone' in c || 'dateOfBirth' in c || 'nameEn' in c) { setDuplicates(null); setAck(false) } }}
        requiredMark={(label, { required }) => <>{label}{required && <span className="req" aria-hidden> *</span>}</>}>
        <Row gutter={24}>
          <Col xs={24} lg={15}>
            <Card>
              <Row gutter={16}>
                <Col xs={24} md={12}><Form.Item name="nameEn" label={t('wizard.member.nameEn')} rules={[...req, { min: 2, message: t('wizard.required') }]}><Input size="large" autoFocus autoComplete="off" /></Form.Item></Col>
                <Col xs={24} md={12}><Form.Item name="nameKn" label={t('wizard.member.nameKn')}><Input size="large" lang="kn" autoComplete="off" /></Form.Item></Col>
                <Col xs={24} md={12}><Form.Item name="fatherOrSpouse" label={t('wizard.member.fatherOrSpouse')} rules={req}><Input size="large" autoComplete="off" /></Form.Item></Col>
                <Col xs={24} md={12}>
                  <Form.Item name="gender" label={t('wizard.member.gender')} rules={req}>
                    <Radio.Group size="large" optionType="button" buttonStyle="solid"
                      options={[{ value: 'M', label: t('admit.male') }, { value: 'F', label: t('admit.female') }, { value: 'O', label: t('admit.other') }]} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="dateOfBirth" label={t('wizard.member.dob')} rules={[...req, {
                    validator: (_, v?: Dayjs) => !v || !day || dayjs(day.businessDate).diff(v, 'year') >= 18 ? Promise.resolve() : Promise.reject(new Error(t('quick.adult'))),
                  }]} extra={dob ? t('wizard.member.age', { age: dayjs().diff(dob, 'year') }) : undefined}>
                    <DatePicker size="large" format="DD-MM-YYYY" style={{ width: '100%' }} disabledDate={d => d.isAfter(dayjs())} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="phone" label={t('wizard.member.mobile')} rules={[...req, { pattern: PHONE, message: t('admit.phoneRule') }]}>
                    <Input size="large" inputMode="numeric" maxLength={10} prefix={<span className="muted">+91</span>} className="num" />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}><Form.Item name="line" label={t('wizard.address.line')} rules={req}><Input size="large" /></Form.Item></Col>
                <Col xs={24} md={12}><Form.Item name="villageCity" label={t('wizard.address.village')} rules={req}><Input size="large" /></Form.Item></Col>
              </Row>
            </Card>
          </Col>
          <Col xs={24} lg={9}>
            <Card>
              <Form.Item name="shares" label={t('admit.shares')} rules={req} extra={`${money.minShares}–${money.maxShares}`}>
                <InputNumber size="large" min={money.minShares} max={money.maxShares} precision={0} style={{ width: '100%' }} placeholder={String(money.minShares)} />
              </Form.Item>
              <Form.Item name="savings" label={t('admit.savings')} extra={money.minOpening ? `₹ ${money.minOpening}+` : undefined}
                rules={[{ validator: (_, v?: string) => !v || (toPaise(v) !== null && toPaise(v)! >= money.minOpening * 100) ? Promise.resolve() : Promise.reject(new Error(`₹ ${money.minOpening}+`)) }]}>
                <Input size="large" inputMode="decimal" prefix="₹" className="num" />
              </Form.Item>
              <ChargePicker charges={charges.data ?? []} />
              <CashSummary money={money} />

              {duplicates && duplicates.length > 0 && (
                <Alert type="warning" showIcon style={{ marginTop: 16 }} title={t('wizard.member.duplicateTitle')}
                  description={<>
                    {duplicates.map(d => <div key={d.id}><Link to={`/members/${d.id}`} target="_blank"><span className="num">{d.memberNo}</span> {d.nameEn}</Link> <span className="muted">({t(`wizard.member.duplicateReason.${d.reason}`)})</span></div>)}
                    <Checkbox style={{ marginTop: 8 }} checked={ack} onChange={e => setAck(e.target.checked)}>{t('quick.differentPerson')}</Checkbox>
                  </>} />
              )}
              {admit.isError && <Alert type="error" showIcon style={{ marginTop: 16 }} title={errorText(admit.error)} />}

              <Space direction="vertical" style={{ width: '100%', marginTop: 16 }}>
                <Button type="primary" size="large" block onClick={() => admit.mutate()} loading={admit.isPending}
                  disabled={!dayOpen || !products.isSuccess || (!!duplicates?.length && !ack)}>
                  {t('wizard.review.submit', { amount: `₹ ${fromPaise(money.totalPaise)}` })}
                </Button>
              </Space>
            </Card>
          </Col>
        </Row>
      </Form>
    </div>
  )
}

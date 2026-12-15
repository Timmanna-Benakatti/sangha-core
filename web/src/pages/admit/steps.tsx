import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { Alert, AutoComplete, Button, Card, Checkbox, Col, DatePicker, Descriptions, Divider, Form, Input, InputNumber, Radio, Row, Select, Space, Switch, Typography } from 'antd'
import dayjs from 'dayjs'
import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import type { AdmissionCharge, DuplicateMatch } from '../../api/types'
import { DocumentSlot } from '../../components/DocumentSlot'
import { Money } from '../../components/Money'
import { useLocalName } from '../../i18n'
import { amountInWords, fromPaise, toPaise } from '../../lib/money'
import { districts } from '../../lib/karnataka'
import type { FamilyRow, shareMath, WizardValues } from './AdmitWizard'

const PHONE = /^[6-9]\d{9}$/

function Intro({ children }: { children: React.ReactNode }) {
  return <Typography.Paragraph type="secondary" style={{ marginBottom: 20, maxWidth: 680 }}>{children}</Typography.Paragraph>
}

// ---------------------------------------------------------------- Step 1
export function StepMember({ duplicates, onAcknowledge, intro = true }: { duplicates: DuplicateMatch[] | null; onAcknowledge: () => void; intro?: boolean }) {
  const { t } = useTranslation()
  const form = Form.useFormInstance<WizardValues>()
  const dob = Form.useWatch('dateOfBirth', form)
  const whatsappSame = Form.useWatch('whatsappSame', form)
  const occupations = ['farmer', 'labourer', 'trader', 'salaried', 'government', 'selfEmployed', 'homemaker', 'retired', 'student']
    .map(k => ({ value: t(`wizard.member.occupations.${k}`) }))

  return (
    <>
      {intro && <Intro>{t('wizard.member.intro')}</Intro>}
      <Row gutter={20}>
        <Col xs={24} md={12}>
          <Form.Item name="nameEn" label={t('wizard.member.nameEn')} rules={[{ required: true, min: 2, message: t('wizard.required') }]}>
            <Input autoFocus size="large" autoComplete="off" />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="nameKn" label={t('wizard.member.nameKn')}><Input size="large" lang="kn" autoComplete="off" /></Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="fatherOrSpouse" label={t('wizard.member.fatherOrSpouse')} rules={[{ required: true, message: t('wizard.required') }]}>
            <Input size="large" autoComplete="off" />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="motherName" label={t('wizard.member.motherName')}><Input size="large" autoComplete="off" /></Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="gender" label={t('wizard.member.gender')} rules={[{ required: true, message: t('wizard.required') }]}>
            <Radio.Group size="large" optionType="button" buttonStyle="solid" options={[
              { value: 'M', label: t('admit.male') }, { value: 'F', label: t('admit.female') }, { value: 'O', label: t('admit.other') },
            ]} />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="dateOfBirth" label={t('wizard.member.dob')} rules={[{ required: true, message: t('wizard.required') }]}
            extra={dob ? t('wizard.member.age', { age: dayjs().diff(dob, 'year') }) : undefined}>
            <DatePicker size="large" format={['DD-MM-YYYY', 'DD/MM/YYYY', 'DDMMYYYY']} placeholder="DD-MM-YYYY" style={{ width: '100%' }}
              disabledDate={d => d.isAfter(dayjs().subtract(18, 'year'))} defaultPickerValue={dayjs().subtract(35, 'year')} />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="phone" label={t('wizard.member.mobile')}
            rules={[{ required: true, message: t('wizard.required') }, { pattern: PHONE, message: t('admit.phoneRule') }]}>
            <Input size="large" inputMode="numeric" maxLength={10} className="num" prefix={<span className="muted">+91</span>} />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item label={t('wizard.member.whatsapp')} style={{ marginBottom: 0 }}>
            <Form.Item name="whatsappSame" valuePropName="checked" style={{ marginBottom: 8 }}>
              <Checkbox>{t('wizard.member.whatsappSame')}</Checkbox>
            </Form.Item>
            {!whatsappSame && (
              <Form.Item name="whatsapp" rules={[{ pattern: PHONE, message: t('admit.phoneRule') }]}>
                <Input size="large" inputMode="numeric" maxLength={10} className="num" />
              </Form.Item>
            )}
          </Form.Item>
        </Col>
      </Row>

      {duplicates && duplicates.length > 0 && (
        <Alert type="warning" showIcon style={{ margin: '8px 0 20px' }} title={t('wizard.member.duplicateTitle')}
          description={
            <>
              <p style={{ margin: '4px 0 8px' }}>{t('wizard.member.duplicateBody')}</p>
              <ul style={{ margin: '0 0 12px', paddingLeft: 18 }}>
                {duplicates.map(d => (
                  <li key={d.id}>
                    <Link to={`/members/${d.id}`} target="_blank"><span className="num">{d.memberNo}</span> {d.nameEn}</Link>
                    <span className="muted"> ({t(`wizard.member.duplicateReason.${d.reason}`)})</span>
                  </li>
                ))}
              </ul>
              <Button onClick={onAcknowledge}>{t('wizard.member.continueAnyway')}</Button>
            </>
          } />
      )}

      <Divider titlePlacement="start" plain>{t('wizard.optionalLater')}</Divider>
      <Row gutter={20}>
        <Col xs={24} md={12}>
          <Form.Item name="maritalStatus" label={t('wizard.member.marital')}>
            <Radio.Group optionType="button" options={[
              { value: 'SINGLE', label: t('wizard.member.single') }, { value: 'MARRIED', label: t('wizard.member.married') },
              { value: 'WIDOWED', label: t('wizard.member.widowed') }, { value: 'SEPARATED', label: t('wizard.member.separated') },
            ]} />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="occupation" label={t('wizard.member.occupation')}>
            <AutoComplete options={occupations} filterOption={(input, o) => String(o?.value).toLowerCase().includes(input.toLowerCase())} />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="monthlyIncome" label={t('wizard.member.income')}>
            <InputNumber prefix="₹" min={0} precision={0} style={{ width: '100%' }} className="num" />
          </Form.Item>
        </Col>
        <Col xs={24} md={12}>
          <Form.Item name="email" label={t('wizard.member.email')} rules={[{ type: 'email' }]}>
            <Input inputMode="email" autoComplete="off" />
          </Form.Item>
        </Col>
      </Row>
    </>
  )
}

// ---------------------------------------------------------------- Step 2
function AddressFields({ prefix, required }: { prefix: 'current' | 'permanent'; required: boolean }) {
  const { t, i18n } = useTranslation()
  const req = required ? [{ required: true, message: t('wizard.required') }] : []
  return (
    <Row gutter={20}>
      <Col xs={24}>
        <Form.Item name={[prefix, 'line']} label={t('wizard.address.line')} rules={req}><Input size="large" /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={[prefix, 'villageCity']} label={t('wizard.address.village')} rules={req}><Input size="large" /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={[prefix, 'taluk']} label={t('wizard.address.taluk')}><Input size="large" /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={[prefix, 'district']} label={t('wizard.address.district')}>
          <Select size="large" showSearch allowClear optionFilterProp="label"
            options={districts.map(d => ({ value: d.en, label: i18n.language === 'kn' ? `${d.kn} (${d.en})` : d.en }))} />
        </Form.Item>
      </Col>
      <Col xs={12} md={6}>
        <Form.Item name={[prefix, 'pin']} label={t('wizard.address.pin')} rules={[{ pattern: /^[1-9]\d{5}$/, message: t('wizard.address.pinRule') }]}>
          <Input size="large" inputMode="numeric" maxLength={6} className="num" />
        </Form.Item>
      </Col>
      <Col xs={12} md={6}>
        <Form.Item name={[prefix, 'state']} label={t('wizard.address.state')}><Input size="large" placeholder="Karnataka" /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={[prefix, 'landmark']} label={t('wizard.address.landmark')}><Input /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={[prefix, 'residenceType']} label={t('wizard.address.residence')}>
          <Radio.Group optionType="button" options={[
            { value: 'OWN', label: t('wizard.address.own') }, { value: 'RENTED', label: t('wizard.address.rented') },
            { value: 'FAMILY', label: t('wizard.address.familyHouse') }, { value: 'OTHER', label: t('wizard.address.other') },
          ]} />
        </Form.Item>
      </Col>
    </Row>
  )
}

export function StepAddress() {
  const { t } = useTranslation()
  const same = Form.useWatch('permanentSame', Form.useFormInstance())
  return (
    <>
      <Typography.Title level={5} style={{ marginTop: 0 }}>{t('wizard.address.current')}</Typography.Title>
      <AddressFields prefix="current" required />
      <Divider />
      <Form.Item name="permanentSame" valuePropName="checked">
        <Checkbox>{t('wizard.address.same')}</Checkbox>
      </Form.Item>
      {same === false && (
        <>
          <Typography.Title level={5}>{t('wizard.address.permanent')}</Typography.Title>
          <AddressFields prefix="permanent" required={false} />
        </>
      )}
    </>
  )
}

// ---------------------------------------------------------------- Step 3
export function StepFamily({ intro = true }: { intro?: boolean }) {
  const { t } = useTranslation()
  const form = Form.useFormInstance<WizardValues>()
  const family = Form.useWatch('family', form) ?? []
  const nominees = family.filter(f => f?.isNominee)
  const relations = ['wife', 'husband', 'son', 'daughter', 'father', 'mother', 'brother', 'sister']
    .map(k => ({ value: t(`wizard.family.relations.${k}`) }))

  // A single nominee gets 100% automatically; with more, the clerk splits it
  const nomineeFlags = family.map(f => !!f?.isNominee).join(',')
  useEffect(() => {
    const rows = form.getFieldValue('family') ?? []
    const marked = rows.map((r: FamilyRow, i: number) => (r?.isNominee ? i : -1)).filter((i: number) => i >= 0)
    if (marked.length === 1 && !rows[marked[0]]?.nomineePercent) {
      form.setFieldValue(['family', marked[0], 'nomineePercent'], 100)
    }
  }, [nomineeFlags, form])

  return (
    <>
      {intro && <Intro>{t('wizard.family.intro')}</Intro>}
      <Form.List name="family">
        {(fields, { add, remove }) => (
          <Space direction="vertical" size={14} style={{ width: '100%' }}>
            {fields.map(({ key, name }, index) => (
              <Card key={key} size="small" className="family-row"
                extra={<Button type="text" danger icon={<DeleteOutlined />} onClick={() => remove(name)} aria-label={t('wizard.family.remove')} />}
                title={<span className="muted">{index + 1}</span>}>
                <Row gutter={16}>
                  <Col xs={24} md={8}>
                    <Form.Item name={[name, 'name']} label={t('wizard.family.name')}
                      rules={[({ getFieldValue }) => ({ required: !!getFieldValue(['family', name, 'relationship']), message: t('wizard.required') })]}>
                      <Input />
                    </Form.Item>
                  </Col>
                  <Col xs={14} md={6}>
                    <Form.Item name={[name, 'relationship']} label={t('wizard.family.relation')}
                      rules={[({ getFieldValue }) => ({ required: !!getFieldValue(['family', name, 'name']), message: t('wizard.required') })]}>
                      <AutoComplete options={relations} />
                    </Form.Item>
                  </Col>
                  <Col xs={10} md={3}>
                    <Form.Item name={[name, 'age']} label={t('wizard.family.age')}><InputNumber min={0} max={120} precision={0} style={{ width: '100%' }} /></Form.Item>
                  </Col>
                  <Col xs={24} md={7}>
                    <Form.Item name={[name, 'phone']} label={t('wizard.family.mobile')} rules={[{ pattern: PHONE, message: t('admit.phoneRule') }]}>
                      <Input inputMode="numeric" maxLength={10} className="num" />
                    </Form.Item>
                  </Col>
                  <Col xs={12} md={6}>
                    <Form.Item name={[name, 'isDependent']} label={t('wizard.family.dependent')} valuePropName="checked"><Switch /></Form.Item>
                  </Col>
                  <Col xs={12} md={6}>
                    <Form.Item name={[name, 'isNominee']} label={t('wizard.family.nominee')} valuePropName="checked"><Switch /></Form.Item>
                  </Col>
                  {family[index]?.isNominee && (
                    <Col xs={12} md={5}>
                      <Form.Item name={[name, 'nomineePercent']} label={t('wizard.family.share')} rules={[{ required: true, message: t('wizard.required') }]}>
                        <InputNumber min={1} max={100} precision={0} suffix="%" style={{ width: '100%' }} />
                      </Form.Item>
                    </Col>
                  )}
                  <Col xs={12} md={7}>
                    <Form.Item name={[name, 'linkedMemberNo']} label={t('wizard.family.memberNo')} normalize={v => v?.toUpperCase()}>
                      <Input className="num" placeholder="M-KLD-000001" />
                    </Form.Item>
                  </Col>
                </Row>
              </Card>
            ))}
            <Button icon={<PlusOutlined />} onClick={() => add({})} size="large">{t('wizard.family.add')}</Button>
          </Space>
        )}
      </Form.List>
      {nominees.length === 0 && <Alert type="warning" showIcon title={t('wizard.family.noNominee')} style={{ marginTop: 16 }} />}
    </>
  )
}

// ---------------------------------------------------------------- Step 4
export function StepDocuments() {
  const { t } = useTranslation()
  const slot = (kind: string, label: string, opts: Partial<React.ComponentProps<typeof DocumentSlot>> = {}) => (
    <Form.Item name={['docs', kind]} noStyle>
      <DocumentSlot label={label} onChange={() => {}} {...opts} />
    </Form.Item>
  )
  return (
    <>
      <Intro>{t('wizard.docs.intro')}</Intro>
      <div className="doc-grid">
        {slot('PHOTO', t('wizard.docs.photo'), { maxDim: 600, facing: 'user', hint: t('wizard.docs.photoHint') })}
        {slot('SIGNATURE', t('wizard.docs.signature'), { maxDim: 800 })}
        {slot('AADHAAR', t('wizard.docs.aadhaar'), { mask: true, hint: t('wizard.docs.aadhaarHint') })}
        {slot('PAN', t('wizard.docs.pan'))}
        {slot('VOTER', t('wizard.docs.voter'))}
        {slot('DL', t('wizard.docs.dl'))}
      </div>
      <div style={{ marginTop: 24 }}><KycNumberFields /></div>
    </>
  )
}

/** Aadhaar last 4, PAN and voter ID numbers (used in admission and in the edit panel). */
export function KycNumberFields() {
  const { t } = useTranslation()
  return (
      <Row gutter={20}>
      <Col xs={24} md={8}>
        <Form.Item name="aadhaarLast4" label={t('wizard.docs.aadhaarLast4')} rules={[{ pattern: /^\d{4}$/, message: t('admit.aadhaarRule') }]}>
          <Input inputMode="numeric" maxLength={4} className="num" prefix={<span className="muted">XXXX XXXX</span>} />
        </Form.Item>
      </Col>
      <Col xs={24} md={8}>
        <Form.Item name="pan" label={t('wizard.docs.panNo')} normalize={v => v?.toUpperCase()} rules={[{ pattern: /^[A-Z]{5}\d{4}[A-Z]$/, message: t('admit.panRule') }]}>
          <Input maxLength={10} className="num" />
        </Form.Item>
      </Col>
      <Col xs={24} md={8}>
        <Form.Item name="voterId" label={t('wizard.docs.voterNo')} normalize={v => v?.toUpperCase()}>
          <Input maxLength={20} className="num" />
        </Form.Item>
      </Col>
    </Row>
  )
}

// ---------------------------------------------------------------- Step 5
/** Up to three people who know the member. */
export function ReferenceList() {
  const { t } = useTranslation()
  return (
    <Form.List name="references">
      {(fields, { add, remove }) => (
        <Space direction="vertical" size={12} style={{ width: '100%' }}>
          {fields.map(({ key, name }) => (
            <Row gutter={12} key={key} align="bottom">
              <Col xs={24} md={7}>
                <Form.Item name={[name, 'name']} label={t('wizard.refs.name')} rules={[{ required: true, message: t('wizard.required') }]}><Input /></Form.Item>
              </Col>
              <Col xs={12} md={5}>
                <Form.Item name={[name, 'phone']} label={t('wizard.refs.mobile')} rules={[{ pattern: PHONE, message: t('admit.phoneRule') }]}>
                  <Input inputMode="numeric" maxLength={10} className="num" />
                </Form.Item>
              </Col>
              <Col xs={12} md={5}>
                <Form.Item name={[name, 'relationship']} label={t('wizard.refs.relation')}><Input /></Form.Item>
              </Col>
              <Col xs={20} md={5}>
                <Form.Item name={[name, 'linkedMemberNo']} label={t('wizard.refs.memberNo')} normalize={v => v?.toUpperCase()}><Input className="num" /></Form.Item>
              </Col>
              <Col xs={4} md={2}>
                <Form.Item><Button type="text" danger icon={<DeleteOutlined />} onClick={() => remove(name)} aria-label={t('wizard.family.remove')} /></Form.Item>
              </Col>
            </Row>
          ))}
          {fields.length < 3 && <Button icon={<PlusOutlined />} onClick={() => add({})}>{t('wizard.refs.add')}</Button>}
        </Space>
      )}
    </Form.List>
  )
}

/**
 * The member's own bank account (for NEFT payouts). All four or none.
 * When editing, savedAccount (XXXX1234) means a blank account number keeps the saved one.
 */
export function BankFields({ savedAccount }: { savedAccount?: string }) {
  const { t } = useTranslation()
  const bankFields = ['bankName', 'holderName', 'accountNo', 'ifsc'] as const
  const bankRule = ({ getFieldValue }: { getFieldValue: (n: (string | number)[]) => unknown }) => ({
    validator(_: unknown, value: unknown) {
      const any = bankFields.some(f => String(getFieldValue(['bank', f]) ?? '').trim())
      return !any || String(value ?? '').trim() ? Promise.resolve() : Promise.reject(new Error(t('wizard.refs.bankAllOrNone')))
    },
  })
  const deps = bankFields.map(f => ['bank', f])
  return (
    <Row gutter={20}>
      <Col xs={24} md={12}>
        <Form.Item name={['bank', 'bankName']} label={t('wizard.refs.bankName')} dependencies={deps} rules={[bankRule]}><Input /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={['bank', 'holderName']} label={t('wizard.refs.holder')} dependencies={deps} rules={[bankRule]}><Input /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={['bank', 'accountNo']} label={t('wizard.refs.account')} dependencies={deps}
          extra={savedAccount ? t('member.edit.keepAccount', { masked: savedAccount }) : undefined}
          rules={[savedAccount ? {} : bankRule, { pattern: /^\d{6,20}$/, message: '6–20' }]}>
          <Input inputMode="numeric" className="num" placeholder={savedAccount} />
        </Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <Form.Item name={['bank', 'ifsc']} label={t('wizard.refs.ifsc')} dependencies={deps} normalize={v => v?.toUpperCase()}
          rules={[bankRule, { pattern: /^[A-Z]{4}0[A-Z0-9]{6}$/, message: t('wizard.refs.ifscRule') }]}>
          <Input maxLength={11} className="num" placeholder="SBIN0001234" />
        </Form.Item>
      </Col>
    </Row>
  )
}

export function StepReferences() {
  const { t } = useTranslation()
  return (
    <>
      <Intro>{t('wizard.refs.intro')}</Intro>
      <ReferenceList />

      <Divider />
      <Typography.Title level={5}>{t('wizard.refs.bank')}</Typography.Title>
      <Intro>{t('wizard.refs.bankIntro')}</Intro>
      <BankFields />
      <Row gutter={20}>
        <Col xs={24} md={12}>
          <Form.Item name="referrerMemberNo" label={t('wizard.refs.referrer')} normalize={v => v?.toUpperCase()}><Input className="num" /></Form.Item>
        </Col>
      </Row>
    </>
  )
}

// ---------------------------------------------------------------- Step 6
type MoneyMath = ReturnType<typeof shareMath>

export function StepMembership({ money, charges, branchName, businessDate }: { money: MoneyMath; charges: AdmissionCharge[]; branchName: string; businessDate?: string }) {
  const { t } = useTranslation()
  return (
    <Row gutter={28}>
      <Col xs={24} md={12}>
        <Form.Item name="shares" label={t('admit.shares')} extra={`${money.minShares}–${money.maxShares}`}
          rules={[{ required: true, type: 'number', min: money.minShares, max: money.maxShares, message: t('errors.SHARES_OUT_OF_RANGE') }]}>
          <InputNumber min={1} precision={0} style={{ width: '100%' }} size="large" className="num" />
        </Form.Item>
        <Form.Item name="savings" label={t('admit.savings')} extra={money.minOpening ? `₹ ${money.minOpening}+` : undefined}
          rules={[{ validator: (_, v) => !v || (toPaise(v) ?? -1) >= money.minOpening * 100 ? Promise.resolve() : Promise.reject(new Error(t('errors.MIN_OPENING'))) }]}>
          <Input prefix="₹" inputMode="decimal" size="large" className="num" />
        </Form.Item>
        <ChargePicker charges={charges} />
        <Descriptions column={1} size="small">
          <Descriptions.Item label={t('wizard.money.branch')}>{branchName}</Descriptions.Item>
          <Descriptions.Item label={t('wizard.money.joined')}>{businessDate ? dayjs(businessDate).format('DD MMM YYYY') : '—'}</Descriptions.Item>
        </Descriptions>
        <Form.Item name="oldAccountNo" label={t('wizard.money.oldAccount')} style={{ marginTop: 12 }}><Input className="num" /></Form.Item>
      </Col>
      <Col xs={24} md={12}>
        <CashSummary money={money} />
      </Col>
    </Row>
  )
}

export function CashSummary({ money }: { money: MoneyMath }) {
  const { t } = useTranslation()
  const name = useLocalName()
  return (
    <div className="cash-summary">
      <Row justify="space-between"><span>{t('admit.shareValue', { count: money.count, face: money.face })}</span><Money value={money.count * money.face} /></Row>
      {money.charges.map(c => (
        <Row key={c.code} justify="space-between"><span>{name(c.nameEn, c.nameKn)}</span><Money value={c.amount} /></Row>
      ))}
      {money.savingsPaise > 0 && <Row justify="space-between"><span>{t('admit.savings')}</span><Money value={fromPaise(money.savingsPaise)} /></Row>}
      <Divider style={{ margin: '12px 0' }} />
      <Row justify="space-between" className="cash-total"><span>{t('admit.collect')}</span><Money value={fromPaise(money.totalPaise)} /></Row>
      <div className="muted" style={{ fontStyle: 'italic', marginTop: 4 }}>{amountInWords(money.totalPaise)}</div>
      {money.charges.length > 0 && <div className="muted small" style={{ marginTop: 6 }}>{t('charges.notRefunded')}</div>}
    </div>
  )
}

/**
 * The sangha's admission charges: mandatory ones are shown ticked and locked; optional ones
 * (Kalyan fund, building fund, miscellaneous) can be ticked or not for this member.
 */
export function ChargePicker({ charges }: { charges: AdmissionCharge[] }) {
  const { t } = useTranslation()
  const name = useLocalName()
  const active = charges.filter(c => c.isActive)
  const optional = active.filter(c => !c.mandatory)
  if (active.length === 0) return null
  return (
    <div className="charge-picker">
      <div className="charge-picker-title">{t('charges.title')}</div>
      {active.filter(c => c.mandatory).map(c => (
        <Checkbox key={c.code} checked disabled className="charge-row">
          <span>{name(c.nameEn, c.nameKn)}</span> <Money value={c.amount} /> <span className="muted small">({t('charges.always')})</span>
        </Checkbox>
      ))}
      {optional.length > 0 && (
        <Form.Item name="optionalCharges" style={{ marginBottom: 0 }}>
          <Checkbox.Group style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            {optional.map(c => (
              <Checkbox key={c.code} value={c.code} className="charge-row"><span>{name(c.nameEn, c.nameKn)}</span> <Money value={c.amount} /></Checkbox>
            ))}
          </Checkbox.Group>
        </Form.Item>
      )}
    </div>
  )
}

// ---------------------------------------------------------------- Step 7
export function StepReview({ values: v, money, onEdit }: { values: WizardValues; money: MoneyMath; onEdit: (step: number) => void }) {
  const { t } = useTranslation()
  const none = <span className="muted">{t('wizard.review.nothing')}</span>
  const addr = (a?: WizardValues['current']) => a ? [a.line, a.villageCity, a.taluk, a.district, a.pin].filter(Boolean).join(', ') || null : null
  const nominees = (v.family ?? []).filter(f => f?.isNominee && f.name)
  const docs = Object.entries(v.docs ?? {}).filter(([, d]) => d)
  const section = (title: string, step: number, body: React.ReactNode) => (
    <Card size="small" title={title} extra={<Button type="link" onClick={() => onEdit(step)}>{t('wizard.review.edit')}</Button>} style={{ marginBottom: 14 }}>
      {body}
    </Card>
  )
  const gender = v.gender === 'M' ? t('admit.male') : v.gender === 'F' ? t('admit.female') : t('admit.other')

  return (
    <>
      <Intro>{t('wizard.review.intro')}</Intro>
      <Row gutter={20}>
        <Col xs={24} lg={14}>
          {section(t('wizard.steps.member'), 0, (
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t('members.name')}>{v.nameEn}{v.nameKn ? ` / ${v.nameKn}` : ''}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.member.fatherOrSpouse')}>{v.fatherOrSpouse}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.member.gender')}>{gender}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.member.dob')}>{v.dateOfBirth?.format('DD MMM YYYY')}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.member.mobile')}><span className="num">{v.phone}</span></Descriptions.Item>
            </Descriptions>
          ))}
          {section(t('wizard.steps.address'), 1, <div>{addr(v.current) ?? none}</div>)}
          {section(t('wizard.review.nominees'), 2, nominees.length
            ? <div>{nominees.map(n => <div key={n.name}>{n.name} ({n.relationship}), {n.nomineePercent}%</div>)}</div> : none)}
          {section(t('wizard.review.documents'), 3, docs.length ? (
            <Space wrap>{docs.map(([k, d]) => <img key={k} src={d!.dataUrl} alt={k} className="review-thumb" />)}</Space>
          ) : none)}
        </Col>
        <Col xs={24} lg={10}>
          {section(t('wizard.steps.membership'), 5, <CashSummary money={money} />)}
        </Col>
      </Row>
    </>
  )
}

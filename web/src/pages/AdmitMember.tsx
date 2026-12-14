import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Col, DatePicker, Divider, Form, Input, InputNumber, Radio, Row, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../api/client'
import { useBranchSession } from '../api/queries'
import type { AdmitMemberRequest, MemberDetail } from '../api/types'
import { Money } from '../components/Money'
import { useErrorText } from '../i18n'
import { amountInWords, fromPaise, newKey, toPaise } from '../lib/money'

interface Product { code: string; kind: string; rules: Record<string, number | string> }

interface Fields {
  nameEn: string; nameKn?: string; fatherOrSpouse?: string; gender?: 'M' | 'F' | 'O'; dateOfBirth?: Dayjs
  phone?: string; addressEn?: string; addressKn?: string; aadhaarLast4?: string; pan?: string
  nomineeName?: string; nomineeRelationship?: string; shares: number; savings?: string
}

export default function AdmitMember() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const nav = useNavigate()
  const qc = useQueryClient()
  const session = useBranchSession()
  const [form] = Form.useForm<Fields>()
  const [key] = useState(() => newKey('adm'))

  const products = useQuery({ queryKey: ['products'], queryFn: () => api<Product[]>('/products') })
  const share = products.data?.find(p => p.kind === 'SHARE')?.rules ?? {}
  const savingsRules = products.data?.find(p => p.kind === 'SAVINGS')?.rules ?? {}
  const face = Number(share.face_value ?? 0)
  const fee = Number(share.admission_fee ?? 0)
  const minShares = Number(share.min_shares ?? 1)
  const maxShares = Number(share.max_shares ?? 10000)
  const minOpening = Number(savingsRules.min_opening ?? 0)

  // Default the share count to the product minimum once the rules arrive
  useEffect(() => {
    if (products.isSuccess && !form.isFieldTouched('shares')) form.setFieldsValue({ shares: minShares })
  }, [products.isSuccess, minShares, form])

  const shares = Form.useWatch('shares', form) ?? minShares
  const savingsText = Form.useWatch('savings', form) ?? ''
  const savingsPaise = savingsText ? toPaise(savingsText) ?? 0 : 0
  const totalPaise = Math.round(shares * face * 100) + Math.round(fee * 100) + savingsPaise
  const day = session.data?.day
  const dayOpen = day?.state === 'OPEN'

  const admit = useMutation({
    mutationFn: (f: Fields) => {
      const body: AdmitMemberRequest = {
        nameEn: f.nameEn, nameKn: f.nameKn, fatherOrSpouse: f.fatherOrSpouse, gender: f.gender,
        dateOfBirth: f.dateOfBirth?.format('YYYY-MM-DD'), phone: f.phone, addressEn: f.addressEn,
        addressKn: f.addressKn, aadhaarLast4: f.aadhaarLast4, pan: f.pan?.toUpperCase(),
        joinedOn: day!.businessDate,
        nominee: f.nomineeName ? { name: f.nomineeName, relationship: f.nomineeRelationship ?? '' } : undefined,
        shares: f.shares,
        savingsOpeningDeposit: savingsPaise ? fromPaise(savingsPaise) : undefined,
        idempotencyKey: key,
      }
      return api<MemberDetail>('/members', { body })
    },
    onSuccess: m => {
      message.success(t('admit.done', { name: m.nameEn, no: m.memberNo }), 6)
      void qc.invalidateQueries({ queryKey: ['members'] })
      void qc.invalidateQueries({ queryKey: ['drawer'] })
      nav(`/members/${m.id}`, { replace: true })
    },
  })

  return (
    <div className="page">
      <h1 className="page-title">{t('admit.title')}</h1>
      {!dayOpen && session.isSuccess && <Alert type="warning" showIcon title={t('day.notOpenHint')} style={{ marginBottom: 16 }} />}
      <Form<Fields>
        form={form}
        layout="vertical"
        requiredMark="optional"
        initialValues={{ shares: minShares }}
        onFinish={f => admit.mutate(f)}
        scrollToFirstError
      >
        <Row gutter={24}>
          <Col xs={24} lg={15}>
            <Card title={t('admit.person')} style={{ marginBottom: 20 }}>
              <Row gutter={16}>
                <Col xs={24} md={12}>
                  <Form.Item name="nameEn" label={t('admit.nameEn')} rules={[{ required: true, min: 2 }]}><Input autoFocus /></Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="nameKn" label={t('admit.nameKn')}><Input lang="kn" /></Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="fatherOrSpouse" label={t('admit.fatherOrSpouse')}><Input /></Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="gender" label={t('admit.gender')}>
                    <Radio.Group optionType="button" options={[
                      { value: 'M', label: t('admit.male') }, { value: 'F', label: t('admit.female') }, { value: 'O', label: t('admit.other') },
                    ]} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="dateOfBirth" label={t('admit.dob')}>
                    <DatePicker format="DD-MM-YYYY" style={{ width: '100%' }} disabledDate={d => d.isAfter(dayjs().subtract(18, 'year'))} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="phone" label={t('admit.phone')} rules={[{ pattern: /^[6-9]\d{9}$/, message: t('admit.phoneRule') }]}>
                    <Input inputMode="numeric" maxLength={10} className="num" />
                  </Form.Item>
                </Col>
                <Col xs={24}>
                  <Form.Item name="addressKn" label={t('admit.address')}><Input.TextArea rows={2} /></Form.Item>
                </Col>
              </Row>
              <Divider titlePlacement="start" plain>{t('admit.kyc')}</Divider>
              <Row gutter={16}>
                <Col xs={24} md={12}>
                  <Form.Item name="aadhaarLast4" label={t('admit.aadhaar')} rules={[{ pattern: /^\d{4}$/, message: t('admit.aadhaarRule') }]}>
                    <Input inputMode="numeric" maxLength={4} className="num" prefix={<span className="muted">XXXX XXXX</span>} />
                  </Form.Item>
                </Col>
                <Col xs={24} md={12}>
                  <Form.Item name="pan" label={t('admit.pan')} normalize={v => v?.toUpperCase()} rules={[{ pattern: /^[A-Z]{5}\d{4}[A-Z]$/, message: t('admit.panRule') }]}>
                    <Input maxLength={10} className="num" />
                  </Form.Item>
                </Col>
              </Row>
              <Divider titlePlacement="start" plain>{t('admit.nominee')}</Divider>
              <Row gutter={16}>
                <Col xs={24} md={12}><Form.Item name="nomineeName" label={t('admit.nomineeName')}><Input /></Form.Item></Col>
                <Col xs={24} md={12}>
                  <Form.Item name="nomineeRelationship" label={t('admit.relationship')}
                    dependencies={['nomineeName']}
                    rules={[({ getFieldValue }) => ({ required: !!getFieldValue('nomineeName') })]}>
                    <Input />
                  </Form.Item>
                </Col>
              </Row>
            </Card>
          </Col>

          <Col xs={24} lg={9}>
            <Card title={t('admit.money')} style={{ position: 'sticky', top: 16 }}>
              <Form.Item name="shares" label={t('admit.shares')} extra={`${minShares}–${maxShares}`}
                rules={[{ required: true, type: 'number', min: minShares, max: maxShares, message: t('errors.SHARES_OUT_OF_RANGE') }]}>
                <InputNumber min={minShares} max={maxShares} precision={0} style={{ width: '100%' }} size="large" />
              </Form.Item>
              <Form.Item
                name="savings"
                label={t('admit.savings')}
                extra={minOpening ? `₹ ${minOpening}+` : undefined}
                rules={[{
                  validator: (_, v) => !v || ((toPaise(v) ?? -1) >= minOpening * 100)
                    ? Promise.resolve() : Promise.reject(new Error(t('errors.MIN_OPENING'))),
                }]}
              >
                <Input prefix="₹" inputMode="decimal" size="large" className="num" />
              </Form.Item>

              <div style={{ background: '#F5F7F4', borderRadius: 8, padding: 16 }}>
                <Row justify="space-between"><span>{t('admit.shareValue', { count: shares, face })}</span><Money value={shares * face} /></Row>
                {fee > 0 && <Row justify="space-between"><span>{t('admit.fee')}</span><Money value={fee} /></Row>}
                {savingsPaise > 0 && <Row justify="space-between"><span>{t('admit.savings')}</span><Money value={fromPaise(savingsPaise)} /></Row>}
                <Divider style={{ margin: '10px 0' }} />
                <Row justify="space-between" style={{ fontSize: 20, fontWeight: 600 }}>
                  <span>{t('admit.collect')}</span><Money value={fromPaise(totalPaise)} />
                </Row>
                <Typography.Text type="secondary" italic>{amountInWords(totalPaise)}</Typography.Text>
              </div>

              {admit.error && <Alert type="error" showIcon title={errorText(admit.error)} style={{ marginTop: 16 }} />}
              <Button type="primary" htmlType="submit" size="large" block style={{ marginTop: 18, height: 52 }}
                loading={admit.isPending} disabled={!dayOpen || !products.isSuccess}>
                {t('admit.submit')}
              </Button>
            </Card>
          </Col>
        </Row>
      </Form>
    </div>
  )
}

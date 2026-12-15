import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Col, Divider, Drawer, Form, Grid, Input, Popconfirm, Row, Space, Typography } from 'antd'
import dayjs from 'dayjs'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { ApiError, api } from '../../api/client'
import type { AddressDto, MemberDetail } from '../../api/types'
import { useErrorText } from '../../i18n'
import { fromPaise } from '../../lib/money'
import type { WizardValues } from '../admit/AdmitWizard'
import { BankFields, KycNumberFields, ReferenceList, StepAddress, StepFamily, StepMember } from '../admit/steps'

export type Section = 'personal' | 'addresses' | 'family' | 'references' | 'bank'

const clean = (s?: string) => (s && s.trim() ? s.trim() : undefined)
const addr = (a?: AddressDto) => a ? {
  line: a.line ?? undefined, villageCity: a.villageCity ?? undefined, taluk: a.taluk ?? undefined, district: a.district ?? undefined,
  state: a.state ?? undefined, pin: a.pin ?? undefined, landmark: a.landmark ?? undefined,
  residenceType: (a.residenceType ?? undefined) as 'OWN' | 'RENTED' | 'FAMILY' | 'OTHER' | undefined,
} : {}

/** What the saved member looks like in the admission form's shape, so the same fields can edit it. */
function toForm(m: MemberDetail): WizardValues {
  const current = m.addresses.find(a => a.kind === 'CURRENT')
  const permanent = m.addresses.find(a => a.kind === 'PERMANENT')
  return {
    nameEn: m.nameEn, nameKn: m.nameKn ?? undefined, fatherOrSpouse: m.fatherOrSpouse ?? undefined, motherName: m.motherName ?? undefined,
    gender: (m.gender ?? undefined) as WizardValues['gender'], dateOfBirth: m.dateOfBirth ? dayjs(m.dateOfBirth) : undefined,
    maritalStatus: m.maritalStatus ?? undefined, occupation: m.occupation ?? undefined,
    monthlyIncome: m.monthlyIncome ? Number(m.monthlyIncome) : undefined,
    phone: m.phone ?? undefined, whatsappSame: !m.whatsapp || m.whatsapp === m.phone, whatsapp: m.whatsapp ?? undefined,
    email: m.email ?? undefined, oldAccountNo: m.oldAccountNo ?? undefined,
    aadhaarLast4: m.aadhaarLast4 ?? undefined, pan: m.pan ?? undefined, voterId: m.voterId ?? undefined,
    referrerMemberNo: m.referrerMemberNo ?? undefined,
    current: addr(current), permanentSame: !permanent || permanent.sameAsCurrent, permanent: permanent?.sameAsCurrent ? {} : addr(permanent),
    family: m.family.map(f => ({
      name: f.name, relationship: f.relationship, age: f.age ?? undefined, phone: f.phone ?? undefined, isDependent: f.isDependent,
      isNominee: f.isNominee, nomineePercent: f.nomineePercent ? Number(f.nomineePercent) : undefined, linkedMemberNo: f.linkedMemberNo ?? undefined,
    })),
    references: m.references.map(r => ({ name: r.name, phone: r.phone ?? undefined, relationship: r.relationship ?? undefined, linkedMemberNo: r.linkedMemberNo ?? undefined })),
    bank: m.bank ? { bankName: m.bank.bankName, holderName: m.bank.holderName, accountNo: '', ifsc: m.bank.ifsc } : {},
  }
}

function toBody(section: Section, v: WizardValues, version: number): unknown {
  switch (section) {
    case 'personal': return {
      version, nameEn: v.nameEn!.trim(), nameKn: clean(v.nameKn), fatherOrSpouse: clean(v.fatherOrSpouse), motherName: clean(v.motherName),
      gender: v.gender, dateOfBirth: v.dateOfBirth?.format('YYYY-MM-DD'), maritalStatus: v.maritalStatus, occupation: clean(v.occupation),
      monthlyIncome: v.monthlyIncome !== undefined && v.monthlyIncome !== null ? fromPaise(Math.round(v.monthlyIncome * 100)) : undefined,
      phone: clean(v.phone), whatsapp: v.whatsappSame ? clean(v.phone) : clean(v.whatsapp), email: clean(v.email),
      oldAccountNo: clean(v.oldAccountNo), aadhaarLast4: clean(v.aadhaarLast4), pan: clean(v.pan)?.toUpperCase(),
      voterId: clean(v.voterId)?.toUpperCase(), referrerMemberNo: clean(v.referrerMemberNo),
    }
    case 'addresses': return {
      version, current: { ...v.current, state: v.current?.state || 'Karnataka' },
      permanentSameAsCurrent: v.permanentSame !== false, permanent: v.permanentSame === false ? v.permanent : undefined,
    }
    case 'family': return {
      version,
      family: (v.family ?? []).filter(f => f?.name).map(f => ({
        name: f.name!.trim(), relationship: f.relationship!.trim(), age: f.age, phone: clean(f.phone),
        isDependent: !!f.isDependent, isNominee: !!f.isNominee,
        nomineePercent: f.isNominee ? Number(f.nomineePercent) : undefined, linkedMemberNo: clean(f.linkedMemberNo),
      })),
    }
    case 'references': return {
      version,
      references: (v.references ?? []).filter(r => r?.name).map(r => ({
        name: r.name!.trim(), phone: clean(r.phone), relationship: clean(r.relationship), linkedMemberNo: clean(r.linkedMemberNo),
      })),
    }
    case 'bank': {
      const b = v.bank ?? {}
      const filled = [b.bankName, b.holderName, b.accountNo, b.ifsc].some(x => x && String(x).trim())
      return {
        version,
        bank: filled ? { bankName: b.bankName!.trim(), holderName: b.holderName!.trim(), accountNo: (b.accountNo ?? '').trim(), ifsc: b.ifsc!.trim().toUpperCase() } : null,
      }
    }
  }
}

const ROUTE: Record<Section, string> = { personal: 'personal', addresses: 'addresses', family: 'family', references: 'references', bank: 'bank' }

/**
 * Edit one part of a member's record in a side panel, using the same fields and checks as admission.
 * Saving sends the version that was opened; if someone else saved first, the clerk is asked to reload.
 */
export function EditSection({ m, section, onClose }: { m: MemberDetail; section: Section | null; onClose: () => void }) {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const screens = Grid.useBreakpoint()
  const [form] = Form.useForm<WizardValues>()
  const [opened, setOpened] = useState<MemberDetail>(m)

  useEffect(() => {
    if (section) { setOpened(m); form.resetFields(); form.setFieldsValue(toForm(m)) }
    // Only when a panel opens: later refreshes of the member must not wipe what the clerk is typing
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [section])

  const save = useMutation({
    mutationFn: (body: unknown) => api<MemberDetail>(`/members/${m.id}/${ROUTE[section!]}`, { method: 'PUT', body }),
    onSuccess: async updated => {
      qc.setQueryData(['member', String(m.id)], updated)
      await Promise.all([
        qc.invalidateQueries({ queryKey: ['activity', String(m.id)] }),
        qc.invalidateQueries({ queryKey: ['same-mobile', String(m.id)] }),
      ])
      message.success(t('member.edit.saved'))
      onClose()
    },
  })

  const submit = async () => {
    try {
      await form.validateFields()
    } catch {
      return
    }
    save.mutate(toBody(section!, form.getFieldsValue(true), opened.version))
  }

  const close = () => {
    if (!form.isFieldsTouched()) { save.reset(); onClose(); return }
    modal.confirm({
      title: t('member.edit.discardTitle'), content: t('member.edit.discardBody'),
      okText: t('member.edit.discard'), okButtonProps: { danger: true }, cancelText: t('member.edit.keepEditing'),
      onOk: () => { save.reset(); onClose() },
    })
  }

  const reload = async () => {
    const fresh = await qc.fetchQuery({ queryKey: ['member', String(m.id)], queryFn: () => api<MemberDetail>(`/members/${m.id}`), staleTime: 0 })
    setOpened(fresh); form.resetFields(); form.setFieldsValue(toForm(fresh)); save.reset()
  }

  const stale = save.error instanceof ApiError && save.error.code === 'STALE_MEMBER'

  return (
    <Drawer
      open={!!section}
      onClose={close}
      title={section ? t(`member.edit.title.${section}`) : ''}
      width={screens.md ? 760 : '100%'}
      destroyOnHidden
      maskClosable={false}
      className="edit-drawer"
      footer={
        <div className="edit-footer">
          {section === 'bank' && opened.bank
            ? (
              <Popconfirm title={t('member.edit.removeBankConfirm')} okText={t('member.edit.remove')} okButtonProps={{ danger: true }}
                cancelText={t('common.cancel')} onConfirm={() => save.mutate({ version: opened.version, bank: null })}>
                <Button danger type="text">{t('member.edit.removeBank')}</Button>
              </Popconfirm>
            )
            : <span />}
          <Space>
            <Button size="large" onClick={close}>{t('common.cancel')}</Button>
            <Button size="large" type="primary" loading={save.isPending} onClick={submit} disabled={stale}>{t('common.save')}</Button>
          </Space>
        </div>
      }
    >
      {stale && (
        <Alert type="warning" showIcon style={{ marginBottom: 16 }} title={t('member.edit.staleTitle')} description={t('member.edit.staleBody')}
          action={<Button size="small" onClick={reload}>{t('member.edit.reload')}</Button>} />
      )}
      {save.isError && !stale && <Alert type="error" showIcon style={{ marginBottom: 16 }} title={errorText(save.error)} />}

      <Form form={form} layout="vertical" requiredMark={(label, { required }) => <>{label}{required && <span className="req" aria-hidden>*</span>}</>}
        onFinish={submit} scrollToFirstError>
        {section === 'personal' && (
          <>
            <StepMember duplicates={null} onAcknowledge={() => {}} intro={false} />
            <Divider />
            <Typography.Title level={5}>{t('member.edit.idNumbers')}</Typography.Title>
            <KycNumberFields />
            <Row gutter={20}>
              <Col xs={24} md={12}>
                <Form.Item name="oldAccountNo" label={t('wizard.money.oldAccount')}><Input className="num" /></Form.Item>
              </Col>
              <Col xs={24} md={12}>
                <Form.Item name="referrerMemberNo" label={t('wizard.refs.referrer')} normalize={v => v?.toUpperCase()}><Input className="num" /></Form.Item>
              </Col>
            </Row>
          </>
        )}
        {section === 'addresses' && <StepAddress />}
        {section === 'family' && <StepFamily intro={false} />}
        {section === 'references' && <ReferenceList />}
        {section === 'bank' && <BankFields savedAccount={opened.bank?.accountNoMasked} />}
      </Form>
    </Drawer>
  )
}

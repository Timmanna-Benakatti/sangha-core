import { DeleteOutlined, EditOutlined, LockOutlined, PlusOutlined, UploadOutlined } from '@ant-design/icons'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, DatePicker, Form, Input, Modal, Radio, Skeleton, Space } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useLogoUrl, useSanghaProfile } from '../../api/queries'
import type { BranchProfile, SanghaProfile } from '../../api/types'
import { useSession } from '../../auth/session'
import { Letterhead } from '../../components/Letterhead'
import { useErrorText, useLocalName } from '../../i18n'
import { loadImage } from '../../lib/image'
import { SettingsNav } from './SettingsNav'

type ProfileFields = Omit<SanghaProfile, 'code' | 'hasLogo' | 'version' | 'branches' | 'registeredOn'> & { registeredOn: Dayjs | null }
type BranchFields = Pick<BranchProfile, 'nameEn' | 'nameKn' | 'addressEn' | 'addressKn' | 'pinCode' | 'phone'>

/** Settings › Sangha profile: the details printed on every receipt, voucher and form. */
export default function SanghaProfilePage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { branch, can } = useSession()
  const qc = useQueryClient()
  const profile = useSanghaProfile()
  const logo = useLogoUrl(profile.data)
  const isAdmin = can('*')
  const [form] = Form.useForm<ProfileFields>()
  const [branchForm] = Form.useForm<BranchFields>()
  const [editingBranch, setEditingBranch] = useState<BranchProfile | null>(null)
  const [addingBranch, setAddingBranch] = useState(false)
  const [newBranchForm] = Form.useForm<BranchFields & { code: string }>()
  const fileInput = useRef<HTMLInputElement>(null)
  const p = profile.data

  useEffect(() => {
    if (p) form.setFieldsValue({ ...p, registeredOn: p.registeredOn ? dayjs(p.registeredOn) : null })
  }, [p, form])

  const refresh = (next: SanghaProfile) => { qc.setQueryData(['sangha-profile'], next); void qc.invalidateQueries({ queryKey: ['session'] }) }
  const onError = (e: unknown) => message.error(errorText(e))

  const save = useMutation({
    mutationFn: (f: ProfileFields) => api<SanghaProfile>('/settings/profile', {
      method: 'PUT', body: { ...f, registeredOn: f.registeredOn ? f.registeredOn.format('YYYY-MM-DD') : null },
    }),
    onSuccess: next => { refresh(next); message.success(t('profile.saved')) },
    onError,
  })
  const saveBranch = useMutation({
    mutationFn: (f: BranchFields) => api<SanghaProfile>(`/settings/branches/${editingBranch!.id}`, { method: 'PUT', body: f }),
    onSuccess: next => { refresh(next); setEditingBranch(null); message.success(t('profile.saved')) },
    onError,
  })
  const addBranch = useMutation({
    mutationFn: (f: BranchFields & { code: string }) => api<SanghaProfile>('/settings/branches', { body: f }),
    onSuccess: next => { refresh(next); setAddingBranch(false); message.success(t('profile.branchAdded')) },
    onError,
  })
  const setLogo = useMutation({
    mutationFn: (body: { contentType: string; base64: string } | null) =>
      body ? api<SanghaProfile>('/settings/profile/logo', { method: 'PUT', body }) : api<SanghaProfile>('/settings/profile/logo', { method: 'DELETE' }),
    onSuccess: next => { refresh(next); message.success(next.hasLogo ? t('profile.logoSaved') : t('profile.logoRemoved')) },
    onError,
  })

  const pickLogo = async (file: File) => {
    try {
      // Keep transparency (PNG) and shrink to a size that prints sharp and stays small
      const img = await loadImage(file)
      const scale = Math.min(1, 400 / Math.max(img.naturalWidth, img.naturalHeight))
      const canvas = document.createElement('canvas')
      canvas.width = Math.round(img.naturalWidth * scale)
      canvas.height = Math.round(img.naturalHeight * scale)
      canvas.getContext('2d')!.drawImage(img, 0, 0, canvas.width, canvas.height)
      const dataUrl = canvas.toDataURL('image/png')
      setLogo.mutate({ contentType: 'image/png', base64: dataUrl.slice(dataUrl.indexOf(',') + 1) })
    } catch {
      message.error(t('profile.logoUnreadable'))
    }
  }

  if (profile.isLoading) return <div className="page"><Skeleton active /></div>
  if (!p) return <div className="page"><Alert type="error" showIcon title={errorText(profile.error)} /></div>

  const canEditBranch = (b: BranchProfile) => isAdmin || b.id === branch?.id
  const legalLock = !isAdmin && <span className="muted small"><LockOutlined /> {t('profile.adminOnly')}</span>

  return (
    <div className="page" style={{ maxWidth: 980 }}>
      <h1 className="page-title">{t('nav.settings')}</h1>
      <SettingsNav />
      <p className="muted" style={{ maxWidth: '72ch' }}>{t('profile.intro')}</p>

      <Card className="letterhead-preview" title={t('profile.preview')} style={{ marginBottom: 16 }}>
        <Letterhead branch={{ code: branch?.code }} />
      </Card>

      <Form<ProfileFields> form={form} layout="vertical" requiredMark={false} onFinish={f => save.mutate(f)}>
        <Card title={t('profile.registration')} extra={legalLock} style={{ marginBottom: 16 }}>
          <div className="form-row one">
            <Form.Item name="nameKn" label={t('profile.nameKn')} rules={[{ required: true, min: 3 }]}><Input.TextArea disabled={!isAdmin} lang="kn" autoSize={{ minRows: 1, maxRows: 3 }} onPressEnter={e => e.preventDefault()} /></Form.Item>
            <Form.Item name="nameEn" label={t('profile.nameEn')} rules={[{ required: true, min: 3 }]}><Input.TextArea disabled={!isAdmin} autoSize={{ minRows: 1, maxRows: 3 }} onPressEnter={e => e.preventDefault()} /></Form.Item>
          </div>
          <Form.Item name="registeredAct" label={t('profile.act')}>
            <Radio.Group disabled={!isAdmin} options={(['KCS_1959', 'SOUHARDA_1997'] as const).map(a => ({ value: a, label: t(`profile.acts.${a}`) }))} />
          </Form.Item>
          <div className="form-row">
            <Form.Item name="registrationNo" label={t('profile.registrationNo')}><Input disabled={!isAdmin} maxLength={60} /></Form.Item>
            <Form.Item name="registeredOn" label={t('profile.registeredOn')}>
              <DatePicker disabled={!isAdmin} format="DD-MM-YYYY" disabledDate={d => d.isAfter(dayjs())} style={{ width: '100%' }} />
            </Form.Item>
          </div>
        </Card>

        <Card title={t('profile.contact')} style={{ marginBottom: 16 }}>
          <div className="form-row">
            <Form.Item name="addressKn" label={t('profile.addressKn')}><Input.TextArea rows={2} lang="kn" maxLength={600} /></Form.Item>
            <Form.Item name="addressEn" label={t('profile.addressEn')}><Input.TextArea rows={2} maxLength={400} /></Form.Item>
          </div>
          <div className="form-row three">
            <Form.Item name="pinCode" label={t('profile.pin')} rules={[{ pattern: /^[1-9]\d{5}$/, message: t('profile.pinHelp') }]}><Input inputMode="numeric" maxLength={6} /></Form.Item>
            <Form.Item name="phone" label={t('profile.phone')} rules={[{ pattern: /^\+?[0-9][0-9 \-/,]{4,30}$/, message: t('profile.phoneHelp') }]}><Input inputMode="tel" /></Form.Item>
            <Form.Item name="email" label={t('profile.email')} rules={[{ type: 'email', message: t('profile.emailHelp') }]}><Input inputMode="email" /></Form.Item>
          </div>
        </Card>

        <Card title={t('profile.tax')} style={{ marginBottom: 16 }}>
          <p className="muted small" style={{ marginTop: 0 }}>{t('profile.taxHelp')}</p>
          <div className="form-row">
            <Form.Item name="pan" label="PAN" normalize={(v?: string) => v?.toUpperCase()} rules={[{ pattern: /^[A-Z]{5}\d{4}[A-Z]$/, message: t('profile.panHelp') }]}><Input maxLength={10} /></Form.Item>
            <Form.Item name="tan" label="TAN" normalize={(v?: string) => v?.toUpperCase()} rules={[{ pattern: /^[A-Z]{4}\d{5}[A-Z]$/, message: t('profile.tanHelp') }]}><Input maxLength={10} /></Form.Item>
          </div>
        </Card>
        <div className="sticky-save">
          <Button type="primary" size="large" htmlType="submit" loading={save.isPending}>{t('profile.save')}</Button>
        </div>
      </Form>

      <Card title={t('profile.logo')} style={{ margin: '16px 0' }}>
        <div className="logo-row">
          <div className="logo-box">{logo.data ? <img src={logo.data} alt={t('profile.logo')} /> : <span className="muted small">{t('profile.noLogo')}</span>}</div>
          <div>
            <p className="muted small" style={{ marginTop: 0 }}>{t('profile.logoHelp')}</p>
            <Space wrap>
              <Button icon={<UploadOutlined />} loading={setLogo.isPending} onClick={() => fileInput.current?.click()}>
                {p.hasLogo ? t('profile.replaceLogo') : t('profile.uploadLogo')}
              </Button>
              {p.hasLogo && <Button danger icon={<DeleteOutlined />} onClick={() => setLogo.mutate(null)}>{t('profile.removeLogo')}</Button>}
            </Space>
            <input ref={fileInput} type="file" accept="image/png,image/jpeg,image/webp" style={{ display: 'none' }}
              onChange={e => { const f = e.target.files?.[0]; if (f) void pickLogo(f); e.target.value = '' }} />
          </div>
        </div>
      </Card>

      <Card title={t('profile.branches')} extra={isAdmin && (
        <Button size="small" icon={<PlusOutlined />} onClick={() => { newBranchForm.resetFields(); setAddingBranch(true) }}>{t('profile.addBranch')}</Button>
      )}>
        <div className="branch-list">
          {p.branches.map(b => (
            <div key={b.id} className="branch-item">
              <div>
                <strong>{name(b.nameEn, b.nameKn)}</strong> <span className="muted num">{b.code}</span>
                {b.isHeadOffice && <span className="muted small"> · {t('profile.headOffice')}</span>}
                <div className="muted small">
                  {[name(b.addressEn ?? '', b.addressKn ?? '') || t('profile.noAddress'), b.pinCode, b.phone && `☎ ${b.phone}`].filter(Boolean).join(' · ')}
                </div>
              </div>
              {canEditBranch(b) && (
                <Button size="small" icon={<EditOutlined />} onClick={() => { branchForm.setFieldsValue(b); setEditingBranch(b) }}>{t('profile.editBranch')}</Button>
              )}
            </div>
          ))}
        </div>
      </Card>

      <Modal open={addingBranch} onCancel={() => setAddingBranch(false)} onOk={() => newBranchForm.submit()} okText={t('profile.addBranch')}
        confirmLoading={addBranch.isPending} title={t('profile.addBranch')} destroyOnHidden>
        <Form form={newBranchForm} layout="vertical" requiredMark={false} onFinish={f => addBranch.mutate(f)}>
          <Form.Item name="code" label={t('profile.branchCode')} extra={t('profile.branchCodeHelp')} normalize={(v?: string) => v?.toUpperCase().replace(/[^A-Z0-9]/g, '')}
            rules={[{ required: true }, { pattern: /^[A-Z0-9]{2,10}$/, message: t('profile.branchCodeHelp') }]}><Input maxLength={10} style={{ maxWidth: 160 }} /></Form.Item>
          <div className="form-row">
            <Form.Item name="nameKn" label={t('profile.branchNameKn')} rules={[{ required: true }]}><Input lang="kn" /></Form.Item>
            <Form.Item name="nameEn" label={t('profile.branchNameEn')} rules={[{ required: true, min: 3 }]}><Input /></Form.Item>
          </div>
          <Form.Item name="addressKn" label={t('profile.addressKn')}><Input.TextArea rows={2} lang="kn" /></Form.Item>
          <div className="form-row">
            <Form.Item name="pinCode" label={t('profile.pin')} rules={[{ pattern: /^[1-9]\d{5}$/, message: t('profile.pinHelp') }]}><Input inputMode="numeric" maxLength={6} /></Form.Item>
            <Form.Item name="phone" label={t('profile.phone')}><Input inputMode="tel" /></Form.Item>
          </div>
          <p className="muted small">{t('profile.branchNext')}</p>
        </Form>
      </Modal>

      <Modal open={editingBranch !== null} onCancel={() => setEditingBranch(null)} onOk={() => branchForm.submit()} okText={t('common.save')}
        confirmLoading={saveBranch.isPending} title={editingBranch ? name(editingBranch.nameEn, editingBranch.nameKn) : ''} destroyOnHidden>
        <Form<BranchFields> form={branchForm} layout="vertical" requiredMark={false} onFinish={f => saveBranch.mutate(f)}>
          <div className="form-row">
            <Form.Item name="nameKn" label={t('profile.branchNameKn')} rules={[{ required: true }]}><Input disabled={!isAdmin} lang="kn" /></Form.Item>
            <Form.Item name="nameEn" label={t('profile.branchNameEn')} rules={[{ required: true, min: 3 }]}><Input disabled={!isAdmin} /></Form.Item>
          </div>
          <Form.Item name="addressKn" label={t('profile.addressKn')}><Input.TextArea rows={2} lang="kn" /></Form.Item>
          <Form.Item name="addressEn" label={t('profile.addressEn')}><Input.TextArea rows={2} /></Form.Item>
          <div className="form-row">
            <Form.Item name="pinCode" label={t('profile.pin')} rules={[{ pattern: /^[1-9]\d{5}$/, message: t('profile.pinHelp') }]}><Input inputMode="numeric" maxLength={6} /></Form.Item>
            <Form.Item name="phone" label={t('profile.phone')} rules={[{ pattern: /^\+?[0-9][0-9 \-/,]{4,30}$/, message: t('profile.phoneHelp') }]}><Input inputMode="tel" /></Form.Item>
          </div>
          {!isAdmin && <p className="muted small"><LockOutlined /> {t('profile.branchNameAdmin')}</p>}
        </Form>
      </Modal>
    </div>
  )
}

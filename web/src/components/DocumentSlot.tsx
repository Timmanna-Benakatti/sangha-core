import { CameraOutlined, DeleteOutlined, UploadOutlined } from '@ant-design/icons'
import { App, Button, Space, Tag } from 'antd'
import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { prepareImage, type PreparedImage } from '../lib/image'
import { CameraCapture } from './CameraCapture'
import { MaskTool } from './MaskTool'

export interface SlotValue extends PreparedImage { masked?: boolean }

/**
 * One document: shows the picture (or an outline of what is expected), and lets the
 * clerk upload a file or take a picture. For Aadhaar it forces the cover-the-digits step.
 */
export function DocumentSlot({ label, hint, value, onChange, maxDim = 1200, mask = false, camera = true, facing = 'environment', readOnly = false, removable = true, busy = false }: {
  label: string; hint?: string; value?: SlotValue | null; onChange: (v: SlotValue | null) => void
  maxDim?: number; mask?: boolean; camera?: boolean; facing?: 'user' | 'environment'
  /** Show the picture only, no buttons */ readOnly?: boolean
  /** Offer the remove button (not for saved documents) */ removable?: boolean
  busy?: boolean
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const fileRef = useRef<HTMLInputElement>(null)
  const [cameraOpen, setCameraOpen] = useState(false)
  const [toMask, setToMask] = useState<PreparedImage | null>(null)

  const accept = (img: PreparedImage) => (mask ? setToMask(img) : onChange(img))

  const onFile = async (file: File | undefined) => {
    if (!file) return
    try {
      accept(await prepareImage(file, maxDim))
    } catch {
      message.error(t('wizard.docs.notImage'))
    }
  }

  return (
    <div className="doc-slot">
      <div className="doc-slot-head">
        <strong>{label}</strong>
        {value && mask && <Tag color="green">{t('wizard.docs.covered')}</Tag>}
      </div>
      <div className="doc-slot-frame">
        {value ? <img src={value.dataUrl} alt={label} /> : <span className="muted">{hint ?? t('wizard.docs.none')}</span>}
      </div>
      {!readOnly && <Space wrap size={6} style={{ marginTop: 10 }}>
        <Button size="small" icon={<UploadOutlined />} loading={busy} onClick={() => fileRef.current?.click()}>{value && !removable ? t('member.docs.replace') : t('wizard.docs.upload')}</Button>
        {camera && <Button size="small" icon={<CameraOutlined />} disabled={busy} onClick={() => setCameraOpen(true)}>{t('wizard.docs.camera')}</Button>}
        {value && removable && <Button size="small" danger type="text" icon={<DeleteOutlined />} onClick={() => onChange(null)} aria-label={t('wizard.docs.remove')} />}
      </Space>}
      <input ref={fileRef} type="file" accept="image/*" style={{ display: 'none' }} tabIndex={-1} aria-hidden onChange={e => { void onFile(e.target.files?.[0]); e.target.value = '' }} />
      <CameraCapture open={cameraOpen} onClose={() => setCameraOpen(false)} onCapture={accept} maxDim={maxDim} facing={facing} />
      {mask && <MaskTool source={toMask} onCancel={() => setToMask(null)} onDone={img => { setToMask(null); onChange({ ...img, masked: true }) }} />}
    </div>
  )
}

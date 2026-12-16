import { CameraOutlined, DeleteOutlined, PictureOutlined, UploadOutlined } from '@ant-design/icons'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { App, Button, Image, Space } from 'antd'
import dayjs from 'dayjs'
import { useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { GoldLoanView, GoldPhoto } from '../../api/types'
import { CameraCapture } from '../../components/CameraCapture'
import { useErrorText } from '../../i18n'
import { prepareImage, type PreparedImage } from '../../lib/image'
import { MAX_GOLD_PHOTOS, useGoldPhotoUrls } from './photos'

const MAX_DIM = 1400

/** Camera and upload buttons that hand back a shrunk JPEG. The back camera is used on phones. */
function TakePhotoButtons({ onPhoto, disabled, busy, size = 'middle' }: {
  onPhoto: (img: PreparedImage) => void; disabled?: boolean; busy?: boolean; size?: 'small' | 'middle'
}) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const fileRef = useRef<HTMLInputElement>(null)
  const [cameraOpen, setCameraOpen] = useState(false)
  const onFile = async (file: File | undefined) => {
    if (!file) return
    try { onPhoto(await prepareImage(file, MAX_DIM)) } catch { message.error(t('wizard.docs.notImage')) }
  }
  return (
    <>
      <Space wrap size={8}>
        <Button size={size} type="primary" ghost icon={<CameraOutlined />} disabled={disabled} loading={busy} onClick={() => setCameraOpen(true)}>{t('gold.p.take')}</Button>
        <Button size={size} icon={<UploadOutlined />} disabled={disabled || busy} onClick={() => fileRef.current?.click()}>{t('gold.p.upload')}</Button>
      </Space>
      <input ref={fileRef} type="file" accept="image/*" capture="environment" style={{ display: 'none' }} tabIndex={-1} aria-hidden
        onChange={e => { void onFile(e.target.files?.[0]); e.target.value = '' }} />
      <CameraCapture open={cameraOpen} onClose={() => setCameraOpen(false)} onCapture={onPhoto} maxDim={MAX_DIM} facing="environment" />
    </>
  )
}

/** Photos taken while entering a new loan, before it is saved. */
export function GoldPhotoPicker({ value, onChange, empty, hint }: {
  value: PreparedImage[]; onChange: (v: PreparedImage[]) => void; empty?: string; hint?: string
}) {
  const { t } = useTranslation()
  return (
    <div>
      {value.length === 0
        ? <div className="gold-photo-empty"><PictureOutlined /><span>{empty ?? t('gold.p.none')}</span></div>
        : (
          <Image.PreviewGroup>
            <div className="gold-photo-grid">
              {value.map((p, i) => (
                <figure key={i} className="gold-photo">
                  <Image src={p.dataUrl} alt={t('gold.p.alt', { n: i + 1 })} />
                  <Button size="small" danger type="text" className="gold-photo-remove" icon={<DeleteOutlined />}
                    aria-label={t('gold.p.remove')} onClick={() => onChange(value.filter((_, j) => j !== i))} />
                  <figcaption className="num">{i + 1}</figcaption>
                </figure>
              ))}
            </div>
          </Image.PreviewGroup>
        )}
      <div style={{ marginTop: 10 }}>
        <TakePhotoButtons disabled={value.length >= MAX_GOLD_PHOTOS} onPhoto={img => onChange([...value, img].slice(0, MAX_GOLD_PHOTOS))} />
      </div>
      <p className="muted small" style={{ margin: '8px 0 0' }}>{hint ?? t('gold.p.hint', { max: MAX_GOLD_PHOTOS })}</p>
    </div>
  )
}

/** The photos of a saved loan, with a way to add more while the gold is held. */
export function GoldPhotoGallery({ loanId, photos, canAdd }: { loanId: number; photos: GoldPhoto[]; canAdd: boolean }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const urls = useGoldPhotoUrls(loanId, photos)
  const add = useMutation({
    mutationFn: (img: PreparedImage) => api<GoldPhoto[]>(`/gold/${loanId}/photos`, { body: { contentType: img.contentType, base64: img.base64, caption: null } }),
    onSuccess: () => { message.success(t('gold.p.added')); void qc.invalidateQueries({ queryKey: ['gold', String(loanId)] }) },
    onError: e => message.error(errorText(e)),
  })
  return (
    <div className="gold-photos-card">
      {photos.length === 0
        ? <div className="gold-photo-empty"><PictureOutlined /><span>{t('gold.p.noneSaved')}</span></div>
        : (
          <Image.PreviewGroup>
            <div className="gold-photo-grid">
              {photos.map((p, i) => (
                <figure key={p.seq} className="gold-photo">
                  {urls[i] ? <Image src={urls[i]} alt={t('gold.p.alt', { n: p.seq })} /> : <div className="gold-photo-loading" />}
                  <figcaption><span className="num">{p.seq}</span> · {p.takenBy} · <span className="num">{dayjs(p.takenAt).format('DD-MM-YYYY')}</span></figcaption>
                </figure>
              ))}
            </div>
          </Image.PreviewGroup>
        )}
      {canAdd && photos.length < MAX_GOLD_PHOTOS && (
        <div style={{ marginTop: 10 }}><TakePhotoButtons size="small" busy={add.isPending} onPhoto={img => add.mutate(img)} /></div>
      )}
    </div>
  )
}

/** Small photos beside a gold loan waiting in Approvals, so the manager sees what was pledged. */
export function ApprovalGoldPhotos({ loanId }: { loanId: number }) {
  const { t } = useTranslation()
  const loan = useQuery({ queryKey: ['gold', String(loanId)], queryFn: () => api<GoldLoanView>(`/gold/${loanId}`) })
  const photos = (loan.data?.photos ?? []).filter(p => p.stage === 'PLEDGE')
  const urls = useGoldPhotoUrls(loanId, photos)
  if (photos.length === 0) return null
  return (
    <Image.PreviewGroup>
      <div className="gold-photo-strip" aria-label={t('gold.p.title')}>
        {photos.map((p, i) => urls[i]
          ? <Image key={p.seq} src={urls[i]} width={72} height={72} style={{ objectFit: 'cover', borderRadius: 6 }} alt={t('gold.p.alt', { n: p.seq })} />
          : <div key={p.seq} className="gold-photo-loading" style={{ width: 72, height: 72 }} />)}
      </div>
    </Image.PreviewGroup>
  )
}

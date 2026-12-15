import { CameraOutlined } from '@ant-design/icons'
import { Alert, Button, Modal, Space } from 'antd'
import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { canvasToPrepared, drawScaled, type PreparedImage } from '../lib/image'

/** Takes a picture with the PC's webcam (or the phone/tablet camera). */
export function CameraCapture({ open, onClose, onCapture, maxDim, facing = 'user' }: {
  open: boolean; onClose: () => void; onCapture: (img: PreparedImage) => void; maxDim: number; facing?: 'user' | 'environment'
}) {
  const { t } = useTranslation()
  const video = useRef<HTMLVideoElement>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!open) return
    let stream: MediaStream | null = null
    let cancelled = false
    setError(null)
    navigator.mediaDevices?.getUserMedia({ video: { facingMode: facing, width: { ideal: 1280 } }, audio: false })
      .then(s => {
        if (cancelled) { s.getTracks().forEach(tr => tr.stop()); return }
        stream = s
        if (video.current) { video.current.srcObject = s; void video.current.play() }
      })
      .catch(() => setError(t('wizard.docs.cameraError')))
    if (!navigator.mediaDevices) setError(t('wizard.docs.cameraError'))
    return () => { cancelled = true; stream?.getTracks().forEach(tr => tr.stop()) }
  }, [open, facing, t])

  const capture = () => {
    const v = video.current
    if (!v || !v.videoWidth) return
    onCapture(canvasToPrepared(drawScaled(v, v.videoWidth, v.videoHeight, maxDim)))
    onClose()
  }

  return (
    <Modal open={open} onCancel={onClose} title={t('wizard.docs.takePhoto')} footer={null} destroyOnHidden width={560}>
      {error ? <Alert type="error" showIcon title={error} /> : (
        <Space direction="vertical" style={{ width: '100%' }} size="middle">
          <video ref={video} playsInline muted style={{ width: '100%', borderRadius: 8, background: '#000', aspectRatio: '4 / 3' }} />
          <Button type="primary" size="large" block icon={<CameraOutlined />} onClick={capture}>{t('wizard.docs.capture')}</Button>
        </Space>
      )}
    </Modal>
  )
}

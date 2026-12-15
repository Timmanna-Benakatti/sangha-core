import { Alert, Button, Modal, Space } from 'antd'
import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { canvasToPrepared, drawScaled, loadImage, type PreparedImage } from '../lib/image'

/**
 * Lets the clerk cover the first 8 Aadhaar digits by dragging a box over them.
 * Aadhaar rules do not allow keeping a readable full Aadhaar number.
 */
export function MaskTool({ source, onDone, onCancel }: {
  source: PreparedImage | null; onDone: (img: PreparedImage) => void; onCancel: () => void
}) {
  const { t } = useTranslation()
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const [boxes, setBoxes] = useState<{ x: number; y: number; w: number; h: number }[]>([])
  const [drag, setDrag] = useState<{ x: number; y: number; w: number; h: number } | null>(null)
  const base = useRef<HTMLCanvasElement | null>(null)

  const redraw = (list: typeof boxes, live?: typeof drag) => {
    const c = canvasRef.current
    const b = base.current
    if (!c || !b) return
    c.width = b.width
    c.height = b.height
    const ctx = c.getContext('2d')!
    ctx.drawImage(b, 0, 0)
    ctx.fillStyle = '#000'
    for (const r of list) ctx.fillRect(r.x, r.y, r.w, r.h)
    if (live) {
      ctx.fillStyle = 'rgba(0,0,0,0.6)'
      ctx.fillRect(live.x, live.y, live.w, live.h)
    }
  }

  useEffect(() => {
    if (!source) return
    setBoxes([])
    void loadImage(source.dataUrl).then(img => {
      base.current = drawScaled(img, img.naturalWidth, img.naturalHeight, 1600)
      redraw([])
    })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [source])

  const point = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const c = canvasRef.current!
    const rect = c.getBoundingClientRect()
    return { x: (e.clientX - rect.left) * (c.width / rect.width), y: (e.clientY - rect.top) * (c.height / rect.height) }
  }

  const normal = (r: { x: number; y: number; w: number; h: number }) => ({
    x: Math.min(r.x, r.x + r.w), y: Math.min(r.y, r.y + r.h), w: Math.abs(r.w), h: Math.abs(r.h),
  })

  return (
    <Modal open={!!source} onCancel={onCancel} title={t('wizard.docs.maskTitle')} width={760} destroyOnHidden
      footer={
        <Space>
          <Button onClick={() => { setBoxes([]); redraw([]) }}>{t('wizard.docs.maskUndo')}</Button>
          <Button type="primary" disabled={boxes.length === 0}
            onClick={() => canvasRef.current && onDone(canvasToPrepared(canvasRef.current))}>
            {t('wizard.docs.maskDone')}
          </Button>
        </Space>
      }>
      <Alert type="info" showIcon title={t('wizard.docs.maskHelp')} style={{ marginBottom: 12 }} />
      <canvas
        ref={canvasRef}
        style={{ width: '100%', touchAction: 'none', cursor: 'crosshair', borderRadius: 6, border: '1px solid #D7DDD6' }}
        onPointerDown={e => { const p = point(e); e.currentTarget.setPointerCapture(e.pointerId); setDrag({ x: p.x, y: p.y, w: 0, h: 0 }) }}
        onPointerMove={e => {
          if (!drag) return
          const p = point(e)
          const next = { ...drag, w: p.x - drag.x, h: p.y - drag.y }
          setDrag(next)
          redraw(boxes, normal(next))
        }}
        onPointerUp={() => {
          if (!drag) return
          const r = normal(drag)
          setDrag(null)
          if (r.w > 8 && r.h > 8) { const list = [...boxes, r]; setBoxes(list); redraw(list) } else redraw(boxes)
        }}
      />
    </Modal>
  )
}

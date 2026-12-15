// Shrinks photos and scans in the browser before upload, so a 5 MB phone photo
// becomes a ~100-300 KB JPEG and the clerk never sees a "file too large" error.

export interface PreparedImage {
  base64: string        // without the data: prefix
  contentType: 'image/jpeg'
  dataUrl: string       // for previews
  bytes: number
}

const MAX_BYTES = 1_000_000

export async function loadImage(src: Blob | string): Promise<HTMLImageElement> {
  const url = typeof src === 'string' ? src : URL.createObjectURL(src)
  try {
    const img = new Image()
    img.decoding = 'async'
    img.src = url
    await img.decode()
    return img
  } finally {
    if (typeof src !== 'string') setTimeout(() => URL.revokeObjectURL(url), 1000)
  }
}

/** Draws any image source onto a canvas no larger than maxDim and returns a JPEG under 1 MB. */
export function canvasToPrepared(canvas: HTMLCanvasElement): PreparedImage {
  let quality = 0.85
  let dataUrl = canvas.toDataURL('image/jpeg', quality)
  while (dataUrl.length * 0.75 > MAX_BYTES && quality > 0.4) {
    quality -= 0.1
    dataUrl = canvas.toDataURL('image/jpeg', quality)
  }
  const base64 = dataUrl.slice(dataUrl.indexOf(',') + 1)
  return { base64, contentType: 'image/jpeg', dataUrl, bytes: Math.round(base64.length * 0.75) }
}

export function drawScaled(source: CanvasImageSource, width: number, height: number, maxDim: number): HTMLCanvasElement {
  const scale = Math.min(1, maxDim / Math.max(width, height))
  const canvas = document.createElement('canvas')
  canvas.width = Math.round(width * scale)
  canvas.height = Math.round(height * scale)
  const ctx = canvas.getContext('2d')!
  ctx.fillStyle = '#fff' // transparent PNGs (signatures) get a white background, not black
  ctx.fillRect(0, 0, canvas.width, canvas.height)
  ctx.drawImage(source, 0, 0, canvas.width, canvas.height)
  return canvas
}

export async function prepareImage(file: Blob, maxDim: number): Promise<PreparedImage> {
  if (!/^image\/(jpeg|png|webp|heic|heif)$/.test(file.type) && file.type !== '') {
    throw new Error('NOT_IMAGE')
  }
  const img = await loadImage(file)
  return canvasToPrepared(drawScaled(img, img.naturalWidth, img.naturalHeight, maxDim))
}

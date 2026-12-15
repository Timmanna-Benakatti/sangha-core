import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App } from 'antd'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import { DocumentSlot, type SlotValue } from '../../components/DocumentSlot'
import { useErrorText } from '../../i18n'
import { DOC_KINDS, type DocKind, useDocUrl } from './shared'

const LABEL: Record<DocKind, string> = {
  PHOTO: 'wizard.docs.photo', SIGNATURE: 'wizard.docs.signature', AADHAAR: 'wizard.docs.aadhaar',
  PAN: 'wizard.docs.pan', VOTER: 'wizard.docs.voter', DL: 'wizard.docs.dl',
}

export function DocumentsTab({ m }: { m: MemberDetail }) {
  const { t } = useTranslation()
  const { can } = useSession()
  const editable = can('member.edit')
  return (
    <>
      {!editable && <Alert type="info" showIcon title={t('member.docs.readOnly')} style={{ marginBottom: 16 }} />}
      <div className="doc-grid">
        {DOC_KINDS.map(kind => <SavedDocument key={kind} m={m} kind={kind} label={t(LABEL[kind])} editable={editable} />)}
      </div>
    </>
  )
}

function SavedDocument({ m, kind, label, editable }: { m: MemberDetail; kind: DocKind; label: string; editable: boolean }) {
  const { t } = useTranslation()
  const { message } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const has = m.documents.includes(kind)
  const saved = useDocUrl(m.id, kind, has)
  const [fresh, setFresh] = useState<SlotValue | null>(null)

  const save = useMutation({
    mutationFn: (img: SlotValue) => api<void>(`/members/${m.id}/documents`, {
      method: 'PUT',
      body: { kind, contentType: img.contentType, base64: img.base64, aadhaarMasked: !!img.masked },
    }),
    onSuccess: async (_, img) => {
      setFresh(img)
      message.success(t('member.docs.saved'))
      await qc.invalidateQueries({ queryKey: ['member', String(m.id)] })
      await qc.invalidateQueries({ queryKey: ['member-doc', String(m.id), kind] })
      await qc.invalidateQueries({ queryKey: ['activity', String(m.id)] })
    },
    onError: e => message.error(errorText(e)),
  })

  const shown: SlotValue | null = fresh ?? (saved.data ? { dataUrl: saved.data, base64: '', contentType: 'image/jpeg', bytes: 0, masked: kind === 'AADHAAR' } : null)

  return (
    <DocumentSlot
      label={label}
      value={shown}
      onChange={img => { if (img) save.mutate(img) }}
      mask={kind === 'AADHAAR'}
      facing={kind === 'PHOTO' ? 'user' : 'environment'}
      maxDim={kind === 'PHOTO' || kind === 'SIGNATURE' ? 800 : 1200}
      readOnly={!editable}
      removable={false}
      busy={save.isPending}
    />
  )
}

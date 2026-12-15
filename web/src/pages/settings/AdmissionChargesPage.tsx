import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, Input, Skeleton, Switch, Table, Tag } from 'antd'
import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import { useAdmissionCharges } from '../../api/queries'
import type { AdmissionCharge } from '../../api/types'
import { useSession } from '../../auth/session'
import { useErrorText, useLocalName } from '../../i18n'
import { fromPaise, toPaise } from '../../lib/money'
import { SettingsNav } from './SettingsNav'

type Draft = { amount: string; isActive: boolean; defaultOn: boolean }

/** Settings › Admission charges: the sangha decides what a new member pays besides shares. */
export default function AdmissionChargesPage() {
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const { can } = useSession()
  const qc = useQueryClient()
  const charges = useAdmissionCharges()
  const editable = can('settings.edit')
  const [drafts, setDrafts] = useState<Record<string, Draft>>({})

  useEffect(() => {
    if (charges.data) setDrafts(Object.fromEntries(charges.data.map(c => [c.code, { amount: c.amount, isActive: c.isActive, defaultOn: c.defaultOn }])))
  }, [charges.data])

  const save = useMutation({
    mutationFn: (c: AdmissionCharge) => {
      const d = drafts[c.code]
      return api<AdmissionCharge>(`/settings/admission-charges/${c.code}`, {
        method: 'PUT', body: { amount: fromPaise(toPaise(d.amount) ?? 0), isActive: d.isActive, defaultOn: d.defaultOn },
      })
    },
    onSuccess: async () => { message.success(t('charges.saved')); await qc.invalidateQueries({ queryKey: ['admission-charges'] }) },
    onError: e => message.error(errorText(e)),
  })

  const changed = (c: AdmissionCharge) => {
    const d = drafts[c.code]
    return d && (toPaise(d.amount) !== toPaise(c.amount) || d.isActive !== c.isActive || d.defaultOn !== c.defaultOn)
  }
  const set = (code: string, patch: Partial<Draft>) => setDrafts(p => ({ ...p, [code]: { ...p[code], ...patch } }))

  return (
    <div className="page">
      <h1 className="page-title">{t('nav.settings')}</h1>
      <SettingsNav />
      <p className="muted" style={{ maxWidth: '72ch' }}>{t('charges.settingsIntro')}</p>
      {charges.isError && <Alert type="error" showIcon title={errorText(charges.error)} />}
      {charges.isLoading ? <Skeleton active /> : (
        <Card>
          <Table<AdmissionCharge>
            rowKey="code" pagination={false} dataSource={charges.data} scroll={{ x: 720 }}
            columns={[
              {
                title: '', render: (_, c) => <><strong>{name(c.nameEn, c.nameKn)}</strong>
                  {c.mandatory && <div><Tag color="green">{t('charges.mandatory')}</Tag></div>}</>,
              },
              { title: t('charges.ledger'), dataIndex: 'glCode', render: v => <span className="num muted">{v}</span>, width: 100 },
              {
                title: t('charges.amount'), width: 160,
                render: (_, c) => <Input prefix="₹" inputMode="decimal" className="num" disabled={!editable} value={drafts[c.code]?.amount}
                  status={drafts[c.code] && toPaise(drafts[c.code].amount) === null ? 'error' : undefined}
                  onChange={e => set(c.code, { amount: e.target.value })} />,
              },
              {
                title: t('charges.inUse'), width: 110,
                render: (_, c) => <Switch checked={drafts[c.code]?.isActive} disabled={!editable || c.mandatory} onChange={v => set(c.code, { isActive: v })} />,
              },
              {
                title: t('charges.tickByDefault'), width: 140,
                render: (_, c) => <Switch checked={c.mandatory || drafts[c.code]?.defaultOn} disabled={!editable || c.mandatory || !drafts[c.code]?.isActive}
                  onChange={v => set(c.code, { defaultOn: v })} />,
              },
              {
                title: '', width: 100,
                render: (_, c) => editable && <Button type="primary" disabled={!changed(c)} loading={save.isPending && save.variables?.code === c.code}
                  onClick={() => save.mutate(c)}>{t('common.save')}</Button>,
              },
            ]}
          />
        </Card>
      )}
    </div>
  )
}

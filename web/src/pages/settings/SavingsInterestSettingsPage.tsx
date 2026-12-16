import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Alert, App, Button, Card, InputNumber, Radio, Skeleton, Switch, Table } from 'antd'
import dayjs from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { api } from '../../api/client'
import type { InterestFrequency, SavingsInterestSettings } from '../../api/types'
import { useErrorText } from '../../i18n'
import { formatMoney } from '../../lib/money'
import { SettingsNav } from './SettingsNav'

const FREQS: InterestFrequency[] = ['MONTHLY', 'QUARTERLY', 'HALF_YEARLY', 'YEARLY']

/** Settings › Savings interest: the rate, how often it is credited, and the lowest-balance window. */
export default function SavingsInterestSettingsPage() {
  const { t } = useTranslation()
  const errorText = useErrorText()
  const { message } = App.useApp()
  const qc = useQueryClient()
  const q = useQuery({ queryKey: ['sb-interest-settings'], queryFn: () => api<SavingsInterestSettings>('/savings/interest/settings') })
  const [edit, setEdit] = useState<{ frequency: InterestFrequency; fromDay: number; roundRupee: boolean; rate: number; seniorExtra: number } | null>(null)
  const s = q.data
  const v = edit ?? (s ? { frequency: s.frequency, fromDay: s.fromDay, roundRupee: s.roundRupee, rate: Number(s.rate), seniorExtra: Number(s.seniorExtra) } : null)
  const save = useMutation({
    mutationFn: () => api<SavingsInterestSettings>('/savings/interest/settings', { method: 'PUT', body: v }),
    onSuccess: () => { message.success(t('sbi.s.saved')); setEdit(null); void qc.invalidateQueries({ queryKey: ['sb-interest-settings'] }); void qc.invalidateQueries({ queryKey: ['sb-interest'] }) },
    onError: e => message.error(errorText(e)),
  })
  const set = (patch: Partial<NonNullable<typeof v>>) => setEdit({ ...v!, ...patch })
  const rateChanged = !!s && !!v && (v.rate !== Number(s.rate) || v.seniorExtra !== Number(s.seniorExtra))
  // A worked example with the figures on screen
  const example = v ? (10000 * (v.rate / 100) / 12) : 0

  return (
    <div className="page page-wide">
      <SettingsNav />
      <h1 className="page-title">{t('sbi.s.title')}</h1>
      {q.isLoading || !v ? <Skeleton active /> : (
        <div className="sbi-settings">
          <Card>
            <div className="field-heading">{t('sbi.s.frequency')}</div>
            <Radio.Group value={v.frequency} onChange={e => set({ frequency: e.target.value })} optionType="button" buttonStyle="solid"
              options={FREQS.map(f => ({ value: f, label: t(`sbi.freq.${f}`) }))} />
            <p className="muted small">{t(`sbi.freqHint.${v.frequency}`)}</p>

            <div className="form-row three" style={{ marginTop: 16 }}>
              <label className="field"><span>{t('sbi.s.rate')}</span>
                <InputNumber min={0} max={19.99} step={0.25} precision={2} suffix="%" value={v.rate} onChange={x => set({ rate: x ?? 0 })} /></label>
              <label className="field"><span>{t('sbi.s.senior')}</span>
                <InputNumber min={0} max={5} step={0.25} precision={2} suffix="%" value={v.seniorExtra} onChange={x => set({ seniorExtra: x ?? 0 })} /></label>
              <label className="field"><span>{t('sbi.s.fromDay')}</span>
                <InputNumber min={1} max={28} precision={0} value={v.fromDay} onChange={x => set({ fromDay: x ?? 10 })} /></label>
            </div>
            <label className="sbi-switch"><Switch checked={v.roundRupee} onChange={x => set({ roundRupee: x })} /> {t('sbi.s.round')}</label>
            <Alert type="info" showIcon style={{ marginTop: 16 }} title={t('sbi.s.howTitle')}
              description={t('sbi.s.how', { day: v.fromDay, rate: v.rate.toFixed(2), example: formatMoney(example.toFixed(2)) })} />
            {rateChanged && <Alert type="warning" showIcon style={{ marginTop: 8 }} title={t('sbi.s.rateFrom')} />}
            <Button type="primary" style={{ marginTop: 16 }} disabled={!edit} loading={save.isPending} onClick={() => save.mutate()}>{t('common.save')}</Button>
          </Card>
          <Card title={t('sbi.s.history')} styles={{ body: { padding: 0 } }}>
            <Table rowKey="effectiveFrom" size="small" pagination={false} dataSource={s?.rateHistory ?? []}
              columns={[
                { title: t('sbi.s.from'), dataIndex: 'effectiveFrom', render: d => <span className="num">{dayjs(d).format('DD-MM-YYYY')}</span> },
                { title: t('sbi.s.rate'), dataIndex: 'rate', align: 'right', render: r => <span className="num">{Number(r).toFixed(2)}%</span> },
                { title: t('sbi.s.senior'), dataIndex: 'seniorExtra', align: 'right', render: r => <span className="num">+{Number(r).toFixed(2)}%</span> },
                { title: t('sbi.s.by'), dataIndex: 'approvedBy', render: x => x ?? '—' },
              ]} />
          </Card>
        </div>
      )}
    </div>
  )
}

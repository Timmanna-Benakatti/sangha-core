import { CheckSquareOutlined, SwapOutlined, UserAddOutlined } from '@ant-design/icons'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { App, Button, Card, Col, DatePicker, Row, Space, Typography } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { api } from '../api/client'
import { useApprovals, useBranchSession, useDrawer } from '../api/queries'
import type { BusinessDay } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText } from '../i18n'

function DayControl() {
  const { t } = useTranslation()
  const { message, modal } = App.useApp()
  const errorText = useErrorText()
  const qc = useQueryClient()
  const { data } = useBranchSession()
  const day = data?.day
  const nextDate = day ? dayjs(day.businessDate).add(day.state === 'OPEN' ? 0 : 1, 'day') : dayjs()
  const [date, setDate] = useState<Dayjs>(nextDate)

  const refresh = () => qc.invalidateQueries()
  const open = useMutation({
    mutationFn: () => api<BusinessDay>('/day/open', { body: { businessDate: date.format('YYYY-MM-DD') } }),
    onSuccess: d => { message.success(t('day.opened', { date: d.businessDate })); void refresh() },
    onError: e => message.error(errorText(e)),
  })
  const close = useMutation({
    mutationFn: () => api<BusinessDay>('/day/close', { method: 'POST' }),
    onSuccess: d => { message.success(t('day.closedMsg', { date: d.businessDate })); void refresh() },
    onError: e => message.error(errorText(e)),
  })

  if (day?.state === 'OPEN') {
    return (
      <Button danger onClick={() => modal.confirm({
        title: t('day.closeDay'),
        content: t('day.closeConfirm', { date: dayjs(day.businessDate).format('DD MMM YYYY') }),
        okText: t('day.closeDay'), okButtonProps: { danger: true }, cancelText: t('common.cancel'),
        onOk: () => close.mutateAsync(),
      })} loading={close.isPending}>{t('day.closeDay')}</Button>
    )
  }
  return (
    <Space>
      <DatePicker value={date} onChange={d => d && setDate(d)} format="DD MMM YYYY" allowClear={false} aria-label={t('day.date')} />
      <Button type="primary" onClick={() => open.mutate()} loading={open.isPending}>{t('day.openDay')}</Button>
    </Space>
  )
}

export default function Today() {
  const { t } = useTranslation()
  const nav = useNavigate()
  const { auth, can } = useSession()
  const session = useBranchSession()
  const drawer = useDrawer(can('txn.post'))
  const approvals = useApprovals()
  const dayOpen = session.data?.day?.state === 'OPEN'

  return (
    <div className="page">
      <h1 className="page-title">{t('today.greeting', { name: auth?.user.fullName })}</h1>

      <Card style={{ marginBottom: 20 }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 16, flexWrap: 'wrap' }}>
          <div>
            <div className="stat-label">{t('day.date')}</div>
            <div className="stat-value num">
              {session.data?.day ? dayjs(session.data.day.businessDate).format('DD MMM YYYY') : '—'}
            </div>
            {!dayOpen && <Typography.Text type="warning">{t('day.notOpenHint')}</Typography.Text>}
          </div>
          {(can('day.open') || can('day.close')) && <DayControl />}
        </div>
      </Card>

      <Row gutter={[20, 20]}>
        {can('txn.post') && (
          <Col xs={24} md={12}>
            <Card>
              <div className="stat-label">{t('today.drawer')}</div>
              <div className="stat-value">{drawer.data ? <Money value={drawer.data.balance} /> : '—'}</div>
              {drawer.isError && <Typography.Text type="secondary">{t('today.noDrawer')}</Typography.Text>}
              {drawer.data && <Typography.Text type="secondary" className="num">{drawer.data.accountNo}</Typography.Text>}
            </Card>
          </Col>
        )}
        {can('txn.post') && (
          <Col xs={24} md={12}>
            <Card hoverable onClick={() => nav('/approvals')}>
              <div className="stat-label">{t('today.pending')}</div>
              <div className="stat-value num">{approvals.data?.length ?? 0}</div>
            </Card>
          </Col>
        )}
      </Row>

      <Typography.Title level={4} style={{ marginTop: 28 }}>{t('today.quick')}</Typography.Title>
      <Space wrap size="middle">
        {can('txn.post') && <Button size="large" icon={<SwapOutlined />} onClick={() => nav('/counter')} disabled={!dayOpen}>{t('nav.counter')}</Button>}
        {can('member.create') && <Button size="large" icon={<UserAddOutlined />} onClick={() => nav('/members/new')} disabled={!dayOpen}>{t('nav.admit')}</Button>}
        {can('txn.approve') && <Button size="large" icon={<CheckSquareOutlined />} onClick={() => nav('/approvals')}>{t('nav.approvals')}</Button>}
      </Space>
    </div>
  )
}

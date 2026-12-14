import { ArrowLeftOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Button, Card, Col, Descriptions, Row, Skeleton, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api } from '../api/client'
import type { Account, MemberDetail as Detail } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'

export default function MemberDetail() {
  const { id } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<Detail>(`/members/${id}`) })

  if (member.isLoading) return <div className="page"><Skeleton active /></div>
  if (member.isError) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>
  const m = member.data!

  return (
    <div className="page">
      <Button type="link" icon={<ArrowLeftOutlined />} onClick={() => nav(-1)} style={{ paddingLeft: 0 }}>{t('common.back')}</Button>
      <h1 className="page-title">
        {name(m.nameEn, m.nameKn)} <span className="muted num" style={{ fontSize: 18, fontWeight: 400 }}>{m.memberNo}</span>
      </h1>
      <Row gutter={[20, 20]}>
        <Col xs={24} lg={10}>
          <Card>
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t('members.name')}>{m.nameEn}{m.nameKn ? ` / ${m.nameKn}` : ''}</Descriptions.Item>
              <Descriptions.Item label={t('members.fatherOrSpouse')}>{m.fatherOrSpouse ?? '—'}</Descriptions.Item>
              <Descriptions.Item label={t('members.phone')}><span className="num">{m.phone ?? '—'}</span></Descriptions.Item>
              <Descriptions.Item label={t('members.aadhaar')}><span className="num">{m.aadhaarLast4 ? `XXXX XXXX ${m.aadhaarLast4}` : '—'}</span></Descriptions.Item>
              <Descriptions.Item label={t('members.joined')}>{dayjs(m.joinedOn).format('DD MMM YYYY')}</Descriptions.Item>
              <Descriptions.Item label={t('members.homeBranch')}>{m.homeBranchCode}</Descriptions.Item>
              <Descriptions.Item label={t('common.status')}><Tag color={m.status === 'ACTIVE' ? 'green' : 'default'}>{m.status}</Tag></Descriptions.Item>
            </Descriptions>
          </Card>
        </Col>
        <Col xs={24} lg={14}>
          <Card title={t('members.accounts')}>
            <Table<Account>
              rowKey="accountNo"
              pagination={false}
              dataSource={m.accounts}
              columns={[
                { title: t('counter.find'), dataIndex: 'accountNo', render: v => <span className="num">{v}</span> },
                { title: '', render: (_, a) => name(a.productNameEn, a.productNameKn) },
                { title: t('common.balance'), dataIndex: 'balance', align: 'right', render: v => <strong><Money value={v} /></strong> },
                {
                  title: '', align: 'right', render: (_, a) => a.productKind === 'SAVINGS' && can('txn.post')
                    ? <Button size="small" onClick={() => nav(`/counter?account=${a.accountNo}`)}>{t('nav.counter')}</Button>
                    : null,
                },
              ]}
            />
          </Card>
        </Col>
      </Row>
    </div>
  )
}

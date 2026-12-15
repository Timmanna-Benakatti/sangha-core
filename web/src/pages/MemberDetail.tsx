import { ArrowLeftOutlined, UserOutlined } from '@ant-design/icons'
import { useQuery } from '@tanstack/react-query'
import { Alert, Avatar, Button, Card, Col, Descriptions, Empty, Image, Progress, Row, Skeleton, Space, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { api, apiBlobUrl } from '../api/client'
import type { Account, AddressDto, MemberDetail as Detail } from '../api/types'
import { useSession } from '../auth/session'
import { Money } from '../components/Money'
import { useErrorText, useLocalName } from '../i18n'

function useDocUrl(memberId: string | undefined, kind: string, enabled: boolean) {
  return useQuery({
    queryKey: ['member-doc', memberId, kind],
    queryFn: () => apiBlobUrl(`/members/${memberId}/documents/${kind}`),
    enabled: enabled && !!memberId,
    staleTime: Infinity,
  })
}

const addressText = (a?: AddressDto) => a ? [a.line, a.villageCity, a.taluk, a.district, a.pin].filter(Boolean).join(', ') : ''

export default function MemberDetail() {
  const { id } = useParams()
  const { t } = useTranslation()
  const name = useLocalName()
  const errorText = useErrorText()
  const nav = useNavigate()
  const { can } = useSession()
  const member = useQuery({ queryKey: ['member', id], queryFn: () => api<Detail>(`/members/${id}`) })
  const m = member.data
  const photo = useDocUrl(id, 'PHOTO', !!m?.documents.includes('PHOTO'))

  if (member.isLoading) return <div className="page"><Skeleton active /></div>
  if (member.isError || !m) return <div className="page"><Alert type="error" showIcon title={errorText(member.error)} /></div>

  const current = m.addresses.find(a => a.kind === 'CURRENT')
  const permanent = m.addresses.find(a => a.kind === 'PERMANENT')
  const nominees = m.family.filter(f => f.isNominee)

  return (
    <div className="page">
      <Button type="link" icon={<ArrowLeftOutlined />} onClick={() => nav(-1)} style={{ paddingLeft: 0 }}>{t('common.back')}</Button>
      <div style={{ display: 'flex', alignItems: 'center', gap: 18, marginBottom: 20, flexWrap: 'wrap' }}>
        {photo.data
          ? <Image src={photo.data} width={72} height={72} style={{ objectFit: 'cover', borderRadius: 10 }} alt={m.nameEn} />
          : <Avatar size={72} shape="square" icon={<UserOutlined />} />}
        <div style={{ flex: 1, minWidth: 220 }}>
          <h1 className="page-title" style={{ margin: 0 }}>{name(m.nameEn, m.nameKn)}</h1>
          <span className="muted num" style={{ fontSize: 16 }}>{m.memberNo}</span>{' '}
          <Tag color={m.status === 'ACTIVE' ? 'green' : 'default'}>{m.status}</Tag>
        </div>
        <div style={{ width: 200 }}>
          <div className="stat-label">{t('members.profile')}</div>
          <Progress percent={m.profilePercent} size="small" strokeColor="#1E5B4F" />
        </div>
      </div>

      <Row gutter={[20, 20]}>
        <Col xs={24} lg={10}>
          <Card>
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t('members.name')}>{m.nameEn}{m.nameKn ? ` / ${m.nameKn}` : ''}</Descriptions.Item>
              <Descriptions.Item label={t('members.fatherOrSpouse')}>{m.fatherOrSpouse ?? '—'}</Descriptions.Item>
              {m.motherName && <Descriptions.Item label={t('wizard.member.motherName')}>{m.motherName}</Descriptions.Item>}
              <Descriptions.Item label={t('wizard.member.dob')}>{m.dateOfBirth ? dayjs(m.dateOfBirth).format('DD MMM YYYY') : '—'}</Descriptions.Item>
              <Descriptions.Item label={t('members.phone')}><span className="num">{m.phone ?? '—'}</span></Descriptions.Item>
              {m.occupation && <Descriptions.Item label={t('wizard.member.occupation')}>{m.occupation}</Descriptions.Item>}
              <Descriptions.Item label={t('wizard.address.current')}>{addressText(current) || '—'}</Descriptions.Item>
              {permanent && !permanent.sameAsCurrent && <Descriptions.Item label={t('wizard.address.permanent')}>{addressText(permanent)}</Descriptions.Item>}
              <Descriptions.Item label={t('members.aadhaar')}><span className="num">{m.aadhaarLast4 ? `XXXX XXXX ${m.aadhaarLast4}` : '—'}</span></Descriptions.Item>
              {m.pan && <Descriptions.Item label={t('wizard.docs.panNo')}><span className="num">{m.pan}</span></Descriptions.Item>}
              <Descriptions.Item label={t('members.joined')}>{dayjs(m.joinedOn).format('DD MMM YYYY')}</Descriptions.Item>
              <Descriptions.Item label={t('members.homeBranch')}>{m.homeBranchCode}</Descriptions.Item>
              {m.oldAccountNo && <Descriptions.Item label={t('wizard.money.oldAccount')}><span className="num">{m.oldAccountNo}</span></Descriptions.Item>}
            </Descriptions>
          </Card>
        </Col>
        <Col xs={24} lg={14}>
          <Space direction="vertical" size={20} style={{ width: '100%' }}>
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
            <Card title={t('wizard.steps.family')}>
              {m.family.length ? (
                <Table rowKey="seq" size="small" pagination={false} dataSource={m.family}
                  columns={[
                    { title: t('wizard.family.name'), dataIndex: 'name' },
                    { title: t('wizard.family.relation'), dataIndex: 'relationship' },
                    { title: t('wizard.family.age'), dataIndex: 'age', render: v => v ?? '—' },
                    { title: t('wizard.family.nominee'), render: (_, f) => f.isNominee ? <Tag color="green">{Number(f.nomineePercent)}%</Tag> : null },
                  ]} />
              ) : <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} />}
              {nominees.length === 0 && <Alert type="warning" showIcon title={t('wizard.family.noNominee')} style={{ marginTop: 12 }} />}
            </Card>
            {m.bank && (
              <Card title={t('wizard.refs.bank')}>
                <Descriptions column={1} size="small">
                  <Descriptions.Item label={t('wizard.refs.bankName')}>{m.bank.bankName}</Descriptions.Item>
                  <Descriptions.Item label={t('wizard.refs.holder')}>{m.bank.holderName}</Descriptions.Item>
                  <Descriptions.Item label={t('wizard.refs.account')}><span className="num">{m.bank.accountNoMasked}</span></Descriptions.Item>
                  <Descriptions.Item label={t('wizard.refs.ifsc')}><span className="num">{m.bank.ifsc}</span></Descriptions.Item>
                </Descriptions>
              </Card>
            )}
          </Space>
        </Col>
      </Row>
    </div>
  )
}

import { EditOutlined } from '@ant-design/icons'
import { Alert, Button, Card, Col, Descriptions, Row, Table, Tag } from 'antd'
import dayjs from 'dayjs'
import { useTranslation } from 'react-i18next'
import type { MemberDetail } from '../../api/types'
import { useSession } from '../../auth/session'
import type { Section } from './EditSection'
import { addressText } from './shared'

/** Everything recorded at admission, as a readable card rather than empty form boxes. */
export function ProfileTab({ m, onEdit }: { m: MemberDetail; onEdit: (s: Section) => void }) {
  const { t } = useTranslation()
  const { can } = useSession()
  const editable = can('member.edit') && m.status !== 'CLOSED'
  const edit = (s: Section, label = t('member.edit.edit')) => editable
    ? <Button size="small" icon={<EditOutlined />} onClick={() => onEdit(s)}>{label}</Button>
    : null
  const current = m.addresses.find(a => a.kind === 'CURRENT')
  const permanent = m.addresses.find(a => a.kind === 'PERMANENT')
  const nominees = m.family.filter(f => f.isNominee)
  const dash = (v: string | number | null | undefined) => (v === null || v === undefined || v === '' ? <span className="muted">—</span> : v)
  const gender = m.gender === 'M' ? t('admit.male') : m.gender === 'F' ? t('admit.female') : m.gender === 'O' ? t('admit.other') : null

  return (
    <Row gutter={[16, 16]}>
      <Col xs={24} xl={12}>
        <Card title={t('member.profile.personal')} size="small" extra={edit('personal')}>
          <Descriptions column={1} size="small">
            <Descriptions.Item label={t('members.name')}>{m.nameEn}{m.nameKn ? ` / ${m.nameKn}` : ''}</Descriptions.Item>
            <Descriptions.Item label={t('members.fatherOrSpouse')}>{dash(m.fatherOrSpouse)}</Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.motherName')}>{dash(m.motherName)}</Descriptions.Item>
            <Descriptions.Item label={t('admit.gender')}>{dash(gender)}</Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.dob')}>
              {m.dateOfBirth ? `${dayjs(m.dateOfBirth).format('DD MMM YYYY')} (${dayjs().diff(m.dateOfBirth, 'year')})` : dash(null)}
            </Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.marital')}>{dash(m.maritalStatus ? t(`wizard.member.${m.maritalStatus.toLowerCase()}`, { defaultValue: m.maritalStatus }) : null)}</Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.occupation')}>{dash(m.occupation)}</Descriptions.Item>
            <Descriptions.Item label={t('members.phone')}><span className="num">{dash(m.phone)}</span></Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.whatsapp')}><span className="num">{dash(m.whatsapp)}</span></Descriptions.Item>
            <Descriptions.Item label={t('wizard.member.email')}>{dash(m.email)}</Descriptions.Item>
            <Descriptions.Item label={t('members.aadhaar')}><span className="num">{m.aadhaarLast4 ? `XXXX XXXX ${m.aadhaarLast4}` : dash(null)}</span></Descriptions.Item>
            <Descriptions.Item label={t('wizard.docs.panNo')}><span className="num">{dash(m.pan)}</span></Descriptions.Item>
            <Descriptions.Item label={t('wizard.docs.voterNo')}><span className="num">{dash(m.voterId)}</span></Descriptions.Item>
            <Descriptions.Item label={t('member.profile.referredBy')}><span className="num">{dash(m.referrerMemberNo)}</span>{m.referrerName ? ` ${m.referrerName}` : ''}</Descriptions.Item>
            <Descriptions.Item label={t('wizard.money.oldAccount')}><span className="num">{dash(m.oldAccountNo)}</span></Descriptions.Item>
          </Descriptions>
        </Card>
      </Col>
      <Col xs={24} xl={12}>
        <Card title={t('member.profile.address')} size="small" extra={edit('addresses')}>
          <Descriptions column={1} size="small">
            <Descriptions.Item label={t('wizard.address.current')}>{dash(addressText(current))}</Descriptions.Item>
            <Descriptions.Item label={t('wizard.address.permanent')}>
              {permanent?.sameAsCurrent ? t('member.profile.sameAsCurrent') : dash(addressText(permanent))}
            </Descriptions.Item>
          </Descriptions>
        </Card>
      </Col>
      <Col xs={24}>
        <Card title={t('member.profile.family')} size="small" extra={edit('family', m.family.length ? t('member.edit.edit') : t('member.edit.add'))}>
          {m.family.length ? (
            <Table rowKey="seq" size="small" pagination={false} dataSource={m.family} scroll={{ x: true }}
              columns={[
                { title: t('wizard.family.name'), dataIndex: 'name' },
                { title: t('wizard.family.relation'), dataIndex: 'relationship' },
                { title: t('wizard.family.age'), dataIndex: 'age', render: v => v ?? '—' },
                { title: t('members.phone'), dataIndex: 'phone', render: v => <span className="num">{v ?? '—'}</span> },
                { title: t('wizard.family.dependent'), render: (_, f) => f.isDependent ? t('common.yes') : '' },
                { title: t('wizard.family.nominee'), render: (_, f) => f.isNominee ? <Tag color="green">{Number(f.nomineePercent)}%</Tag> : null },
              ]} />
          ) : <span className="muted">{t('member.profile.none')}</span>}
          {nominees.length === 0 && <Alert type="warning" showIcon title={t('wizard.family.noNominee')} style={{ marginTop: 12 }} />}
        </Card>
      </Col>
      <Col xs={24} xl={12}>
        <Card title={t('wizard.refs.bank')} size="small" extra={edit('bank', m.bank ? t('member.edit.edit') : t('member.edit.add'))}>
          {m.bank ? (
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t('wizard.refs.bankName')}>{m.bank.bankName}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.refs.holder')}>{m.bank.holderName}</Descriptions.Item>
              <Descriptions.Item label={t('wizard.refs.account')}><span className="num">{m.bank.accountNoMasked}</span></Descriptions.Item>
              <Descriptions.Item label={t('wizard.refs.ifsc')}><span className="num">{m.bank.ifsc}</span></Descriptions.Item>
            </Descriptions>
          ) : <span className="muted">{t('member.profile.none')}</span>}
        </Card>
      </Col>
      <Col xs={24} xl={12}>
        <Card title={t('member.profile.references')} size="small" extra={edit('references', m.references.length ? t('member.edit.edit') : t('member.edit.add'))}>
          {m.references.length ? (
            <Table rowKey="seq" size="small" pagination={false} dataSource={m.references}
              columns={[
                { title: t('wizard.family.name'), dataIndex: 'name' },
                { title: t('wizard.family.relation'), dataIndex: 'relationship', render: v => v ?? '—' },
                { title: t('members.phone'), dataIndex: 'phone', render: v => <span className="num">{v ?? '—'}</span> },
                { title: t('members.memberNo'), dataIndex: 'linkedMemberNo', render: v => <span className="num">{v ?? ''}</span> },
              ]} />
          ) : <span className="muted">{t('member.profile.none')}</span>}
        </Card>
      </Col>
    </Row>
  )
}

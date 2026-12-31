import { accountStatusLabel, statusLabel, type AccountStatus, type TransactionStatus } from '../api'

const accountStatuses: string[] = ['Active', 'Frozen', 'Closed', 'Pending', 'Declined', 'Closing']

export default function Badge({ status }: { status: TransactionStatus | AccountStatus }) {
  const label = accountStatuses.includes(status) ? accountStatusLabel(status as AccountStatus) : statusLabel(status as TransactionStatus)
  return <span className={`badge ${status.toLowerCase()}`}>{label}</span>
}

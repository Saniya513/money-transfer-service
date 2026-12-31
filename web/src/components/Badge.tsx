import { statusLabel, type TransactionStatus } from '../api'

export default function Badge({ status }: { status: TransactionStatus | 'Active' | 'Frozen' | 'Closed' }) {
  const label = status === 'Active' || status === 'Frozen' || status === 'Closed' ? status : statusLabel(status)
  return <span className={`badge ${status.toLowerCase()}`}>{label}</span>
}

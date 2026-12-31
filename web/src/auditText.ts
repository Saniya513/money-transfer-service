// Turns stored audit rows into plain words for the admin screen. The stored data stays as it is.
import { money, ruleName, type AuditEntry } from './api'

export const actionLabel: Record<string, string> = {
  UserRegistered: 'Signed up',
  LoginSucceeded: 'Signed in',
  LoginFailed: 'Failed sign-in',
  AccountOpened: 'Account opened',
  AccountClosed: 'Account closed',
  AccountCloseRequested: 'Asked to close account',
  AccountCloseRejected: 'Close request rejected',
  AccountApproved: 'Account approved',
  AccountDeclined: 'Account declined',
  AccountFrozen: 'Account frozen',
  AccountUnfrozen: 'Account unfrozen',
  Deposit: 'Deposit',
  TransferCompleted: 'Transfer sent',
  TransferHeld: 'Transfer held',
  TransferRejected: 'Transfer refused',
  TransferApproved: 'Held transfer approved',
  TransferReversed: 'Held transfer rejected',
}

/** The action name for one row: a new account that still needed approval was requested, not opened. */
export function actionName(e: AuditEntry) {
  if (e.action === 'AccountOpened') {
    try { if (JSON.parse(e.details ?? '{}').status === 'Pending') return 'Account requested' } catch { /* show the plain label */ }
  }
  return actionLabel[e.action] ?? e.action
}

export const isBadAction = (action: string) =>
  ['LoginFailed', 'AccountDeclined', 'TransferRejected', 'TransferReversed', 'AccountFrozen', 'TransferHeld'].includes(action)

/** "::ffff:172.19.0.1" (an IPv4 address written the IPv6 way) becomes "172.19.0.1". */
export const cleanIp = (ip: string | null) => ip?.replace(/^::ffff:(\d+\.\d+\.\d+\.\d+)$/i, '$1') ?? null

interface Details {
  amount?: number; status?: string; from?: string; to?: string; reason?: string; accountNumber?: string; type?: string | number
  flags?: { code: string }[]
}

// Older rows store the account type as a number (0 = chequing, 1 = savings).
const accountType = (t: string | number | undefined) =>
  t === undefined ? '' : `${typeof t === 'number' ? (['chequing', 'savings'][t] ?? '') : String(t).toLowerCase()} `

export function describe(e: AuditEntry): string {
  try { return sentence(e) } catch { return e.details ?? '' }
}

function sentence(e: AuditEntry): string {
  let d: Details = {}
  try { d = e.details ? JSON.parse(e.details) : {} } catch { return e.details ?? '' }
  const amount = d.amount !== undefined ? money(d.amount) : ''
  const flags = d.flags?.length ? ` Flagged for: ${d.flags.map(f => ruleName(f.code).toLowerCase()).join(', ')}.` : ''
  switch (e.action) {
    case 'UserRegistered': return 'New customer profile.'
    case 'LoginSucceeded': return ''
    case 'LoginFailed': return 'Wrong email or password.'
    case 'AccountOpened': return d.status === 'Pending'
      ? `Requested a new ${accountType(d.type)}account ${d.accountNumber}. Waiting for approval.`
      : `Opened ${accountType(d.type)}account ${d.accountNumber}.`
    case 'AccountClosed': return `Closed account ${d.accountNumber}.`
    case 'AccountCloseRequested': return `Asked to close account ${d.accountNumber}. Waiting for an admin.`
    case 'AccountCloseRejected': return `Rejected the request to close ${d.accountNumber}. It's active again. Reason: ${d.reason}`
    case 'AccountApproved': return `Approved new account ${d.accountNumber}. It can be used now.`
    case 'AccountDeclined': return `Declined new account ${d.accountNumber}. Reason: ${d.reason}`
    case 'AccountFrozen': return `Froze account ${d.accountNumber}.`
    case 'AccountUnfrozen': return `Unfroze account ${d.accountNumber}.`
    case 'Deposit': return `Pretend deposit of ${amount} into ${d.accountNumber}.`
    case 'TransferCompleted': return `Sent ${amount} from ${d.from} to ${d.to}.`
    case 'TransferHeld': return `${amount} from ${d.from} to ${d.to} held for review.${flags}`
    case 'TransferRejected': return `Refused ${amount} from ${d.from} to ${d.to}. Reason: ${d.reason}`
    case 'TransferApproved': return `Approved held transfer of ${amount} to ${d.to}. The money was released.`
    case 'TransferReversed': return `Rejected held transfer of ${amount} from ${d.from} and refunded the sender. Reason: ${d.reason}`
    default: return e.details ?? `${e.entityType} ${e.entityId ?? ''}`
  }
}

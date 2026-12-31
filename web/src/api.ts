// A small typed wrapper around fetch for the Money Transfer API.

export type Role = 'Customer' | 'Admin'
export type AccountType = 'Chequing' | 'Savings'
export type AccountStatus = 'Active' | 'Frozen' | 'Closed' | 'Pending' | 'Declined' | 'Closing'
export type TransactionKind = 'Deposit' | 'Transfer'
export type TransactionStatus = 'Completed' | 'Rejected' | 'OnHold' | 'Reversed'

export interface User { id: string; email: string; fullName: string; role: Role }
export interface AuthResponse { token: string; expiresAt: string; user: User }
export interface Account {
  id: string; accountNumber: string; type: AccountType; currency: string
  balance: number; status: AccountStatus; createdAt: string; closedAt: string | null; reviewNote: string | null; reviewedAt: string | null
}
export interface FlagReason { code: string; message: string }
export interface Transaction {
  id: string; kind: TransactionKind; status: TransactionStatus; amount: number; currency: string
  fromAccountNumber: string | null; toAccountNumber: string; description: string | null
  flagReasons: FlagReason[]; statusReason: string | null; createdAt: string; reviewedAt: string | null
}
export interface HistoryItem {
  id: number; transactionId: string; kind: TransactionKind; status: TransactionStatus
  amount: number; balanceAfter: number; description: string; createdAt: string
}
export interface LedgerLine { amount: number; balanceAfter: number; description: string; createdAt: string }
export interface AccountTransaction {
  transactionId: string; kind: TransactionKind; status: TransactionStatus; incoming: boolean; amount: number; currency: string
  fromAccountNumber: string | null; toAccountNumber: string; description: string | null; statusReason: string | null
  reasons: FlagReason[]; createdAt: string; reviewedAt: string | null; entries: LedgerLine[]
}
export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number }
export interface AdminAccount {
  id: string; accountNumber: string; type: AccountType; balance: number; status: AccountStatus
  ownerEmail: string; ownerName: string; createdAt: string
}
export interface AdminTransfer {
  id: string; status: TransactionStatus; amount: number; currency: string
  fromAccountNumber: string; toAccountNumber: string; senderName: string; receiverName: string
  description: string | null; flagReasons: FlagReason[]; statusReason: string | null; checkedBy: string | null
  createdAt: string; reviewedAt: string | null
}
export interface ReviewParty {
  accountId: string; accountNumber: string; type: AccountType; status: AccountStatus; balance: number
  accountOpenedAt: string; ownerName: string; ownerEmail: string; customerSince: string
}
export interface AdminTransferDetails {
  transfer: AdminTransfer; sender: ReviewParty; receiver: ReviewParty; reviewedByEmail: string | null
  senderTransfersLast24h: number; senderSentLast24h: number; earlierBetweenThem: AdminTransfer[]
}
export interface AuditEntry {
  id: number; actorId: string | null; actorEmail: string | null; action: string; entityType: string
  entityId: string | null; details: string | null; ipAddress: string | null; createdAt: string
}

/** An error answer from the API, in Problem Details form. A rejected transfer carries the saved transaction. */
export class ApiError extends Error {
  status: number
  transaction?: Transaction
  constructor(status: number, message: string, transaction?: Transaction) {
    super(message)
    this.status = status
    this.transaction = transaction
  }
}

const TOKEN_KEY = 'mts.token'
export const tokenStore = {
  get: () => localStorage.getItem(TOKEN_KEY),
  set: (t: string) => localStorage.setItem(TOKEN_KEY, t),
  clear: () => localStorage.removeItem(TOKEN_KEY),
}

let onUnauthorized: () => void = () => {}
export const setUnauthorizedHandler = (fn: () => void) => { onUnauthorized = fn }

async function request<T>(method: string, url: string, body?: unknown, headers: Record<string, string> = {}): Promise<T> {
  const token = tokenStore.get()
  const response = await fetch(url, {
    method,
    headers: {
      ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...headers,
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  })

  if (response.status === 401 && token) onUnauthorized()
  const text = await response.text()
  const data = text ? JSON.parse(text) : undefined
  if (!response.ok) {
    const message = data?.detail ?? data?.title ?? (response.status === 429 ? 'Too many tries. Wait a minute and try again.' : `Request failed (${response.status})`)
    throw new ApiError(response.status, message, data?.transaction)
  }
  return data as T
}

export const api = {
  register: (email: string, password: string, fullName: string) =>
    request<AuthResponse>('POST', '/api/auth/register', { email, password, fullName }),
  login: (email: string, password: string) => request<AuthResponse>('POST', '/api/auth/login', { email, password }),
  me: () => request<User>('GET', '/api/auth/me'),

  accounts: () => request<Account[]>('GET', '/api/accounts'),
  account: (id: string) => request<Account>('GET', `/api/accounts/${id}`),
  /** The key makes a double click or a retry open one account, not two. */
  openAccount: (type: AccountType, key: string) => request<Account>('POST', '/api/accounts', { type }, { 'Idempotency-Key': key }),
  closeAccount: (id: string) => request<Account>('POST', `/api/accounts/${id}/close`),
  /** The same payment sent in the last 10 minutes, or null. Used to ask before sending it again. */
  recentRepeat: (toAccountNumber: string, amount: number) =>
    request<Transaction | null>('GET', `/api/transfers/recent-repeat?toAccountNumber=${encodeURIComponent(toAccountNumber)}&amount=${amount}`),
  accountTransaction: (accountId: string, transactionId: string) =>
    request<AccountTransaction>('GET', `/api/accounts/${accountId}/transactions/${transactionId}`),
  history: (id: string, page = 1) => request<Paged<HistoryItem>>('GET', `/api/accounts/${id}/history?page=${page}&pageSize=20`),
  deposit: (id: string, amount: number, description: string, key: string) =>
    request<Transaction>('POST', `/api/accounts/${id}/deposits`, { amount, description }, { 'Idempotency-Key': key }),

  /** The key must be the same on every retry of this one payment, and new for the next payment. */
  transfer: (fromAccountId: string, toAccountNumber: string, amount: number, description: string, key: string) =>
    request<Transaction>('POST', '/api/transfers', { fromAccountId, toAccountNumber, amount, description }, { 'Idempotency-Key': key }),

  adminTransfers: (status?: TransactionStatus) =>
    request<AdminTransfer[]>('GET', `/api/admin/transfers${status ? `?status=${status}` : ''}`),
  adminTransfer: (id: string) => request<AdminTransferDetails>('GET', `/api/admin/transfers/${id}`),
  approve: (id: string) => request<Transaction>('POST', `/api/admin/transfers/${id}/approve`),
  reject: (id: string, reason: string) => request<Transaction>('POST', `/api/admin/transfers/${id}/reject`, { reason }),
  adminAccounts: (search: string, status?: AccountStatus) =>
    request<AdminAccount[]>('GET', `/api/admin/accounts?search=${encodeURIComponent(search)}${status ? `&status=${status}` : ''}`),
  approveAccount: (id: string) => request<Account>('POST', `/api/admin/accounts/${id}/approve`),
  declineAccount: (id: string, reason: string) => request<Account>('POST', `/api/admin/accounts/${id}/decline`, { reason }),
  freeze: (id: string, frozen: boolean) => request<Account>('POST', `/api/admin/accounts/${id}/${frozen ? 'freeze' : 'unfreeze'}`),
  auditLogs: (q: { actorEmail?: string; action?: string; page?: number }) => {
    const p = new URLSearchParams()
    if (q.actorEmail) p.set('actorEmail', q.actorEmail)
    if (q.action) p.set('action', q.action)
    p.set('page', String(q.page ?? 1))
    return request<Paged<AuditEntry>>('GET', `/api/admin/audit-logs?${p}`)
  },
}

const cad = new Intl.NumberFormat('en-CA', { style: 'currency', currency: 'CAD' })
export const money = (n: number) => cad.format(n)
export const when = (iso: string) =>
  new Date(iso).toLocaleString('en-CA', { dateStyle: 'medium', timeStyle: 'short' })
export const statusLabel = (s: TransactionStatus) => (s === 'OnHold' ? 'On hold' : s)
export const accountStatusLabel = (s: AccountStatus) => (s === 'Pending' ? 'Waiting for approval' : s === 'Closing' ? 'Waiting to close' : s)
/** Closed and declined accounts are finished: they're listed apart and don't count toward the limit. */
export const isFinished = (s: AccountStatus) => s === 'Closed' || s === 'Declined'

/** Rule codes in words, for the review team. */
export const ruleName = (code: string) => ({
  LARGE_AMOUNT: 'Large amount',
  RAPID_FIRE: 'Many transfers in a short time',
  BIG_FIRST_PAYMENT: 'Big first payment to this receiver',
  DAILY_LIMIT: 'Over the daily limit',
  JUST_UNDER_LIMIT: 'Several amounts just under a review line',
  NEW_ACCOUNT_BIG_SEND: 'Big transfer from a new account',
} as Record<string, string>)[code] ?? code.replaceAll('_', ' ').toLowerCase()

/** Which system made the fraud decision. */
export const checkedByLabel = (source: string | null) => ({
  'fraud-alert-service': 'Fraud Alert Service (Java)',
  'local-rules': 'Built-in rules',
  'local-rules-fallback': "Built-in rules (the Fraud Alert Service didn't answer)",
} as Record<string, string>)[source ?? ''] ?? 'Not recorded (made before this was tracked)'

/** "today", "1 day", "12 days" */
export const ageInDays = (iso: string, at: string = new Date().toISOString()) => {
  const days = Math.floor((new Date(at).getTime() - new Date(iso).getTime()) / 86_400_000)
  return days <= 0 ? 'less than a day' : `${days} day${days === 1 ? '' : 's'}`
}

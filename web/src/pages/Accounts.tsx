import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, isFinished, money, type Account, type AccountType } from '../api'
import Badge from '../components/Badge'
import ConfirmDialog from '../components/ConfirmDialog'
import ErrorNote from '../components/ErrorNote'

export default function Accounts() {
  const [accounts, setAccounts] = useState<Account[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [type, setType] = useState<AccountType>('Chequing')
  // The Idempotency-Key for the account being opened. Made when the confirm box opens and reused
  // by every click until it succeeds, so the server opens at most one account per confirmation.
  const [openKey, setOpenKey] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const load = () => api.accounts().then(setAccounts).catch(e => setError(e.message))
  useEffect(() => { load() }, [])

  const confirmOpen = async () => {
    if (!openKey || busy) return
    setBusy(true); setError(null)
    try {
      await api.openAccount(type, openKey)
      setOpenKey(null)
      await load()
    } catch (e) {
      setError((e as Error).message)
      setOpenKey(null)
    } finally {
      setBusy(false)
    }
  }

  const active = accounts?.filter(a => !isFinished(a.status)) ?? []
  const closed = accounts?.filter(a => isFinished(a.status)) ?? []
  const total = active.reduce((sum, a) => sum + a.balance, 0)

  return (
    <>
      <div className="page-head">
        <div>
          <h1>My accounts</h1>
          {accounts && <p className="muted">Total across accounts: <strong className="ink">{money(total)}</strong></p>}
        </div>
        <div className="row">
          <select id="newAccountType" value={type} onChange={e => setType(e.target.value as AccountType)} aria-label="Account type">
            <option>Chequing</option><option>Savings</option>
          </select>
          <button onClick={() => setOpenKey(crypto.randomUUID())} disabled={busy}>Open account</button>
        </div>
      </div>
      <ErrorNote error={error} />
      {accounts === null ? <p className="muted">Loading…</p> : active.length === 0 ? (
        <div className="empty card"><h2>No open accounts</h2><p>Open a chequing account to get started.</p></div>
      ) : (
        <div className="grid">{active.map(a => <AccountCard key={a.id} a={a} />)}</div>
      )}

      {closed.length > 0 && (
        <details className="closed-list">
          <summary>Closed or declined accounts ({closed.length})</summary>
          <div className="grid">{closed.map(a => <AccountCard key={a.id} a={a} />)}</div>
        </details>
      )}

      <ConfirmDialog
        open={openKey !== null}
        title={`Open a new ${type.toLowerCase()} account?`}
        confirmLabel="Open account"
        busy={busy}
        onConfirm={confirmOpen}
        onCancel={() => setOpenKey(null)}
      >
        <p className="muted">Our team reviews every new account before it can be used, usually within one business day. It starts with a $0 balance. You can have up to 5 accounts, and you can close an empty one later.</p>
      </ConfirmDialog>
    </>
  )
}

function AccountCard({ a }: { a: Account }) {
  return (
    <Link to={`/accounts/${a.id}`} className={`account card ${isFinished(a.status) ? 'is-closed' : ''}`}>
      <div className="row between"><span className="muted">{a.type}</span>{a.status !== 'Active' && <Badge status={a.status} />}</div>
      <div className="balance">{money(a.balance)}</div>
      <div className="mono muted">{a.accountNumber}</div>
      {a.status === 'Pending' && <div className="muted small">You can use it once our team approves it.</div>}
    </Link>
  )
}

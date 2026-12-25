import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, money, type Account, type AccountType } from '../api'
import Badge from '../components/Badge'
import ErrorNote from '../components/ErrorNote'

export default function Accounts() {
  const [accounts, setAccounts] = useState<Account[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [type, setType] = useState<AccountType>('Chequing')

  const load = () => api.accounts().then(setAccounts).catch(e => setError(e.message))
  useEffect(() => { load() }, [])

  const open = async () => {
    setError(null)
    try { await api.openAccount(type); await load() } catch (e) { setError((e as Error).message) }
  }

  const total = accounts?.reduce((sum, a) => sum + a.balance, 0) ?? 0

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
          <button onClick={open}>Open account</button>
        </div>
      </div>
      <ErrorNote error={error} />
      {accounts === null ? <p className="muted">Loading…</p> : accounts.length === 0 ? (
        <div className="empty card"><h2>No accounts yet</h2><p>Open a chequing account to get started.</p></div>
      ) : (
        <div className="grid">
          {accounts.map(a => (
            <Link key={a.id} to={`/accounts/${a.id}`} className="account card">
              <div className="row between"><span className="muted">{a.type}</span>{a.status === 'Frozen' && <Badge status="Frozen" />}</div>
              <div className="balance">{money(a.balance)}</div>
              <div className="mono muted">{a.accountNumber}</div>
            </Link>
          ))}
        </div>
      )}
    </>
  )
}

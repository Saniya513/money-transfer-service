import { useEffect, useState, type FormEvent } from 'react'
import { api, money, when, type AdminAccount } from '../api'
import Badge from '../components/Badge'
import ErrorNote from '../components/ErrorNote'

export default function AdminAccounts() {
  const [search, setSearch] = useState('')
  const [items, setItems] = useState<AdminAccount[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = (q = search) => api.adminAccounts(q).then(setItems).catch(e => setError(e.message))
  useEffect(() => { load('') }, [])

  const submit = (e: FormEvent) => { e.preventDefault(); load() }
  const toggle = async (a: AdminAccount) => {
    setError(null)
    try { await api.freeze(a.id, a.status === 'Active'); await load() } catch (e) { setError((e as Error).message) }
  }

  return (
    <>
      <div className="page-head">
        <h1>Accounts</h1>
        <form className="row" onSubmit={submit}>
          <input id="accountSearch" placeholder="Account number, email or name" value={search} onChange={e => setSearch(e.target.value)} />
          <button>Search</button>
        </form>
      </div>
      <ErrorNote error={error} />
      <div className="card flush">
        <table>
          <thead><tr><th>Account</th><th>Owner</th><th className="num">Balance</th><th>Status</th><th></th></tr></thead>
          <tbody>
            {items?.map(a => (
              <tr key={a.id}>
                <td><span className="mono">{a.accountNumber}</span><div className="muted small">{a.type} · opened {when(a.createdAt)}</div></td>
                <td>{a.ownerName}<div className="muted small">{a.ownerEmail}</div></td>
                <td className="num">{money(a.balance)}</td>
                <td><Badge status={a.status} /></td>
                <td className="num">{a.status !== 'Closed' && <button className={a.status === 'Active' ? 'danger' : ''} onClick={() => toggle(a)}>{a.status === 'Active' ? 'Freeze' : 'Unfreeze'}</button>}</td>
              </tr>
            ))}
            {items?.length === 0 && <tr><td colSpan={5} className="muted center">No accounts match.</td></tr>}
          </tbody>
        </table>
      </div>
    </>
  )
}

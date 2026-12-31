import { useEffect, useState, type FormEvent } from 'react'
import { api, money, when, type AdminAccount } from '../api'
import Badge from '../components/Badge'
import ErrorNote from '../components/ErrorNote'
import ConfirmDialog from '../components/ConfirmDialog'

export default function AdminAccounts() {
  const [search, setSearch] = useState('')
  const [items, setItems] = useState<AdminAccount[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = (q = search) => api.adminAccounts(q).then(setItems).catch(e => setError(e.message))
  useEffect(() => { load('') }, [])

  const submit = (e: FormEvent) => { e.preventDefault(); load() }
  const [confirm, setConfirm] = useState<AdminAccount | null>(null)
  const [busy, setBusy] = useState(false)

  const toggle = async (a: AdminAccount) => {
    if (busy) return
    setError(null); setBusy(true)
    try { await api.freeze(a.id, a.status === 'Active'); await load() } catch (e) { setError((e as Error).message) }
    finally { setBusy(false); setConfirm(null) }
  }

  return (
    <>
      <div className="page-head">
        <h1>Accounts</h1>
        <form className="row" onSubmit={submit}>
          <input id="accountSearch" className="search" placeholder="Account number, email or name" value={search} onChange={e => setSearch(e.target.value)} />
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
                <td><span className="mono">{a.accountNumber}</span><div className="muted small">{a.type} · {a.status === 'Pending' || a.status === 'Declined' ? 'requested' : 'opened'} {when(a.createdAt)}</div></td>
                <td>{a.ownerName}<div className="muted small">{a.ownerEmail}</div></td>
                <td className="num">{money(a.balance)}</td>
                <td><Badge status={a.status} /></td>
                <td className="num">{(a.status === 'Active' || a.status === 'Frozen') && <button className={a.status === 'Active' ? 'danger' : ''} onClick={() => setConfirm(a)}>{a.status === 'Active' ? 'Freeze' : 'Unfreeze'}</button>}</td>
              </tr>
            ))}
            {items?.length === 0 && <tr><td colSpan={5} className="muted center">No accounts match.</td></tr>}
          </tbody>
        </table>
      </div>
      <ConfirmDialog
        open={confirm !== null}
        title={confirm?.status === 'Active' ? `Freeze account ${confirm?.accountNumber}?` : `Unfreeze account ${confirm?.accountNumber}?`}
        confirmLabel={confirm?.status === 'Active' ? 'Freeze account' : 'Unfreeze account'}
        danger={confirm?.status === 'Active'}
        busy={busy}
        onConfirm={() => confirm && toggle(confirm)}
        onCancel={() => setConfirm(null)}
      >
        {confirm?.status === 'Active'
          ? <p>{confirm.ownerName} won't be able to send money from this account, and it can't receive money, until it's unfrozen. The balance stays where it is.</p>
          : <p>{confirm?.ownerName} will be able to send and receive money with this account again.</p>}
      </ConfirmDialog>
    </>
  )
}

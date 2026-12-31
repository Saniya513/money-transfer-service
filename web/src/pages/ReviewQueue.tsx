import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, money, ruleName, when, type AdminTransfer } from '../api'
import ErrorNote from '../components/ErrorNote'

export default function ReviewQueue() {
  const [items, setItems] = useState<AdminTransfer[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = () => api.adminTransfers('OnHold').then(setItems).catch(e => setError(e.message))
  useEffect(() => { load() }, [])

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Review queue</h1>
          <p className="muted">Transfers held by the fraud checks, oldest first. Open one to see the details and approve or reject it.</p>
        </div>
        <button onClick={load}>Refresh</button>
      </div>
      <ErrorNote error={error} />
      {items === null ? <p className="muted">Loading…</p> : items.length === 0 ? (
        <div className="empty card"><h2>Nothing to review</h2><p>Held transfers will appear here.</p></div>
      ) : (
        <div className="stack">
          {[...items].reverse().map(t => (
            <Link key={t.id} to={`/admin/review/${t.id}`} className="card review-row">
              <div>
                <div className="big-amount">{money(t.amount)}</div>
                <div className="muted small">{when(t.createdAt)}{t.description && ` · “${t.description}”`}</div>
              </div>
              <div className="parties">
                <div><strong>{t.senderName}</strong> <span className="mono muted">{t.fromAccountNumber}</span></div>
                <div className="muted">to <strong>{t.receiverName}</strong> <span className="mono">{t.toAccountNumber}</span></div>
              </div>
              <ul className="flags">{t.flagReasons.map(r => <li key={r.code}>{ruleName(r.code)}</li>)}</ul>
              <span className="open">Review →</span>
            </Link>
          ))}
        </div>
      )}
    </>
  )
}

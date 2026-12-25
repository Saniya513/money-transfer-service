import { useEffect, useState } from 'react'
import { api, money, when, type Transaction } from '../api'
import ErrorNote from '../components/ErrorNote'

export default function ReviewQueue() {
  const [items, setItems] = useState<Transaction[] | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [rejecting, setRejecting] = useState<string | null>(null)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState<string | null>(null)

  const load = () => api.adminTransfers('OnHold').then(setItems).catch(e => setError(e.message))
  useEffect(() => { load() }, [])

  const act = async (id: string, fn: () => Promise<unknown>) => {
    setBusy(id); setError(null)
    try { await fn(); setRejecting(null); setReason(''); await load() }
    catch (e) { setError((e as Error).message) }
    finally { setBusy(null) }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Review queue</h1>
          <p className="muted">Transfers held by fraud rules. Approve to release the money, or reject to refund the sender.</p>
        </div>
        <button onClick={load}>Refresh</button>
      </div>
      <ErrorNote error={error} />
      {items === null ? <p className="muted">Loading…</p> : items.length === 0 ? (
        <div className="empty card"><h2>Nothing to review</h2><p>Held transfers will appear here.</p></div>
      ) : (
        <div className="stack">
          {items.map(t => (
            <article key={t.id} className="card review">
              <div className="row between wrap">
                <div>
                  <div className="big-amount">{money(t.amount)}</div>
                  <div className="mono muted">{t.fromAccountNumber} → {t.toAccountNumber}</div>
                  <div className="muted small">{when(t.createdAt)}{t.description && ` · “${t.description}”`}</div>
                </div>
                <ul className="flags">{t.flagReasons.map(r => <li key={r.code}><strong>{r.code.replaceAll('_', ' ').toLowerCase()}</strong>: {r.message}</li>)}</ul>
              </div>
              {rejecting === t.id ? (
                <div className="row wrap">
                  <input id={`reason-${t.id}`} placeholder="Reason the customer will see" value={reason} onChange={e => setReason(e.target.value)} maxLength={300} className="grow" />
                  <button className="danger" disabled={!reason.trim() || busy === t.id} onClick={() => act(t.id, () => api.reject(t.id, reason))}>Reject and refund</button>
                  <button onClick={() => setRejecting(null)}>Cancel</button>
                </div>
              ) : (
                <div className="row">
                  <button className="primary" disabled={busy === t.id} onClick={() => act(t.id, () => api.approve(t.id))}>Approve</button>
                  <button disabled={busy === t.id} onClick={() => { setRejecting(t.id); setReason('') }}>Reject…</button>
                </div>
              )}
            </article>
          ))}
        </div>
      )}
    </>
  )
}

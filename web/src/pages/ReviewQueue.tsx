import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, money, ruleName, when, type AdminAccount, type AdminTransfer } from '../api'
import ConfirmDialog from '../components/ConfirmDialog'
import ErrorNote from '../components/ErrorNote'

export default function ReviewQueue() {
  const [items, setItems] = useState<AdminTransfer[] | null>(null)
  const [requests, setRequests] = useState<AdminAccount[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = () => {
    api.adminTransfers('OnHold').then(setItems).catch(e => setError(e.message))
    Promise.all([api.adminAccounts('', 'Pending'), api.adminAccounts('', 'Closing')])
      .then(([opening, closing]) => setRequests([...opening, ...closing].sort((a, b) => a.createdAt.localeCompare(b.createdAt))))
      .catch(e => setError(e.message))
  }
  useEffect(() => { load() }, [])

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Review queue</h1>
          <p className="muted">Held transfers and account requests waiting for a decision, oldest first.</p>
        </div>
        <button onClick={load}>Refresh</button>
      </div>
      <ErrorNote error={error} />

      <h2 className="section-title">Held transfers {items && <span className="count">{items.length}</span>}</h2>
      {items === null ? <p className="muted">Loading…</p> : items.length === 0 ? (
        <div className="empty card"><p>No transfers waiting. Held transfers will appear here.</p></div>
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

      <h2 className="section-title">Account requests {requests && <span className="count">{requests.length}</span>}</h2>
      {requests === null ? <p className="muted">Loading…</p> : requests.length === 0 ? (
        <div className="empty card"><p>No account requests. New accounts and requests to close one appear here.</p></div>
      ) : (
        <div className="stack">{requests.map(a => <AccountRequest key={a.id} a={a} onDone={load} />)}</div>
      )}
    </>
  )
}

function AccountRequest({ a, onDone }: { a: AdminAccount; onDone: () => void }) {
  const opening = a.status === 'Pending'
  const [confirm, setConfirm] = useState(false)
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const act = async (fn: () => Promise<unknown>) => {
    if (busy) return
    setBusy(true); setError(null)
    try { await fn(); onDone() }
    catch (e) { setError((e as Error).message); setConfirm(false) }
    finally { setBusy(false) }
  }

  return (
    <article className="card account-request">
      <div className="row between wrap">
        <div>
          <div className="row"><span className={`tag ${opening ? '' : 'bad'}`}>{opening ? 'Open new account' : 'Close account'}</span></div>
          <div className="request-title"><strong>{a.ownerName}</strong> <span className="muted">{a.ownerEmail}</span></div>
          <div className="muted small">{a.type} <span className="mono">{a.accountNumber}</span> · {opening ? 'requested' : 'opened'} {when(a.createdAt)}{!opening && ` · balance ${money(a.balance)}`}</div>
        </div>
        {!declining && (
          <div className="row">
            <button className="primary" disabled={busy} onClick={() => setConfirm(true)}>{opening ? 'Approve…' : 'Close it…'}</button>
            <button disabled={busy} onClick={() => { setDeclining(true); setReason('') }}>{opening ? 'Decline…' : 'Keep it open…'}</button>
          </div>
        )}
      </div>
      <ErrorNote error={error} />
      {declining && (
        <div className="row wrap">
          <input id={`reason-${a.id}`} className="grow" placeholder="Reason the customer will see" value={reason} onChange={e => setReason(e.target.value)} maxLength={300} autoFocus />
          <p className="muted small full">{a.ownerName} will see this note on the account, and it's saved in the audit log.</p>
          <button className="danger solid" disabled={!reason.trim() || busy} onClick={() => act(() => api.declineAccount(a.id, reason))}>
            {opening ? 'Decline account' : 'Reject request'}
          </button>
          <button disabled={busy} onClick={() => setDeclining(false)}>Cancel</button>
        </div>
      )}
      <ConfirmDialog
        open={confirm}
        title={opening ? `Approve ${a.ownerName}'s new ${a.type.toLowerCase()} account?` : `Close account ${a.accountNumber}?`}
        confirmLabel={opening ? 'Approve account' : 'Close account'}
        danger={!opening}
        busy={busy}
        onConfirm={() => act(() => api.approveAccount(a.id))}
        onCancel={() => setConfirm(false)}
      >
        <p>{opening ? 'They can add money and send and receive transfers right away.' : "It can't be reopened. Its history stays in the records."}</p>
      </ConfirmDialog>
    </article>
  )
}

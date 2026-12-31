import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { ageInDays, api, checkedByLabel, money, ruleName, statusLabel, when, type AdminTransferDetails, type ReviewParty } from '../api'
import Badge from '../components/Badge'
import ConfirmDialog from '../components/ConfirmDialog'
import ErrorNote from '../components/ErrorNote'

export default function ReviewDetails() {
  const { id = '' } = useParams()
  const navigate = useNavigate()
  const [d, setD] = useState<AdminTransferDetails | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [confirmApprove, setConfirmApprove] = useState(false)
  const [rejecting, setRejecting] = useState(false)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)

  useEffect(() => { api.adminTransfer(id).then(setD).catch(e => setError(e.message)) }, [id])

  const act = async (fn: () => Promise<unknown>) => {
    if (busy) return
    setBusy(true); setError(null)
    try { await fn(); navigate('/admin/review') }
    catch (e) { setError((e as Error).message); setConfirmApprove(false); setRejecting(false) }
    finally { setBusy(false) }
  }

  if (!d) return <><Link to="/admin/review">← Review queue</Link><ErrorNote error={error} />{!error && <p className="muted">Loading…</p>}</>
  const t = d.transfer
  const held = t.status === 'OnHold'

  return (
    <div className="review-details">
      <Link to="/admin/review">← Review queue</Link>
      <div className="page-head">
        <div>
          <h1>{money(t.amount)} <Badge status={t.status} /></h1>
          <p className="muted">{t.senderName} to {t.receiverName} · {when(t.createdAt)}</p>
        </div>
      </div>
      <ErrorNote error={error} />

      <section className="card stack">
        <h2>Why it was held</h2>
        <ul className="reasons">
          {t.flagReasons.map(r => <li key={r.code}><strong>{ruleName(r.code)}</strong><span>{r.message}</span><code>{r.code}</code></li>)}
        </ul>
        <dl className="summary">
          <dt>Checked by</dt><dd>{checkedByLabel(t.checkedBy)}</dd>
          <dt>Note</dt><dd>{t.description ? `“${t.description}”` : <span className="muted">none</span>}</dd>
          <dt>Sent</dt><dd>{when(t.createdAt)}</dd>
          <dt>Sender, last 24 hours</dt><dd>{d.senderTransfersLast24h} transfer{d.senderTransfersLast24h === 1 ? '' : 's'}, {money(d.senderSentLast24h)} in total (including this one)</dd>
          <dt>Reference</dt><dd className="mono small">{t.id}</dd>
          {!held && <><dt>Decision</dt><dd>{statusLabel(t.status)}{d.reviewedByEmail && ` by ${d.reviewedByEmail}`}{t.reviewedAt && `, ${when(t.reviewedAt)}`}{t.statusReason && `: ${t.statusReason}`}</dd></>}
        </dl>
      </section>

      <div className="grid two">
        <Party title="Sender" p={d.sender} at={t.createdAt} />
        <Party title="Receiver" p={d.receiver} at={t.createdAt} />
      </div>

      <section className="card flush">
        <h2 className="pad">Earlier transfers between these accounts</h2>
        {d.earlierBetweenThem.length === 0 ? <p className="pad muted">None. This is the first transfer between them.</p> : (
          <table>
            <thead><tr><th>Date</th><th>Direction</th><th>Note</th><th>Status</th><th className="num">Amount</th></tr></thead>
            <tbody>
              {d.earlierBetweenThem.map(e => (
                <tr key={e.id}>
                  <td className="nowrap">{when(e.createdAt)}</td>
                  <td>{e.fromAccountNumber === t.fromAccountNumber ? `${e.senderName} → ${e.receiverName}` : `${e.senderName} → ${e.receiverName} (other way)`}</td>
                  <td>{e.description ?? ''}</td>
                  <td><Badge status={e.status} /></td>
                  <td className="num">{money(e.amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      {held && (
        <section className="card stack decide">
          {rejecting ? (
            <>
              <label>Reason the customer will see
                <input id="rejectReason" value={reason} onChange={e => setReason(e.target.value)} maxLength={300} autoFocus />
              </label>
              <div className="row">
                <button className="danger solid" disabled={!reason.trim() || busy} onClick={() => act(() => api.reject(t.id, reason))}>{busy ? 'Please wait…' : 'Reject and refund'}</button>
                <button disabled={busy} onClick={() => setRejecting(false)}>Cancel</button>
              </div>
            </>
          ) : (
            <div className="row">
              <button className="primary" disabled={busy} onClick={() => setConfirmApprove(true)}>Approve…</button>
              <button disabled={busy} onClick={() => { setRejecting(true); setReason('') }}>Reject…</button>
              <span className="muted small">Approving sends the money to {t.receiverName}. Rejecting refunds {t.senderName}.</span>
            </div>
          )}
        </section>
      )}

      <ConfirmDialog
        open={confirmApprove}
        title={`Release ${money(t.amount)} to ${t.receiverName}?`}
        confirmLabel="Approve and release"
        busy={busy}
        onConfirm={() => act(() => api.approve(t.id))}
        onCancel={() => setConfirmApprove(false)}
      >
        <p>The money goes to account <span className="mono">{t.toAccountNumber}</span> right away. This can't be undone from here.</p>
      </ConfirmDialog>
    </div>
  )
}

function Party({ title, p, at }: { title: string; p: ReviewParty; at: string }) {
  return (
    <section className="card stack">
      <div className="row between"><h2>{title}</h2>{p.status !== 'Active' && <Badge status={p.status} />}</div>
      <dl className="summary">
        <dt>Name</dt><dd>{p.ownerName}</dd>
        <dt>Email</dt><dd>{p.ownerEmail}</dd>
        <dt>Account</dt><dd>{p.type} <span className="mono">{p.accountNumber}</span></dd>
        <dt>Account age</dt><dd>{ageInDays(p.accountOpenedAt, at)} when sent (opened {when(p.accountOpenedAt)})</dd>
        <dt>Customer since</dt><dd>{when(p.customerSince)}</dd>
        <dt>Balance now</dt><dd>{money(p.balance)}</dd>
      </dl>
    </section>
  )
}

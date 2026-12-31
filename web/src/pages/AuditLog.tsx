import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { api, when, type AuditEntry, type Paged } from '../api'
import ErrorNote from '../components/ErrorNote'
import { actionLabel, cleanIp, describe, isBadAction } from '../auditText'

const ACTIONS = ['UserRegistered', 'LoginSucceeded', 'LoginFailed', 'AccountOpened', 'AccountClosed', 'AccountCloseRequested', 'AccountCloseRejected', 'AccountApproved', 'AccountDeclined', 'AccountFrozen', 'AccountUnfrozen', 'Deposit',
  'TransferCompleted', 'TransferHeld', 'TransferRejected', 'TransferApproved', 'TransferReversed']

export default function AuditLog() {
  const [actorEmail, setActorEmail] = useState('')
  const [action, setAction] = useState('')
  const [page, setPage] = useState(1)
  const [data, setData] = useState<Paged<AuditEntry> | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [query, setQuery] = useState({ actorEmail: '', action: '' })

  const load = useCallback(() => api.auditLogs({ ...query, page }).then(setData).catch(e => setError(e.message)), [query, page])
  useEffect(() => { load() }, [load])

  const submit = (e: FormEvent) => { e.preventDefault(); setPage(1); setQuery({ actorEmail, action }) }
  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1

  return (
    <>
      <div className="page-head">
        <div><h1>Audit log</h1><p className="muted">Every sign-in, money movement and admin action, newest first.</p></div>
        <form className="row wrap" onSubmit={submit}>
          <input id="auditEmail" placeholder="User email" value={actorEmail} onChange={e => setActorEmail(e.target.value)} />
          <select id="auditAction" value={action} onChange={e => setAction(e.target.value)} aria-label="Action">
            <option value="">All actions</option>
            {ACTIONS.map(a => <option key={a} value={a}>{actionLabel[a] ?? a}</option>)}
          </select>
          <button>Search</button>
        </form>
      </div>
      <ErrorNote error={error} />
      <div className="card flush">
        <table>
          <thead><tr><th>When</th><th>Who</th><th>Action</th><th>Details</th></tr></thead>
          <tbody>
            {data?.items.map(e => (
              <tr key={e.id}>
                <td className="nowrap">{when(e.createdAt)}</td>
                <td>{e.actorEmail ?? <span className="muted">unknown</span>}<div className="muted small">{cleanIp(e.ipAddress)}</div></td>
                <td><span className={`tag ${isBadAction(e.action) ? 'bad' : ''}`} title={e.action}>{actionLabel[e.action] ?? e.action}</span></td>
                <td className="details">{describe(e)}{e.details && <details className="raw"><summary>Stored data</summary><code>{e.details}</code></details>}</td>
              </tr>
            ))}
            {data?.items.length === 0 && <tr><td colSpan={4} className="muted center">No matching entries.</td></tr>}
          </tbody>
        </table>
      </div>
      {pages > 1 && (
        <div className="row pager">
          <button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Newer</button>
          <span className="muted">Page {page} of {pages}</span>
          <button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Older</button>
        </div>
      )}
    </>
  )
}

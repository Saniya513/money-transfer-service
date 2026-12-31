import { useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { api, ApiError, money, type Account, type Transaction } from '../api'
import Badge from '../components/Badge'
import ErrorNote from '../components/ErrorNote'

type Step =
  | { kind: 'edit' }
  | { kind: 'review'; key: string; repeat?: Transaction } // key = the Idempotency-Key for this one payment
  | { kind: 'network-error'; key: string }          // we don't know if it went through: retry with the SAME key
  | { kind: 'done'; result: Transaction }

// New idempotency key when the user reaches review; retries of the same payment reuse it.
export default function SendMoney() {
  const [accounts, setAccounts] = useState<Account[]>([])
  const [fromId, setFromId] = useState('')
  const [to, setTo] = useState('')
  const [amount, setAmount] = useState('')
  const [note, setNote] = useState('')
  const [step, setStep] = useState<Step>({ kind: 'edit' })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    api.accounts().then(list => {
      setAccounts(list)
      setFromId(id => id || list.find(a => a.status === 'Active')?.id || '')
    }).catch(e => setError(e.message))
  }, [])

  const from = accounts.find(a => a.id === fromId)

  const review = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setError(null); setBusy(true)
    // Same amount to the same account a few minutes ago? Ask first, but don't block: it may be on purpose.
    const repeat = await api.recentRepeat(to.trim(), Number(amount)).catch(() => null)
    setBusy(false)
    setStep({ kind: 'review', key: crypto.randomUUID(), repeat: repeat ?? undefined })
  }

  const send = async (key: string) => {
    if (busy) return
    setBusy(true); setError(null)
    try {
      const result = await api.transfer(fromId, to.trim(), Number(amount), note, key)
      setStep({ kind: 'done', result })
    } catch (err) {
      if (err instanceof ApiError && err.transaction) setStep({ kind: 'done', result: err.transaction }) // rejected, with a reason
      else if (err instanceof ApiError) { setError(err.message); setStep({ kind: 'edit' }) }
      else setStep({ kind: 'network-error', key }) // fetch itself failed
    } finally {
      setBusy(false)
      api.accounts().then(setAccounts).catch(() => {})
    }
  }

  const reset = () => { setTo(''); setAmount(''); setNote(''); setStep({ kind: 'edit' }) }

  if (accounts.length === 0 && !error) return <><h1>Send money</h1><p className="muted">Loading… (you need an account first: <Link to="/accounts">open one</Link>)</p></>

  return (
    <div className="narrow">
      <h1>Send money</h1>
      <ErrorNote error={error} />

      {step.kind === 'edit' && !accounts.some(a => a.status === 'Active') && (
        <div className="card stack">
          <h2>No account can send money right now</h2>
          <p>{accounts.some(a => a.status === 'Pending') && !accounts.some(a => a.status === 'Frozen')
            ? 'Your new account is waiting for approval. You can send money from it once our team approves it.'
            : accounts.some(a => a.status === 'Frozen')
            ? 'Your account is frozen, so it can\'t send money until our team unfreezes it. Contact support if you think this is a mistake.'
            : <>You need an open account first. <Link to="/accounts">Open one</Link>.</>}</p>
        </div>
      )}

      {step.kind === 'edit' && accounts.some(a => a.status === 'Active') && (
        <form className="card stack" onSubmit={review}>
          <label>From
            <select id="fromAccount" value={fromId} onChange={e => setFromId(e.target.value)} required>
              {accounts.filter(a => a.status !== 'Closed' && a.status !== 'Declined').map(a => (
                <option key={a.id} value={a.id} disabled={a.status !== 'Active'}>
                  {a.type} {a.accountNumber} · {money(a.balance)}{a.status === 'Frozen' ? ' (frozen)' : a.status === 'Pending' ? ' (waiting for approval)' : a.status === 'Closing' ? ' (waiting to close)' : ''}
                </option>
              ))}
            </select>
          </label>
          <label>To account number
            <input id="toAccount" inputMode="numeric" pattern="[0-9]{10}" title="10 digits" placeholder="10 digits"
              value={to} onChange={e => setTo(e.target.value)} required />
          </label>
          <label>Amount (CAD)
            <input id="amount" type="number" min="0.01" step="0.01" max="50000" value={amount} onChange={e => setAmount(e.target.value)} required />
          </label>
          <label><span>Note <span className="muted">(optional)</span></span>
            <input id="note" maxLength={140} value={note} onChange={e => setNote(e.target.value)} />
          </label>
          <button className="primary" disabled={busy}>Review</button>
        </form>
      )}

      {(step.kind === 'review' || step.kind === 'network-error') && (
        <div className="card stack">
          <h2>Check the details</h2>
          <dl className="summary">
            <dt>From</dt><dd>{from?.type} <span className="mono">{from?.accountNumber}</span></dd>
            <dt>To</dt><dd className="mono">{to}</dd>
            <dt>Amount</dt><dd className="big-amount">{money(Number(amount))}</dd>
            {note && <><dt>Note</dt><dd>{note}</dd></>}
          </dl>
          {step.kind === 'review' && step.repeat && (
            <p className="warn" id="repeatWarning">
              You already sent {money(step.repeat.amount)} to this account {minutesAgo(step.repeat.createdAt)}
              {step.repeat.description ? ` ("${step.repeat.description}")` : ''}. Do you want to send it again?
            </p>
          )}
          {step.kind === 'network-error' && (
            <p className="warn">The connection dropped, so we don't know if this went through. Retrying is safe: it can't send the money twice.</p>
          )}
          <div className="row">
            <button className="primary" disabled={busy} onClick={() => send(step.key)}>
              {busy ? 'Sending…' : step.kind === 'network-error' ? 'Retry safely' : step.repeat ? 'Yes, send again' : 'Confirm and send'}
            </button>
            <button disabled={busy} onClick={() => setStep({ kind: 'edit' })}>Back</button>
          </div>
        </div>
      )}

      {step.kind === 'done' && <Result t={step.result} onAgain={reset} />}
    </div>
  )
}

function minutesAgo(iso: string) {
  const mins = Math.max(0, Math.floor((Date.now() - new Date(iso).getTime()) / 60000))
  const time = new Date(iso).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' })
  return mins < 1 ? `just now (${time})` : `${mins} minute${mins === 1 ? '' : 's'} ago (${time})`
}

function Result({ t, onAgain }: { t: Transaction; onAgain: () => void }) {
  const title = { Completed: 'Money sent', OnHold: 'Sent for review', Rejected: 'Transfer not sent', Reversed: 'Transfer reversed' }[t.status]
  return (
    <div className={`card stack result ${t.status.toLowerCase()}`}>
      <div className="row between"><h2>{title}</h2><Badge status={t.status} /></div>
      <p className="big-amount">{money(t.amount)} <span className="muted">to</span> <span className="mono">{t.toAccountNumber}</span></p>
      {t.status === 'OnHold' && <p>This is a routine safety check, and it's usually quick. The money has left your account and will reach the receiver once our team approves it. If it isn't approved, you get it all back.</p>}
      {t.statusReason && <p>{t.statusReason}</p>}
      {t.flagReasons.length > 0 && t.status !== 'Rejected' && (
        <ul className="flags">{t.flagReasons.map(r => <li key={r.code}>{r.message}</li>)}</ul>
      )}
      <p className="muted small">Reference {t.id}</p>
      <div className="row"><button className="primary" onClick={onAgain}>Send another</button><Link to="/accounts">Back to accounts</Link></div>
    </div>
  )
}

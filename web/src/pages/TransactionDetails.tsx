import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, money, when, type AccountTransaction } from '../api'
import Badge from '../components/Badge'
import ErrorNote from '../components/ErrorNote'

/** One deposit or transfer on one of the customer's accounts, with only their side of it. */
export default function TransactionDetails() {
  const { id = '', transactionId = '' } = useParams()
  const [t, setT] = useState<AccountTransaction | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => { api.accountTransaction(id, transactionId).then(setT).catch(e => setError(e.message)) }, [id, transactionId])

  const back = <p><Link to={`/accounts/${id}`}>← Back to account</Link></p>
  if (!t) return <div className="narrow wide">{back}<ErrorNote error={error} />{!error && <p className="muted">Loading…</p>}</div>

  const reversed = t.status === 'Reversed'
  const title = t.kind === 'Deposit' ? 'Deposit' : t.incoming ? 'Money received' : reversed ? 'Transfer not sent' : 'Money sent'
  const net = t.entries.reduce((sum, e) => sum + e.amount, 0)
  const signed = t.incoming || t.kind === 'Deposit' ? t.amount : -t.amount

  return (
    <div className="narrow wide">
      {back}
      <div className="card stack tx-details">
        <div className="row between"><h1>{title}</h1><Badge status={t.status} /></div>
        {reversed
          ? <p className="big-amount">{money(t.amount)} <span className="muted small">returned to your account</span></p>
          : <p className={`big-amount ${signed < 0 ? 'out' : 'in'}`}>{signed > 0 ? '+' : '−'}{money(Math.abs(signed))}</p>}
        <dl className="summary">
          {t.kind === 'Transfer' && <>
            <dt>{t.incoming ? 'From' : 'To'}</dt>
            <dd className="mono">{t.incoming ? t.fromAccountNumber : t.toAccountNumber}</dd>
            <dt>{t.incoming ? 'To your account' : 'From your account'}</dt>
            <dd className="mono">{t.incoming ? t.toAccountNumber : t.fromAccountNumber}</dd>
          </>}
          {t.kind === 'Deposit' && <><dt>Into your account</dt><dd className="mono">{t.toAccountNumber}</dd></>}
          <dt>Note</dt><dd>{t.description ?? <span className="muted">none</span>}</dd>
          <dt>Date</dt><dd>{when(t.createdAt)}</dd>
          <dt>Reference</dt><dd className="mono small">{t.transactionId}</dd>
        </dl>
      </div>

      {(t.reasons.length > 0 || t.statusReason || t.reviewedAt) && (
        <div className="card stack">
          <h2>What happened</h2>
          <ol className="timeline">
            <li><strong>{when(t.createdAt)}</strong> {t.kind === 'Deposit' ? 'Deposited.' : t.incoming ? 'Sent to you.' : t.reasons.length ? 'Sent, and held for a routine safety check.' : 'Sent.'}</li>
            {t.reviewedAt && t.status === 'Completed' && <li><strong>{when(t.reviewedAt)}</strong> {t.incoming ? 'Arrived in your account.' : 'Approved and released to the receiver.'}</li>}
            {t.reviewedAt && t.status === 'Reversed' && <li><strong>{when(t.reviewedAt)}</strong> Not approved. The money was returned to your account.</li>}
            {t.status === 'OnHold' && <li className="muted">Waiting for our team to check it.</li>}
          </ol>
          {(t.reasons.length > 0 || t.statusReason) && (
            <dl className="summary review-rows">
              {t.reasons.length > 0 && <><dt>Why it was checked</dt><dd>{t.reasons.map(r => <div key={r.code}>{r.message}</div>)}</dd></>}
              {t.statusReason && <><dt>Reason</dt><dd>{t.statusReason}</dd></>}
            </dl>
          )}
        </div>
      )}

      <div className="card flush">
        <h2 className="pad">On your account</h2>
        <table>
          <thead><tr><th>Date</th><th>Entry</th><th className="num">Amount</th><th className="num">Balance after</th></tr></thead>
          <tbody>
            {t.entries.map((e, i) => (
              <tr key={i}>
                <td className="nowrap">{when(e.createdAt)}</td>
                <td>{e.description}</td>
                <td className={`num ${e.amount < 0 ? 'out' : 'in'}`}>{e.amount > 0 ? '+' : ''}{money(e.amount)}</td>
                <td className="num">{money(e.balanceAfter)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {t.entries.length > 1 && <p className="pad muted small end-note">Overall change to your balance: {net > 0 ? '+' : ''}{money(net)}</p>}
      </div>
    </div>
  )
}

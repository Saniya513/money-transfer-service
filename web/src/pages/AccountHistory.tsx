import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, money, when, type Account, type Paged, type HistoryItem } from '../api'
import Badge from '../components/Badge'
import ConfirmDialog from '../components/ConfirmDialog'
import ErrorNote from '../components/ErrorNote'

export default function AccountHistory() {
  const { id = '' } = useParams()
  const [account, setAccount] = useState<Account | null>(null)
  const [history, setHistory] = useState<Paged<HistoryItem> | null>(null)
  const [page, setPage] = useState(1)
  const [error, setError] = useState<string | null>(null)
  const [amount, setAmount] = useState('')
  const [busy, setBusy] = useState(false)
  const [confirmClose, setConfirmClose] = useState(false)
  const navigate = useNavigate()

  const load = useCallback(async () => {
    try {
      const [a, h] = await Promise.all([api.account(id), api.history(id, page)])
      setAccount(a); setHistory(h)
    } catch (e) { setError((e as Error).message) }
  }, [id, page])
  useEffect(() => { load() }, [load])

  const deposit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(null)
    try {
      await api.deposit(id, Number(amount), 'Deposit', crypto.randomUUID())
      setAmount(''); setPage(1); await load()
    } catch (err) { setError((err as Error).message) } finally { setBusy(false) }
  }

  const close = async () => {
    setBusy(true); setError(null)
    try {
      await api.closeAccount(id)
      navigate('/accounts')
    } catch (err) {
      setError((err as Error).message)
      setConfirmClose(false)
    } finally { setBusy(false) }
  }

  if (!account) return <><ErrorNote error={error} /><p className="muted">Loading…</p></>
  const pages = history ? Math.max(1, Math.ceil(history.totalCount / history.pageSize)) : 1

  return (
    <>
      <p><Link to="/accounts">← My accounts</Link></p>
      <div className="page-head">
        <div>
          <h1>{account.type} <span className="mono muted">{account.accountNumber}</span></h1>
          <p className="balance">{money(account.balance)} {account.status !== 'Active' && <Badge status={account.status} />}</p>
          {account.status === 'Declined' && account.closedAt && (
            <div className="note bad"><strong>This account wasn't approved</strong> ({when(account.closedAt)}).{account.reviewNote && <> Our team's note: “{account.reviewNote}”</>}</div>
          )}
          {account.status === 'Closed' && account.closedAt && <p className="muted">Closed on {when(account.closedAt)}. Its history stays here.</p>}
          {account.status === 'Active' && account.reviewNote && (
            <div className="note"><strong>Your request to close this account wasn't approved.</strong> Our team's note: “{account.reviewNote}”</div>
          )}
          {account.status === 'Pending' && <p className="muted">Our team is reviewing this new account. You can add money and send from it once it's approved.</p>}
          {account.status === 'Closing' && <p className="muted">You asked to close this account. Our team will confirm it soon. Until then it can't send or receive money.</p>}
        </div>
        {account.status === 'Pending' && (
          <button className="danger" disabled={busy} onClick={() => setConfirmClose(true)}>Cancel this account</button>
        )}
        {account.status === 'Active' && (
          <div className="row wrap">
            <form className="row" onSubmit={deposit}>
              <input id="depositAmount" type="number" min="0.01" max="10000" step="0.01" placeholder="Amount" aria-label="Deposit amount"
                value={amount} onChange={e => setAmount(e.target.value)} required />
              <button disabled={busy}>Pretend deposit</button>
            </form>
            <button className="danger" disabled={busy || account.balance !== 0} onClick={() => setConfirmClose(true)}
              title={account.balance !== 0 ? 'Move the money out first: only a $0 account can be closed.' : undefined}>
              Close account
            </button>
          </div>
        )}
      </div>
      {account.status === 'Active' && account.balance !== 0 && <p className="hint">To close this account, move its money out first.</p>}
      <ErrorNote error={error} />
      <div className="card flush">
        <table>
          <thead><tr><th>Date</th><th>Description</th><th>Status</th><th className="num">Amount</th><th className="num">Balance</th></tr></thead>
          <tbody>
            {history?.items.map(h => (
              <tr key={h.id}>
                <td className="nowrap">{when(h.createdAt)}</td>
                <td>{h.description}</td>
                <td><Badge status={h.status} /></td>
                <td className={`num ${h.amount < 0 ? 'out' : 'in'}`}>{h.amount > 0 ? '+' : ''}{money(h.amount)}</td>
                <td className="num">{money(h.balanceAfter)}</td>
              </tr>
            ))}
            {history?.items.length === 0 && <tr><td colSpan={5} className="muted center">{account.status === 'Active' ? 'No activity yet. Make a pretend deposit to add money.' : 'No activity.'}</td></tr>}
          </tbody>
        </table>
      </div>
      <ConfirmDialog
        open={confirmClose}
        title={account.status === 'Pending' ? `Cancel new account ${account.accountNumber}?` : `Close account ${account.accountNumber}?`}
        confirmLabel={account.status === 'Pending' ? 'Cancel account' : 'Ask to close'}
        danger
        busy={busy}
        onConfirm={close}
        onCancel={() => setConfirmClose(false)}
      >
        <p>{account.status === 'Pending' ? 'Our team will stop reviewing it, and it will be listed as closed.' : "Our team will review your request. While it waits, the account can't send or receive money. Once closed it can't be reopened, but its history is kept."}</p>
      </ConfirmDialog>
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

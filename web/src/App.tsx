import { Navigate, NavLink, Route, Routes } from 'react-router-dom'
import { useAuth } from './auth'
import Login from './pages/Login'
import Accounts from './pages/Accounts'
import AccountHistory from './pages/AccountHistory'
import TransactionDetails from './pages/TransactionDetails'
import SendMoney from './pages/SendMoney'
import ReviewQueue from './pages/ReviewQueue'
import ReviewDetails from './pages/ReviewDetails'
import AuditLog from './pages/AuditLog'
import AdminAccounts from './pages/AdminAccounts'

export default function App() {
  const { user, loading, logout } = useAuth()
  if (loading) return <div className="center muted">Loading…</div>
  if (!user) return <Login />

  const isAdmin = user.role === 'Admin'
  return (
    <div className="shell">
      <header className="topbar">
        <div className="brand"><Logo /> Money Transfer</div>
        <nav>
          {isAdmin ? (
            <>
              <NavLink to="/admin/review">Review queue</NavLink>
              <NavLink to="/admin/accounts">Accounts</NavLink>
              <NavLink to="/admin/audit">Audit log</NavLink>
            </>
          ) : (
            <>
              <NavLink to="/accounts">My accounts</NavLink>
              <NavLink to="/send">Send money</NavLink>
            </>
          )}
        </nav>
        <div className="who">
          <span>{user.fullName}{isAdmin && <em className="role">Admin</em>}</span>
          <button className="link" onClick={logout}>Sign out</button>
        </div>
      </header>
      <main>
        <Routes>
          {isAdmin ? (
            <>
              <Route path="/admin/review" element={<ReviewQueue />} />
              <Route path="/admin/review/:id" element={<ReviewDetails />} />
              <Route path="/admin/accounts" element={<AdminAccounts />} />
              <Route path="/admin/audit" element={<AuditLog />} />
              <Route path="*" element={<Navigate to="/admin/review" replace />} />
            </>
          ) : (
            <>
              <Route path="/accounts" element={<Accounts />} />
              <Route path="/accounts/:id" element={<AccountHistory />} />
              <Route path="/accounts/:id/transactions/:transactionId" element={<TransactionDetails />} />
              <Route path="/send" element={<SendMoney />} />
              <Route path="*" element={<Navigate to="/accounts" replace />} />
            </>
          )}
        </Routes>
      </main>
      <footer className="foot muted">Portfolio demo. All people, accounts and money here are made up.</footer>
    </div>
  )
}

export function Logo() {
  return (
    <svg width="28" height="28" viewBox="0 0 32 32" aria-hidden="true">
      <rect width="32" height="32" rx="8" fill="currentColor" />
      <path d="M8 12h13l-4-4M24 20H11l4 4" fill="none" stroke="var(--bg)" strokeWidth="2.6" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}

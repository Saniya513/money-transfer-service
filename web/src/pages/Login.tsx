import { useState, type FormEvent } from 'react'
import { useAuth } from '../auth'
import { Logo } from '../App'
import ErrorNote from '../components/ErrorNote'

export default function Login() {
  const { login, register } = useAuth()
  const [mode, setMode] = useState<'signin' | 'register'>('signin')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [fullName, setFullName] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true); setError(null)
    try {
      if (mode === 'signin') await login(email, password)
      else await register(email, password, fullName)
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setBusy(false)
    }
  }

  const fillDemo = (who: string) => { setMode('signin'); setEmail(`${who}@example.com`); setPassword('Demo1234!') }

  return (
    <div className="auth">
      <section className="auth-card card">
        <div className="brand big"><Logo /> Money Transfer</div>
        <div className="tabs" role="tablist">
          <button role="tab" aria-selected={mode === 'signin'} onClick={() => setMode('signin')}>Sign in</button>
          <button role="tab" aria-selected={mode === 'register'} onClick={() => setMode('register')}>Register</button>
        </div>
        <form onSubmit={submit} className="stack">
          {mode === 'register' && (
            <label>Full name<input id="fullName" value={fullName} onChange={e => setFullName(e.target.value)} required maxLength={100} /></label>
          )}
          <label>Email<input id="email" type="email" autoComplete="email" value={email} onChange={e => setEmail(e.target.value)} required /></label>
          <label>Password
            <input id="password" type="password" autoComplete={mode === 'signin' ? 'current-password' : 'new-password'}
              value={password} onChange={e => setPassword(e.target.value)} required minLength={mode === 'register' ? 8 : 1} />
          </label>
          {mode === 'register' && <p className="hint">At least 8 characters, with a letter and a number.</p>}
          <ErrorNote error={error} />
          <button className="primary" disabled={busy}>{busy ? 'Please wait…' : mode === 'signin' ? 'Sign in' : 'Create account'}</button>
        </form>
      </section>
      <aside className="demo card">
        <h2>Try the demo</h2>
        <p className="muted">Made-up users, created when the app runs in demo mode.</p>
        <ul>
          <li><button className="link" onClick={() => fillDemo('alice')}>alice@example.com</button> customer with two accounts</li>
          <li><button className="link" onClick={() => fillDemo('bob')}>bob@example.com</button> customer</li>
          <li><button className="link" onClick={() => fillDemo('admin')}>admin@example.com</button> admin who reviews held transfers</li>
        </ul>
        <p className="muted">Password for all three: <code>Demo1234!</code></p>
      </aside>
    </div>
  )
}

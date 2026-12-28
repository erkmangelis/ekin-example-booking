import { useState } from 'react';
import { api, ApiError, demoSession, setToken } from '../lib/api';
import { linkHandler } from '../lib/router';

/** The owner's sign-in. In the demo, the sample owner's details are shown and filled in with one click. */
export function SignIn({ onSignedIn }: { onSignedIn: () => void }) {
  const demo = demoSession();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const signIn = async (address: string, secret: string) => {
    setBusy(true);
    setError(null);
    try {
      const result = await api<{ accessToken: string }>('/v1/auth/login', { method: 'POST', json: { email: address, password: secret } });
      setToken(result.accessToken);
      onSignedIn();
    } catch (e) {
      const apiError = e as ApiError;
      setError(apiError.status === 401 ? 'That email and password do not match.' : apiError.message);
      setBusy(false);
    }
  };

  return (
    <div className="signin">
      <div className="signin-card card">
        <a href="/" onClick={linkHandler('/')} className="signin-brand"><img src="/favicon.svg" alt="" width="40" height="40" /></a>
        <h1>Owner sign in</h1>
        <p className="muted">Manage your diary, services and opening hours.</p>
        {demo && (
          <div className="signin-demo">
            <p className="small">This demo has a sample owner account.</p>
            <button type="button" className="btn primary block" disabled={busy} onClick={() => signIn(demo.ownerEmail, demo.ownerPassword)}>
              {busy ? <span className="spinner" /> : null} Sign in as the sample owner
            </button>
            <p className="small faint">{demo.ownerEmail} · {demo.ownerPassword}</p>
          </div>
        )}
        <form className="stack" onSubmit={(e) => { e.preventDefault(); void signIn(email, password); }}>
          <label className="field"><span>Email</span><input className="input" type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} required /></label>
          <label className="field"><span>Password</span><input className="input" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required /></label>
          {error && <div className="notice error" role="alert">{error}</div>}
          <button type="submit" className={demo ? 'btn block' : 'btn primary block'} disabled={busy || !email || !password}>Sign in</button>
        </form>
        <a href="/" onClick={linkHandler('/')} className="small">← Back to the booking page</a>
      </div>
    </div>
  );
}

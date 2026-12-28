import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react';
import { api, onSignOut, setToken, token } from '../lib/api';
import { linkHandler, navigate } from '../lib/router';
import type { Service, Settings, Staff } from '../lib/types';
import { Calendar, LogOut, Scissors, Settings as SettingsIcon, Users } from '../ui/Icons';
import { CalendarPage } from './CalendarPage';
import { ServicesPage } from './ServicesPage';
import { SettingsPage } from './SettingsPage';
import { SignIn } from './SignIn';
import { TeamPage } from './TeamPage';
import './owner.css';

interface OwnerData {
  settings: Settings;
  staff: Staff[];
  services: Service[];
  reload: () => Promise<void>;
}

const OwnerContext = createContext<OwnerData | null>(null);
export const useOwner = () => useContext(OwnerContext)!;

const NAV = [
  { to: '/owner', label: 'Calendar', icon: <Calendar /> },
  { to: '/owner/services', label: 'Services', icon: <Scissors /> },
  { to: '/owner/team', label: 'Team and hours', icon: <Users /> },
  { to: '/owner/settings', label: 'Settings', icon: <SettingsIcon /> },
];

export function OwnerApp({ path }: { path: string }) {
  const [signedIn, setSignedIn] = useState(() => token() !== null);
  const [data, setData] = useState<Omit<OwnerData, 'reload'> | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => { onSignOut(() => setSignedIn(false)); }, []);

  const reload = useCallback(async () => {
    try {
      const [settings, staff, services] = await Promise.all([
        api<Settings>('/v1/owner/settings'),
        api<Staff[]>('/v1/owner/staff'),
        api<Service[]>('/v1/owner/services'),
      ]);
      setData({ settings, staff, services });
      setError(null);
    } catch (e) {
      setError((e as Error).message);
    }
  }, []);

  useEffect(() => {
    if (signedIn) void reload();
  }, [signedIn, reload]);

  if (!signedIn) return <SignIn onSignedIn={() => setSignedIn(true)} />;

  const signOut = async () => {
    try { await api('/v1/auth/logout', { method: 'POST' }); } catch { /* the token goes either way */ }
    setToken(null);
    setSignedIn(false);
    setData(null);
    navigate('/owner');
  };

  let page: ReactNode;
  if (path === '/owner/services') page = <ServicesPage />;
  else if (path === '/owner/team') page = <TeamPage />;
  else if (path === '/owner/settings') page = <SettingsPage />;
  else page = <CalendarPage />;

  return (
    <div className="owner">
      <aside className="owner-nav" aria-label="Owner">
        <a className="owner-brand" href="/" onClick={linkHandler('/')} title="Open the booking page">
          <img src="/favicon.svg" alt="" width="30" height="30" />
          <span>{data?.settings.name ?? '…'}</span>
        </a>
        <nav>
          {NAV.map((item) => (
            <a key={item.to} href={item.to} onClick={linkHandler(item.to)} className={path === item.to || (item.to === '/owner' && path === '/owner/') ? 'active' : ''} aria-current={path === item.to ? 'page' : undefined}>
              {item.icon}<span>{item.label}</span>
            </a>
          ))}
        </nav>
        <button type="button" className="owner-signout" onClick={signOut}><LogOut /><span>Sign out</span></button>
      </aside>
      <main className="owner-main" id="main">
        {error && <div className="notice error" role="alert">{error}</div>}
        {data ? <OwnerContext.Provider value={{ ...data, reload }}>{page}</OwnerContext.Provider> : !error && <div className="skeleton" style={{ height: 480 }} />}
      </main>
    </div>
  );
}

export function PageHead({ title, subtitle, actions }: { title: string; subtitle?: string; actions?: ReactNode }) {
  return (
    <div className="page-head">
      <div>
        <h1>{title}</h1>
        {subtitle && <p className="muted">{subtitle}</p>}
      </div>
      {actions && <div className="row wrap">{actions}</div>}
    </div>
  );
}

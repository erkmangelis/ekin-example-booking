import { useState } from 'react';
import { api, ApiError } from '../lib/api';
import type { Settings } from '../lib/types';
import { useToast } from '../ui/Toast';
import { PageHead, useOwner } from './OwnerApp';

const ZONES = ['Europe/London', 'Europe/Dublin', 'Europe/Lisbon', 'Europe/Paris', 'Europe/Berlin', 'Europe/Amsterdam', 'Europe/Madrid', 'Europe/Rome', 'Europe/Istanbul', 'America/New_York', 'America/Chicago', 'America/Los_Angeles', 'Asia/Dubai', 'Asia/Singapore', 'Australia/Sydney'];

export function SettingsPage() {
  const { settings, reload } = useOwner();
  const toast = useToast();
  const [form, setForm] = useState<Settings>(settings);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const text = (field: keyof Settings) => ({ value: (form[field] ?? '') as string, onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setForm({ ...form, [field]: e.target.value }) });
  const num = (field: keyof Settings) => ({ value: form[field] as number, onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setForm({ ...form, [field]: Number(e.target.value) }) });

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await api('/v1/owner/settings', { method: 'PUT', json: { ...form, tagline: form.tagline || null, address: form.address || null, phone: form.phone || null, contactEmail: form.contactEmail || null } });
      await reload();
      toast('Settings saved');
    } catch (e) {
      setError((e as ApiError).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="stack settings" style={{ '--gap': '18px' } as React.CSSProperties} onSubmit={save}>
      <PageHead title="Settings" subtitle="Your business details and the rules for online booking." actions={<button type="submit" className="btn primary" disabled={busy}>{busy && <span className="spinner" />} Save changes</button>} />
      {error && <div className="notice error" role="alert">{error}</div>}
      <section className="card pad stack" style={{ '--gap': '14px' } as React.CSSProperties}>
        <h2>Business</h2>
        <div className="grid-2">
          <label className="field"><span>Name</span><input className="input" required {...text('name')} /></label>
          <label className="field"><span>Tagline</span><input className="input" {...text('tagline')} /></label>
          <label className="field"><span>Address</span><input className="input" {...text('address')} /></label>
          <label className="field"><span>Phone</span><input className="input" type="tel" {...text('phone')} /></label>
          <label className="field"><span>Contact email</span><input className="input" type="email" {...text('contactEmail')} /></label>
          <div className="grid-2">
            <label className="field"><span>Time zone</span><select className="select" {...text('timeZone')}>{[...new Set([form.timeZone, ...ZONES])].map((z) => <option key={z}>{z}</option>)}</select></label>
            <label className="field"><span>Currency</span><select className="select" {...text('currency')}>{['GBP', 'EUR', 'USD', 'TRY', 'AUD', 'CAD', 'CHF'].map((c) => <option key={c}>{c}</option>)}</select></label>
          </div>
        </div>
      </section>
      <section className="card pad stack" style={{ '--gap': '14px' } as React.CSSProperties}>
        <h2>Online booking</h2>
        <div className="grid-3">
          <label className="field"><span>Times start every</span><select className="select" {...num('slotStepMinutes')}>{[5, 10, 15, 20, 30, 60].map((m) => <option key={m} value={m}>{m} minutes</option>)}</select></label>
          <label className="field"><span>Earliest booking</span><select className="select" {...num('minNoticeMinutes')}>{[[0, 'Any time'], [30, '30 minutes ahead'], [60, '1 hour ahead'], [120, '2 hours ahead'], [240, '4 hours ahead'], [1440, '1 day ahead'], [2880, '2 days ahead']].map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></label>
          <label className="field"><span>Latest booking <span className="hint">days ahead</span></span><input className="input" type="number" min={1} max={365} {...num('maxDaysAhead')} /></label>
          <label className="field"><span>Online cancellation until <span className="hint">hours before</span></span><input className="input" type="number" min={0} max={168} {...num('cancellationCutoffHours')} /></label>
          <label className="field"><span>Reminder email <span className="hint">hours before</span></span><input className="input" type="number" min={1} max={168} {...num('reminderLeadHours')} /></label>
        </div>
      </section>
    </form>
  );
}

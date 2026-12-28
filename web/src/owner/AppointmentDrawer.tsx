import { useState } from 'react';
import { api, ApiError } from '../lib/api';
import { dateTime, duration, longDate, money, time } from '../lib/format';
import type { Appointment } from '../lib/types';
import { Dialog } from '../ui/Dialog';
import { Mail, Phone } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { useOwner } from './OwnerApp';

const STATUS: Record<Appointment['status'], [string, string]> = {
  Confirmed: ['Confirmed', 'badge ok'],
  Cancelled: ['Cancelled', 'badge danger'],
  NoShow: ['No-show', 'badge warn'],
};

export function AppointmentDrawer({ appointment: a, onClose, onChanged }: { appointment: Appointment; onClose: () => void; onChanged: (a: Appointment) => void }) {
  const { settings } = useOwner();
  const zone = settings.timeZone;
  const toast = useToast();
  const [confirm, setConfirm] = useState<'cancel' | 'erase' | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const started = new Date(a.start) <= new Date();
  const minutes = (new Date(a.end).getTime() - new Date(a.start).getTime()) / 60_000;

  const act = async (run: () => Promise<void>) => {
    setBusy(true);
    setError(null);
    try { await run(); } catch (e) { setError((e as ApiError).message); } finally { setBusy(false); setConfirm(null); }
  };

  const change = (path: string, message: string) => act(async () => {
    onChanged(await api<Appointment>(`/v1/owner/appointments/${a.id}/${path}`, { method: 'POST' }));
    toast(message);
  });

  const exportData = () => act(async () => {
    const data = await api<unknown>('/v1/owner/customers/export', { method: 'POST', json: { email: a.customerEmail } });
    const url = URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = `customer-${a.customerEmail}.json`;
    link.click();
    URL.revokeObjectURL(url);
  });

  const erase = () => act(async () => {
    const result = await api<{ appointments: number }>('/v1/owner/customers/erase', { method: 'POST', json: { email: a.customerEmail } });
    toast(`Personal data removed from ${result.appointments} ${result.appointments === 1 ? 'appointment' : 'appointments'}`);
    onChanged(await api<Appointment>(`/v1/owner/appointments/${a.id}`));
  });

  return (
    <Dialog
      title={a.customerName}
      onClose={onClose}
      drawer
      footer={a.status === 'Confirmed' && (
        confirm === 'cancel' ? (
          <>
            <span className="grow small">Cancel and email the customer{a.customerEmail ? '' : ' (no email on file)'}?</span>
            <button type="button" className="btn" onClick={() => setConfirm(null)} disabled={busy}>Keep</button>
            <button type="button" className="btn primary" onClick={() => change('cancel', 'Appointment cancelled')} disabled={busy}>Cancel appointment</button>
          </>
        ) : (
          <>
            {started && <button type="button" className="btn" onClick={() => change('no-show', 'Marked as no-show')} disabled={busy}>Mark no-show</button>}
            <button type="button" className="btn danger" onClick={() => setConfirm('cancel')} disabled={busy}>Cancel appointment</button>
          </>
        )
      )}
    >
      <div className="stack" style={{ '--gap': '20px' } as React.CSSProperties}>
        <div className="row wrap">
          <span className={STATUS[a.status][1]}>{STATUS[a.status][0]}</span>
          <span className="badge">{a.source === 'Online' ? 'Booked online' : 'Booked by you'}</span>
          <span className="badge tabular">{a.reference}</span>
        </div>
        {error && <div className="notice error" role="alert">{error}</div>}

        <dl className="facts">
          <div><dt>When</dt><dd>{longDate(a.start, zone)}<br /><span className="tabular">{time(a.start, zone)} – {time(a.end, zone)}</span> <span className="muted">({duration(minutes)})</span></dd></div>
          <div><dt>Service</dt><dd>{a.serviceName} · {money(a.priceMinor, settings.currency)}</dd></div>
          <div><dt>With</dt><dd className="row" style={{ '--gap': '8px' } as React.CSSProperties}><span className="dot" style={{ background: `var(--staff-${a.staffColor})` }} />{a.staffName}</dd></div>
        </dl>

        <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
          <h3 className="section-label">Customer</h3>
          {a.customerEmail ? <a className="contact" href={`mailto:${a.customerEmail}`}><Mail /> {a.customerEmail}</a> : <span className="muted small">No email</span>}
          {a.customerPhone && <a className="contact" href={`tel:${a.customerPhone.replace(/\s/g, '')}`}><Phone /> {a.customerPhone}</a>}
          {a.customerNote && <blockquote className="note">{a.customerNote}</blockquote>}
        </section>

        {a.customerEmail && (
          <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
            <h3 className="section-label">Emails</h3>
            <ul className="timeline">
              <li>Booked {dateTime(a.createdAt, zone)}</li>
              <li>{a.confirmationSentAt ? `Confirmation sent ${dateTime(a.confirmationSentAt, zone)}` : 'Confirmation not sent yet'}</li>
              {a.status === 'Confirmed' && <li>{a.reminderSentAt ? `Reminder sent ${dateTime(a.reminderSentAt, zone)}` : `Reminder goes ${settings.reminderLeadHours} h before`}</li>}
              {a.cancelledAt && <li>Cancelled {dateTime(a.cancelledAt, zone)}</li>}
            </ul>
          </section>
        )}

        {a.customerEmail && (
          <section className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
            <h3 className="section-label">Customer data</h3>
            <p className="small muted">For data requests under GDPR or KVKK: download everything stored about this customer, or remove their personal details from every appointment.</p>
            {confirm === 'erase' ? (
              <div className="notice warn stack">
                <span>Remove {a.customerEmail}'s name, email, phone and notes from all their appointments? This can't be undone.</span>
                <div className="row"><button type="button" className="btn small" onClick={() => setConfirm(null)}>Keep</button><button type="button" className="btn small danger" onClick={erase} disabled={busy}>Remove data</button></div>
              </div>
            ) : (
              <div className="row wrap">
                <button type="button" className="btn small" onClick={exportData} disabled={busy}>Download data</button>
                <button type="button" className="btn small danger" onClick={() => setConfirm('erase')} disabled={busy}>Erase customer</button>
              </div>
            )}
          </section>
        )}
      </div>
    </Dialog>
  );
}

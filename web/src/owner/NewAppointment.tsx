import { useMemo, useState } from 'react';
import { api, ApiError, idempotencyKey } from '../lib/api';
import { duration, money, zonedToIso } from '../lib/format';
import type { Appointment } from '../lib/types';
import { Dialog } from '../ui/Dialog';
import { useToast } from '../ui/Toast';
import { useOwner } from './OwnerApp';

export interface Draft { day: string; time?: string; staffId?: string }

/** A booking the owner makes for a phone call or a walk-in: any time, as long as the person is free. */
export function NewAppointment({ draft, onClose, onCreated }: { draft: Draft; onClose: () => void; onCreated: (a: Appointment) => void }) {
  const { settings, services, staff } = useOwner();
  const toast = useToast();
  const active = services.filter((s) => s.isActive);
  const [serviceId, setServiceId] = useState(() => active.find((s) => !draft.staffId || s.staffIds.includes(draft.staffId))?.id ?? '');
  const service = active.find((s) => s.id === serviceId);
  const people = useMemo(() => staff.filter((p) => p.isActive && service?.staffIds.includes(p.id)), [staff, service]);
  const [staffId, setStaffId] = useState(draft.staffId ?? '');
  const [form, setForm] = useState({ day: draft.day, time: draft.time ?? '10:00', name: '', email: '', phone: '', note: '' });
  const [error, setError] = useState<ApiError | null>(null);
  const [busy, setBusy] = useState(false);
  const [key] = useState(idempotencyKey);
  const chosenStaff = people.some((p) => p.id === staffId) ? staffId : people[0]?.id ?? '';
  const set = (field: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: e.target.value });

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const created = await api<Appointment>('/v1/owner/appointments', {
        method: 'POST',
        headers: { 'Idempotency-Key': key },
        json: {
          serviceId, staffId: chosenStaff, start: zonedToIso(form.day, form.time, settings.timeZone),
          name: form.name, email: form.email || null, phone: form.phone || null, note: form.note || null,
        },
      });
      toast(`Booked ${created.customerName}`);
      onCreated(created);
    } catch (e) {
      setError(e as ApiError);
      setBusy(false);
    }
  };

  return (
    <Dialog
      title="New booking"
      onClose={onClose}
      footer={<>
        <button type="button" className="btn" onClick={onClose}>Cancel</button>
        <button type="submit" form="new-appointment" className="btn primary" disabled={busy || !serviceId || !chosenStaff || form.name.trim().length < 2}>{busy && <span className="spinner" />} Book</button>
      </>}
    >
      <form id="new-appointment" className="stack" style={{ '--gap': '14px' } as React.CSSProperties} onSubmit={submit}>
        {error && <div className="notice error" role="alert">{error.message}</div>}
        <label className="field">
          <span>Service</span>
          <select className="select" value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
            {active.map((s) => <option key={s.id} value={s.id}>{s.name} · {duration(s.durationMinutes)} · {money(s.priceMinor, settings.currency)}</option>)}
          </select>
        </label>
        <label className="field">
          <span>With</span>
          <select className="select" value={chosenStaff} onChange={(e) => setStaffId(e.target.value)}>
            {people.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
        <div className="grid-2">
          <label className="field"><span>Date</span><input className="input" type="date" value={form.day} onChange={set('day')} required /></label>
          <label className="field"><span>Time</span><input className="input" type="time" step={300} value={form.time} onChange={set('time')} required /></label>
        </div>
        <p className="small muted">Bookings you add can be outside opening hours, but never on top of another appointment.</p>
        <label className="field"><span>Customer name</span><input className="input" value={form.name} onChange={set('name')} required autoComplete="off" /></label>
        <div className="grid-2">
          <label className="field"><span>Email <span className="hint">for confirmation and reminder</span></span><input className="input" type="email" value={form.email} onChange={set('email')} autoComplete="off" /></label>
          <label className="field"><span>Phone</span><input className="input" type="tel" value={form.phone} onChange={set('phone')} autoComplete="off" /></label>
        </div>
        <label className="field"><span>Note</span><textarea className="textarea" value={form.note} onChange={set('note')} maxLength={500} /></label>
      </form>
    </Dialog>
  );
}

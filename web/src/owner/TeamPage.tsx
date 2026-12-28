import { useState } from 'react';
import { api, ApiError } from '../lib/api';
import { dayLabel, dayOf, initials } from '../lib/format';
import type { Day, Hours, Staff, TimeOff } from '../lib/types';
import { useAsync } from '../lib/useAsync';
import { Dialog } from '../ui/Dialog';
import { Plus, Trash } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { PageHead, useOwner } from './OwnerApp';

const DAYS: Day[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
const COLORS = ['sage', 'plum', 'amber', 'sky', 'rose', 'slate'];
const hhmm = (value: string) => value.slice(0, 5);
/** 09:00 as 9, 09:30 as 9:30: short enough for the week strip. */
const short = (value: string) => { const [h, m] = hhmm(value).split(':'); return m === '00' ? String(Number(h)) : `${Number(h)}:${m}`; };

function summary(hours: Hours[]): string {
  const open = DAYS.filter((d) => hours.some((h) => h.day === d));
  if (open.length === 0) return 'No hours set';
  return open.map((d) => d.slice(0, 3)).join(', ');
}

export function TeamPage() {
  const { staff } = useOwner();
  const [editing, setEditing] = useState<Staff | 'new' | null>(null);

  return (
    <div className="stack" style={{ '--gap': '24px' } as React.CSSProperties}>
      <PageHead title="Team and hours" subtitle="Who works when. Customers only see free times inside these hours." actions={<button type="button" className="btn primary" onClick={() => setEditing('new')}><Plus /> Add person</button>} />
      <div className="team-grid">
        {staff.map((s) => (
          <button key={s.id} type="button" className={`card team-card ${s.isActive ? '' : 'inactive'}`} onClick={() => setEditing(s)}>
            <span className="row">
              <span className="avatar" style={{ background: `var(--staff-${s.color})`, color: 'white' }}>{initials(s.name)}</span>
              <span className="grow"><strong>{s.name}</strong><span className="cell-sub">{s.title ?? ''}</span></span>
              {!s.isActive && <span className="badge">Hidden</span>}
            </span>
            <span className="week-strip" aria-label={`Works ${summary(s.hours)}`}>
              {DAYS.map((d) => {
                const list = s.hours.filter((h) => h.day === d);
                return (
                  <span key={d} className={list.length ? 'on' : ''}>
                    <span className="week-day">{d.slice(0, 1)}</span>
                    <span className="week-hours">{list.length ? `${short(list[0]!.start)}–${short(list[list.length - 1]!.end)}` : 'Off'}</span>
                  </span>
                );
              })}
            </span>
          </button>
        ))}
      </div>
      <TimeOffSection />
      {editing && <StaffDialog person={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  );
}

interface DayHours { open: boolean; first: [string, string]; second: [string, string] | null }

function toEditor(hours: Hours[]): Record<Day, DayHours> {
  return Object.fromEntries(DAYS.map((d) => {
    const list = hours.filter((h) => h.day === d).sort((a, b) => a.start.localeCompare(b.start));
    return [d, {
      open: list.length > 0,
      first: list[0] ? [hhmm(list[0].start), hhmm(list[0].end)] : ['09:00', '17:00'],
      second: list[1] ? [hhmm(list[1].start), hhmm(list[1].end)] : null,
    }];
  })) as Record<Day, DayHours>;
}

function StaffDialog({ person, onClose }: { person: Staff | null; onClose: () => void }) {
  const { services, reload } = useOwner();
  const toast = useToast();
  const [form, setForm] = useState({
    name: person?.name ?? '', title: person?.title ?? '', color: person?.color ?? COLORS[0]!, isActive: person?.isActive ?? true,
    serviceIds: person?.serviceIds ?? [],
  });
  const [week, setWeek] = useState(() => toEditor(person?.hours ?? []));
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const setDay = (d: Day, value: Partial<DayHours>) => setWeek({ ...week, [d]: { ...week[d], ...value } });

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    const hours = DAYS.flatMap((d) => {
      const h = week[d];
      if (!h.open) return [];
      return [h.first, h.second].filter((x): x is [string, string] => x !== null).map(([start, end]) => ({ day: d, start, end }));
    });
    try {
      await api(person ? `/v1/owner/staff/${person.id}` : '/v1/owner/staff', {
        method: person ? 'PUT' : 'POST',
        json: { ...form, title: form.title || null, sortOrder: person?.sortOrder ?? 100, hours },
      });
      await reload();
      toast(person ? 'Saved' : `${form.name} added`);
      onClose();
    } catch (e) {
      setError((e as ApiError).message);
      setBusy(false);
    }
  };

  return (
    <Dialog
      title={person ? person.name : 'Add person'}
      onClose={onClose}
      footer={<>
        <button type="button" className="btn" onClick={onClose}>Cancel</button>
        <button type="submit" form="staff-form" className="btn primary" disabled={busy || form.name.trim().length < 2}>{busy && <span className="spinner" />} Save</button>
      </>}
    >
      <form id="staff-form" className="stack" style={{ '--gap': '16px' } as React.CSSProperties} onSubmit={save}>
        {error && <div className="notice error" role="alert">{error}</div>}
        <div className="grid-2">
          <label className="field"><span>Name</span><input className="input" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required /></label>
          <label className="field"><span>Title</span><input className="input" value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} placeholder="Stylist" /></label>
        </div>
        <fieldset className="fieldset">
          <legend>Calendar colour</legend>
          <div className="row">
            {COLORS.map((c) => (
              <label key={c} className="swatch" style={{ background: `var(--staff-${c})` }}>
                <input type="radio" name="color" className="sr-only" checked={form.color === c} onChange={() => setForm({ ...form, color: c })} />
                <span className="sr-only">{c}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <fieldset className="fieldset">
          <legend>Weekly hours</legend>
          <div className="hours-editor">
            {DAYS.map((d) => {
              const h = week[d];
              return (
                <div key={d} className="hours-row">
                  <label className="check hours-day"><input type="checkbox" checked={h.open} onChange={(e) => setDay(d, { open: e.target.checked })} /> {d.slice(0, 3)}</label>
                  {h.open ? (
                    <div className="hours-times">
                      <TimeRange value={h.first} onChange={(first) => setDay(d, { first })} label={`${d} hours`} />
                      {h.second ? (
                        <>
                          <TimeRange value={h.second} onChange={(second) => setDay(d, { second })} label={`${d} after the break`} />
                          <button type="button" className="btn ghost small" onClick={() => setDay(d, { second: null })}>Remove break</button>
                        </>
                      ) : (
                        <button type="button" className="btn ghost small" onClick={() => setDay(d, { first: [h.first[0], '12:30'], second: ['13:30', h.first[1]] })}>Add break</button>
                      )}
                    </div>
                  ) : <span className="faint small">Day off</span>}
                </div>
              );
            })}
          </div>
        </fieldset>
        <fieldset className="fieldset">
          <legend>Services</legend>
          <div className="row wrap">
            {services.map((s) => (
              <label key={s.id} className="check">
                <input type="checkbox" checked={form.serviceIds.includes(s.id)} onChange={(e) => setForm({ ...form, serviceIds: e.target.checked ? [...form.serviceIds, s.id] : form.serviceIds.filter((id) => id !== s.id) })} />
                {s.name}
              </label>
            ))}
          </div>
        </fieldset>
        <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} /> Customers can book with this person</label>
      </form>
    </Dialog>
  );
}

function TimeRange({ value, onChange, label }: { value: [string, string]; onChange: (v: [string, string]) => void; label: string }) {
  return (
    <span className="time-range">
      <input className="input" type="time" step={900} value={value[0]} onChange={(e) => onChange([e.target.value, value[1]])} aria-label={`${label}, start`} />
      <span className="faint">–</span>
      <input className="input" type="time" step={900} value={value[1]} onChange={(e) => onChange([value[0], e.target.value])} aria-label={`${label}, end`} />
    </span>
  );
}

function TimeOffSection() {
  const { staff, settings } = useOwner();
  const toast = useToast();
  const list = useAsync(() => api<TimeOff[]>('/v1/owner/time-off'), []);
  const [adding, setAdding] = useState(false);
  const today = dayOf(new Date(), settings.timeZone);
  const [form, setForm] = useState({ staffId: '', firstDay: today, lastDay: today, reason: '' });
  const [error, setError] = useState<string | null>(null);

  const add = async (event: React.FormEvent) => {
    event.preventDefault();
    setError(null);
    try {
      await api('/v1/owner/time-off', { method: 'POST', json: { staffId: form.staffId || null, firstDay: form.firstDay, lastDay: form.lastDay < form.firstDay ? form.firstDay : form.lastDay, reason: form.reason || null } });
      setAdding(false);
      toast('Days off added');
      list.reload();
    } catch (e) {
      setError((e as ApiError).message);
    }
  };

  const remove = async (id: string) => {
    await api(`/v1/owner/time-off/${id}`, { method: 'DELETE' });
    toast('Removed');
    list.reload();
  };

  const range = (t: TimeOff) => t.firstDay === t.lastDay ? dayLabel(t.firstDay, { weekday: 'short', day: 'numeric', month: 'short' }) : `${dayLabel(t.firstDay, { day: 'numeric', month: 'short' })} – ${dayLabel(t.lastDay, { day: 'numeric', month: 'short' })}`;

  return (
    <section className="stack" style={{ '--gap': '12px' } as React.CSSProperties}>
      <div className="row spread">
        <div><h2>Days off and closures</h2><p className="muted small">Nobody can book on these days. Existing bookings stay; move or cancel them yourself.</p></div>
        {!adding && <button type="button" className="btn" onClick={() => setAdding(true)}><Plus /> Add days off</button>}
      </div>
      {adding && (
        <form className="card pad stack" onSubmit={add}>
          {error && <div className="notice error">{error}</div>}
          <div className="grid-4">
            <label className="field"><span>Who</span>
              <select className="select" value={form.staffId} onChange={(e) => setForm({ ...form, staffId: e.target.value })}>
                <option value="">Whole business</option>
                {staff.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
              </select>
            </label>
            <label className="field"><span>From</span><input className="input" type="date" min={today} value={form.firstDay} onChange={(e) => setForm({ ...form, firstDay: e.target.value })} /></label>
            <label className="field"><span>To</span><input className="input" type="date" min={form.firstDay} value={form.lastDay} onChange={(e) => setForm({ ...form, lastDay: e.target.value })} /></label>
            <label className="field"><span>Reason</span><input className="input" value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} placeholder="Holiday" /></label>
          </div>
          <div className="row" style={{ justifyContent: 'flex-end' }}>
            <button type="button" className="btn" onClick={() => setAdding(false)}>Cancel</button>
            <button type="submit" className="btn primary">Add</button>
          </div>
        </form>
      )}
      {list.data && list.data.length === 0 && !adding && <div className="card empty"><strong>No days off planned</strong>Add holidays and closures so customers can't book them.</div>}
      {list.data && list.data.length > 0 && (
        <ul className="card list">
          {list.data.map((t) => {
            const who = staff.find((s) => s.id === t.staffId);
            return (
              <li key={t.id} className="row">
                <span className="dot" style={{ background: who ? `var(--staff-${who.color})` : 'var(--text)' }} />
                <span className="grow"><strong>{range(t)}</strong><span className="cell-sub">{who?.name ?? 'Whole business'}{t.reason ? ` · ${t.reason}` : ''}</span></span>
                <button type="button" className="btn ghost icon-btn" onClick={() => remove(t.id)} aria-label={`Remove ${range(t)}`}><Trash /></button>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}

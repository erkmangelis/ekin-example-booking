import { useEffect, useMemo, useState } from 'react';
import { api } from '../lib/api';
import { addDays, dayLabel, dayOf, minutesOfDay, money, startOfWeek, time } from '../lib/format';
import type { Appointment, Staff } from '../lib/types';
import { useAsync } from '../lib/useAsync';
import { ChevronLeft, ChevronRight, Plus } from '../ui/Icons';
import { AppointmentDrawer } from './AppointmentDrawer';
import { NewAppointment, type Draft } from './NewAppointment';
import { PageHead, useOwner } from './OwnerApp';

type View = 'day' | 'week';
const HOUR_PX = 56;

function useNarrow() {
  const [narrow, setNarrow] = useState(() => window.matchMedia('(max-width: 760px)').matches);
  useEffect(() => {
    const query = window.matchMedia('(max-width: 760px)');
    const update = () => setNarrow(query.matches);
    query.addEventListener('change', update);
    return () => query.removeEventListener('change', update);
  }, []);
  return narrow;
}

export function CalendarPage() {
  const { settings, staff } = useOwner();
  const zone = settings.timeZone;
  const today = dayOf(new Date(), zone);
  const narrow = useNarrow();
  const [view, setView] = useState<View>('week');
  const [day, setDay] = useState(today);
  const [hidden, setHidden] = useState<Set<string>>(new Set());
  const [showCancelled, setShowCancelled] = useState(false);
  const [open, setOpen] = useState<Appointment | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const effectiveView: View = narrow ? 'day' : view;

  const from = effectiveView === 'week' ? startOfWeek(day) : day;
  const to = effectiveView === 'week' ? addDays(from, 6) : day;
  const appointments = useAsync(() => api<Appointment[]>(`/v1/owner/appointments?from=${from}&to=${to}`), [from, to]);

  const activeStaff = staff.filter((s) => s.isActive);
  const visible = (appointments.data ?? []).filter((a) => !hidden.has(a.staffId) && (showCancelled || a.status !== 'Cancelled'));
  const days = effectiveView === 'week' ? Array.from({ length: 7 }, (_, i) => addDays(from, i)) : [day];

  // The hours shown: the earliest opening to the latest closing across the team, with a margin.
  const [startHour, endHour] = useMemo(() => {
    const hours = activeStaff.flatMap((s) => s.hours);
    if (hours.length === 0) return [8, 19];
    const first = Math.min(...hours.map((h) => Number(h.start.slice(0, 2))));
    const last = Math.max(...hours.map((h) => Math.ceil(Number(h.end.slice(0, 2)) + Number(h.end.slice(3, 5)) / 60)));
    return [Math.max(0, first - 1), Math.min(24, last + 1)];
  }, [activeStaff]);

  const stats = useMemo(() => {
    const confirmed = (appointments.data ?? []).filter((a) => a.status === 'Confirmed');
    return { count: confirmed.length, revenue: confirmed.reduce((sum, a) => sum + a.priceMinor, 0) };
  }, [appointments.data]);

  const label = effectiveView === 'week'
    ? `${dayLabel(from, { day: 'numeric', month: 'short' })} – ${dayLabel(to, { day: 'numeric', month: 'short', year: 'numeric' })}`
    : dayLabel(day, { weekday: 'long', day: 'numeric', month: 'long' });

  const step = (direction: number) => setDay(addDays(day, direction * (effectiveView === 'week' ? 7 : 1)));

  return (
    <div className="stack" style={{ '--gap': '18px' } as React.CSSProperties}>
      <PageHead
        title="Calendar"
        subtitle={appointments.data ? `${stats.count} confirmed ${stats.count === 1 ? 'appointment' : 'appointments'} · ${money(stats.revenue, settings.currency)} booked` : ' '}
        actions={<button type="button" className="btn primary" onClick={() => setDraft({ day: day < today ? today : day })}><Plus /> New booking</button>}
      />
      <div className="cal-toolbar">
        <div className="row">
          <button type="button" className="btn small" onClick={() => setDay(today)} disabled={day === today && effectiveView === 'day'}>Today</button>
          <div className="row" style={{ '--gap': '2px' } as React.CSSProperties}>
            <button type="button" className="btn ghost icon-btn" onClick={() => step(-1)} aria-label={effectiveView === 'week' ? 'Previous week' : 'Previous day'}><ChevronLeft /></button>
            <button type="button" className="btn ghost icon-btn" onClick={() => step(1)} aria-label={effectiveView === 'week' ? 'Next week' : 'Next day'}><ChevronRight /></button>
          </div>
          <h2 className="cal-label" aria-live="polite">{label}</h2>
        </div>
        <div className="row wrap">
          <div className="staff-filter" role="group" aria-label="Show team members">
            {activeStaff.map((s) => (
              <button key={s.id} type="button" className={hidden.has(s.id) ? 'staff-toggle off' : 'staff-toggle'} aria-pressed={!hidden.has(s.id)} onClick={() => { const next = new Set(hidden); if (next.has(s.id)) next.delete(s.id); else next.add(s.id); setHidden(next); }}>
                <span className="dot" style={{ background: `var(--staff-${s.color})` }} />{s.name.split(' ')[0]}
              </button>
            ))}
          </div>
          <label className="check small"><input type="checkbox" checked={showCancelled} onChange={(e) => setShowCancelled(e.target.checked)} /> Cancelled</label>
          {!narrow && (
            <div className="segmented" role="group" aria-label="View">
              <button type="button" aria-pressed={view === 'day'} onClick={() => setView('day')}>Day</button>
              <button type="button" aria-pressed={view === 'week'} onClick={() => setView('week')}>Week</button>
            </div>
          )}
        </div>
      </div>

      {appointments.error && <div className="notice error">{appointments.error.message}</div>}

      {narrow ? (
        <Agenda day={day} appointments={visible} loading={appointments.loading && !appointments.data} zone={zone} onOpen={setOpen} />
      ) : (
        <TimeGrid
          columns={effectiveView === 'week'
            ? days.map((d) => ({ key: d, day: d, title: dayLabel(d, { weekday: 'short' }), sub: dayLabel(d, { day: 'numeric' }), items: visible.filter((a) => dayOf(a.start, zone) === d) }))
            : activeStaff.filter((s) => !hidden.has(s.id)).map((s) => ({ key: s.id, day, staff: s, title: s.name, sub: s.title ?? '', items: visible.filter((a) => a.staffId === s.id) }))}
          today={today}
          zone={zone}
          startHour={startHour}
          endHour={endHour}
          loading={appointments.loading && !appointments.data}
          onOpen={setOpen}
          onEmpty={(d, minutes, staffId) => setDraft({ day: d, time: `${String(Math.floor(minutes / 60)).padStart(2, '0')}:${String(minutes % 60).padStart(2, '0')}`, staffId })}
        />
      )}

      {open && <AppointmentDrawer appointment={open} onClose={() => setOpen(null)} onChanged={(changed) => { setOpen(changed); appointments.reload(); }} />}
      {draft && <NewAppointment draft={draft} onClose={() => setDraft(null)} onCreated={(created) => { setDraft(null); setDay(dayOf(created.start, zone)); appointments.reload(); setOpen(created); }} />}
    </div>
  );
}

interface Column { key: string; day: string; staff?: Staff; title: string; sub: string; items: Appointment[] }

function TimeGrid({ columns, today, zone, startHour, endHour, loading, onOpen, onEmpty }: {
  columns: Column[]; today: string; zone: string; startHour: number; endHour: number; loading: boolean;
  onOpen: (a: Appointment) => void; onEmpty: (day: string, minutes: number, staffId?: string) => void;
}) {
  const hours = Array.from({ length: endHour - startHour }, (_, i) => startHour + i);
  const height = hours.length * HOUR_PX;
  const [now, setNow] = useState(() => new Date());
  useEffect(() => { const t = window.setInterval(() => setNow(new Date()), 60_000); return () => window.clearInterval(t); }, []);
  const nowMinutes = minutesOfDay(now.toISOString(), zone);

  return (
    <div className="card cal" style={{ '--cols': columns.length } as React.CSSProperties}>
      <div className="cal-head">
        <div />
        {columns.map((c) => (
          <div key={c.key} className={c.day === today && !c.staff ? 'cal-col-head today' : 'cal-col-head'}>
            {c.staff && <span className="dot" style={{ background: `var(--staff-${c.staff.color})` }} />}
            <span className="cal-col-title">{c.title}</span>
            <span className="cal-col-sub">{c.sub}</span>
          </div>
        ))}
      </div>
      <div className="cal-body" style={{ height }}>
        <div className="cal-hours">
          {hours.map((h) => <span key={h} style={{ top: (h - startHour) * HOUR_PX }}>{String(h).padStart(2, '0')}:00</span>)}
        </div>
        {columns.map((c) => (
          <div
            key={c.key}
            className="cal-col"
            onClick={(event) => {
              if (event.target !== event.currentTarget) return;
              const y = event.nativeEvent.offsetY;
              const minutes = Math.floor(((y / HOUR_PX) * 60 + startHour * 60) / 15) * 15;
              onEmpty(c.day, minutes, c.staff?.id);
            }}
            title="Click an empty time to book it"
          >
            {c.staff && closedStretches(c.staff, c.day, startHour, endHour).map(([from, to]) => (
              <span key={from} className="cal-closed" style={{ top: ((from - startHour * 60) / 60) * HOUR_PX, height: ((to - from) / 60) * HOUR_PX }} aria-hidden="true" />
            ))}
            {hours.map((h) => <span key={h} className="cal-line" style={{ top: (h - startHour) * HOUR_PX }} aria-hidden="true" />)}
            {c.day === today && nowMinutes >= startHour * 60 && nowMinutes <= endHour * 60 && (
              <span className="cal-now" style={{ top: ((nowMinutes - startHour * 60) / 60) * HOUR_PX }} aria-hidden="true" />
            )}
            {loading ? null : layout(c.items, zone).map(({ appointment: a, lane, lanes }) => {
              const top = ((minutesOfDay(a.start, zone) - startHour * 60) / 60) * HOUR_PX;
              const blockHeight = Math.max(22, ((new Date(a.end).getTime() - new Date(a.start).getTime()) / 3_600_000) * HOUR_PX - 2);
              return (
                <button
                  key={a.id}
                  type="button"
                  className={`appt ${a.status !== 'Confirmed' ? a.status.toLowerCase() : ''} ${blockHeight < 34 ? 'tight' : blockHeight < 54 ? 'short' : ''}`}
                  style={{ top, height: blockHeight, left: `calc(${(lane / lanes) * 100}% + 2px)`, width: `calc(${100 / lanes}% - 4px)`, '--c': `var(--staff-${a.staffColor})` } as React.CSSProperties}
                  onClick={() => onOpen(a)}
                  aria-label={`${time(a.start, zone)} ${a.customerName}, ${a.serviceName} with ${a.staffName}${a.status !== 'Confirmed' ? `, ${a.status}` : ''}`}
                >
                  <span className="appt-time tabular">{time(a.start, zone)}</span>
                  <span className="appt-name">{a.customerName}</span>
                  <span className="appt-service">{a.serviceName}</span>
                </button>
              );
            })}
          </div>
        ))}
      </div>
    </div>
  );
}

const WEEKDAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const toMinutes = (hhmm: string) => Number(hhmm.slice(0, 2)) * 60 + Number(hhmm.slice(3, 5));

/** The stretches of a day a person does not work, shaded on their column. */
function closedStretches(staff: Staff, day: string, startHour: number, endHour: number): [number, number][] {
  const weekday = WEEKDAYS[new Date(`${day}T12:00:00Z`).getUTCDay()];
  const open = staff.hours.filter((h) => h.day === weekday).map((h) => [toMinutes(h.start), toMinutes(h.end)] as [number, number]).sort((a, b) => a[0] - b[0]);
  const result: [number, number][] = [];
  let at = startHour * 60;
  for (const [from, to] of open) {
    if (from > at) result.push([at, from]);
    at = Math.max(at, to);
  }
  if (at < endHour * 60) result.push([at, endHour * 60]);
  return result;
}

/** Side-by-side lanes for appointments that overlap in one column. */
function layout(items: Appointment[], zone: string) {
  const sorted = [...items].sort((a, b) => a.start.localeCompare(b.start));
  const result: { appointment: Appointment; lane: number; lanes: number }[] = [];
  let cluster: { appointment: Appointment; lane: number }[] = [];
  let clusterEnd = 0;
  const laneEnds: number[] = [];
  const flush = () => {
    const lanes = Math.max(1, ...cluster.map((c) => c.lane + 1));
    cluster.forEach((c) => result.push({ ...c, lanes }));
    cluster = [];
    laneEnds.length = 0;
  };
  for (const appointment of sorted) {
    const start = minutesOfDay(appointment.start, zone);
    const end = start + (new Date(appointment.end).getTime() - new Date(appointment.start).getTime()) / 60_000;
    if (cluster.length && start >= clusterEnd) flush();
    let lane = laneEnds.findIndex((laneEnd) => laneEnd <= start);
    if (lane === -1) { lane = laneEnds.length; laneEnds.push(end); } else laneEnds[lane] = end;
    cluster.push({ appointment, lane });
    clusterEnd = Math.max(clusterEnd, end);
  }
  flush();
  return result;
}

function Agenda({ day, appointments, loading, zone, onOpen }: { day: string; appointments: Appointment[]; loading: boolean; zone: string; onOpen: (a: Appointment) => void }) {
  const items = appointments.filter((a) => dayOf(a.start, zone) === day);
  if (loading) return <div className="stack">{[0, 1, 2, 3].map((i) => <div key={i} className="skeleton" style={{ height: 64 }} />)}</div>;
  if (items.length === 0) return <div className="card empty"><strong>Nothing booked</strong>A free day. Tap “New booking” to add one.</div>;
  return (
    <ul className="agenda">
      {items.map((a) => (
        <li key={a.id}>
          <button type="button" className={`agenda-item ${a.status !== 'Confirmed' ? a.status.toLowerCase() : ''}`} style={{ '--c': `var(--staff-${a.staffColor})` } as React.CSSProperties} onClick={() => onOpen(a)}>
            <span className="agenda-time tabular">{time(a.start, zone)}<span className="faint">{time(a.end, zone)}</span></span>
            <span className="agenda-main"><strong>{a.customerName}</strong><span className="small muted">{a.serviceName} · {a.staffName}</span></span>
            {a.status !== 'Confirmed' && <span className="badge danger">{a.status === 'NoShow' ? 'No-show' : 'Cancelled'}</span>}
          </button>
        </li>
      ))}
    </ul>
  );
}

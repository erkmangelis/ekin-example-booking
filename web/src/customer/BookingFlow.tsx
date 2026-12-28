import { useEffect, useMemo, useState } from 'react';
import { api, ApiError, idempotencyKey } from '../lib/api';
import { addMonths, dayLabel, dayOf, duration, longDate, money, startOfMonth, time } from '../lib/format';
import { linkHandler, navigate } from '../lib/router';
import type { Business, CustomerBooking, PublicService, Slot } from '../lib/types';
import { useAsync } from '../lib/useAsync';
import { Calendar, Check, ChevronLeft, ChevronRight, Clock, MapPin, Phone, User } from '../ui/Icons';
import { downloadIcs } from './ics';
import './customer.css';

type Step = 'service' | 'time' | 'details' | 'done';

interface Choice {
  service?: PublicService;
  staffId: string | null;
  day?: string;
  slot?: Slot;
}

export function BookingFlow() {
  const business = useAsync(() => api<Business>('/v1/public/business'), []);
  const [step, setStep] = useState<Step>('service');
  const [choice, setChoice] = useState<Choice>({ staffId: null });
  const [booked, setBooked] = useState<{ booking: CustomerBooking; token: string } | null>(null);
  useEffect(() => { window.scrollTo({ top: 0 }); }, [step]);

  if (business.error) return <PageError message={business.error.message} onRetry={business.reload} />;
  if (!business.data) return <ShellSkeleton />;
  const b = business.data;

  return (
    <div className="shop">
      <ShopHeader business={b} />
      <main className="shop-main" id="main">
        {step !== 'done' && <Stepper step={step} onBack={(to) => setStep(to)} choice={choice} />}
        <div className={step === 'done' ? 'shop-grid single' : 'shop-grid'}>
          <section className="shop-step" aria-live="polite">
            {step === 'service' && (
              <ServiceStep
                business={b}
                choice={choice}
                onPick={(service, staffId) => {
                  setChoice({ service, staffId });
                  setStep('time');
                }}
              />
            )}
            {step === 'time' && choice.service && (
              <TimeStep
                business={b}
                choice={choice}
                onChange={setChoice}
                onPick={(day, slot) => {
                  setChoice({ ...choice, day, slot });
                  setStep('details');
                }}
              />
            )}
            {step === 'details' && choice.service && choice.slot && (
              <DetailsStep
                business={b}
                choice={choice}
                onTaken={() => { setChoice({ ...choice, slot: undefined }); setStep('time'); }}
                onBooked={(booking, token) => { setBooked({ booking, token }); setStep('done'); }}
              />
            )}
            {step === 'done' && booked && <Done business={b} booking={booked.booking} token={booked.token} onAgain={() => { setChoice({ staffId: null }); setBooked(null); setStep('service'); }} />}
          </section>
          {step !== 'done' && <Summary business={b} choice={choice} />}
        </div>
      </main>
      <ShopFooter business={b} />
    </div>
  );
}

export function ShopHeader({ business }: { business: Business | { name: string; tagline: string | null } }) {
  return (
    <header className="shop-header">
      <div className="shop-header-inner">
        <a href="/" className="shop-brand" onClick={linkHandler('/')}>
          <img src="/favicon.svg" alt="" width="34" height="34" />
          <span>
            <strong>{business.name}</strong>
            {business.tagline && <span className="shop-tagline">{business.tagline}</span>}
          </span>
        </a>
        <a href="/owner" className="btn ghost small" onClick={linkHandler('/owner')}>Owner sign in</a>
      </div>
    </header>
  );
}

export function ShopFooter({ business }: { business: Business }) {
  return (
    <footer className="shop-footer">
      <div className="shop-footer-inner">
        <strong>{business.name}</strong>
        {business.address && <span className="row"><MapPin /> {business.address}</span>}
        {business.phone && <a className="row" href={`tel:${business.phone.replace(/\s/g, '')}`}><Phone /> {business.phone}</a>}
      </div>
    </footer>
  );
}

const STEPS: { id: Step; label: string }[] = [
  { id: 'service', label: 'Service' },
  { id: 'time', label: 'Date and time' },
  { id: 'details', label: 'Your details' },
];

function Stepper({ step, onBack, choice }: { step: Step; onBack: (to: Step) => void; choice: Choice }) {
  const index = STEPS.findIndex((s) => s.id === step);
  return (
    <ol className="stepper" aria-label="Booking steps">
      {STEPS.map((s, i) => {
        const done = i < index;
        const reachable = done && (s.id !== 'time' || choice.service);
        return (
          <li key={s.id} className={i === index ? 'current' : done ? 'is-done' : ''} aria-current={i === index ? 'step' : undefined}>
            {reachable ? (
              <button type="button" onClick={() => onBack(s.id)}>
                <span className="stepper-dot"><Check /></span>
                {s.label}
              </button>
            ) : (
              <span><span className="stepper-dot">{i + 1}</span>{s.label}</span>
            )}
          </li>
        );
      })}
    </ol>
  );
}

function ServiceStep({ business, choice, onPick }: { business: Business; choice: Choice; onPick: (service: PublicService, staffId: string | null) => void }) {
  const [service, setService] = useState<PublicService | undefined>(choice.service);
  const staff = business.staff.filter((s) => service?.staffIds.includes(s.id));

  if (business.services.length === 0) {
    return <div className="card empty"><strong>Online booking isn't open yet</strong>Please call us to book.</div>;
  }

  return (
    <div className="stack" style={{ '--gap': '20px' } as React.CSSProperties}>
      <div>
        <h1>Book an appointment</h1>
        <p className="muted lead">Choose a service to see the free times.</p>
      </div>
      <div className="service-list" role="radiogroup" aria-label="Services">
        {business.services.map((s) => (
          <button
            key={s.id}
            type="button"
            role="radio"
            aria-checked={service?.id === s.id}
            className={service?.id === s.id ? 'service selected' : 'service'}
            onClick={() => (business.staff.filter((p) => s.staffIds.includes(p.id)).length > 1 ? setService(s) : onPick(s, null))}
          >
            <span className="service-main">
              <span className="service-name">{s.name}</span>
              {s.description && <span className="service-desc">{s.description}</span>}
            </span>
            <span className="service-meta">
              <span className="service-price">{money(s.priceMinor, business.currency)}</span>
              <span className="faint small row" style={{ '--gap': '4px' } as React.CSSProperties}><Clock /> {duration(s.durationMinutes)}</span>
            </span>
          </button>
        ))}
      </div>
      {service && staff.length > 1 && (
        <div className="card pad stack who">
          <h2>Who would you like?</h2>
          <div className="who-list">
            <button type="button" className="who-option" onClick={() => onPick(service, null)}>
              <span className="avatar any"><User /></span>
              <span><strong>Anyone available</strong><span className="small muted">The most free times</span></span>
            </button>
            {staff.map((person) => (
              <button key={person.id} type="button" className="who-option" onClick={() => onPick(service, person.id)}>
                <span className="avatar">{person.name.split(' ').map((p) => p[0]).join('')}</span>
                <span><strong>{person.name}</strong>{person.title && <span className="small muted">{person.title}</span>}</span>
              </button>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}

function TimeStep({ business, choice, onChange, onPick }: { business: Business; choice: Choice; onChange: (c: Choice) => void; onPick: (day: string, slot: Slot) => void }) {
  const zone = business.timeZone;
  const today = dayOf(new Date(), zone);
  const lastDay = useMemo(() => {
    const d = new Date(`${today}T12:00:00Z`);
    d.setUTCDate(d.getUTCDate() + business.maxDaysAhead);
    return d.toISOString().slice(0, 10);
  }, [today, business.maxDaysAhead]);
  const [month, setMonth] = useState(startOfMonth(choice.day ?? today));
  const service = choice.service!;
  const staffParam = choice.staffId ? `&staffId=${choice.staffId}` : '';

  const openDays = useAsync(async () => {
    const monthEnd = addMonths(month, 1);
    const to = new Date(new Date(`${monthEnd}T12:00:00Z`).getTime() - 86_400_000).toISOString().slice(0, 10);
    const from = month < today ? today : month;
    if (from > lastDay) return [] as string[];
    const result = await api<{ days: string[] }>(`/v1/public/open-days?serviceId=${service.id}${staffParam}&from=${from}&to=${to > lastDay ? lastDay : to}`);
    return result.days;
  }, [month, service.id, staffParam]);

  const [day, setDay] = useState<string | undefined>(choice.day);
  useEffect(() => {
    if (!day && openDays.data?.[0]) setDay(openDays.data[0]);
  }, [openDays.data, day]);

  const slots = useAsync(async () => (day ? (await api<{ slots: Slot[] }>(`/v1/public/slots?serviceId=${service.id}${staffParam}&day=${day}`)).slots : []), [day, service.id, staffParam]);

  const staffName = business.staff.find((s) => s.id === choice.staffId)?.name;
  const people = business.staff.filter((s) => service.staffIds.includes(s.id));

  return (
    <div className="stack" style={{ '--gap': '20px' } as React.CSSProperties}>
      <div>
        <h1>Pick a time</h1>
        <p className="muted lead">
          {service.name} · {duration(service.durationMinutes)}{staffName ? ` with ${staffName}` : ''}. Times are {business.timeZone.split('/')[1]?.replace('_', ' ')} time.
        </p>
      </div>
      {people.length > 1 && (
        <div className="chips" role="radiogroup" aria-label="Team member">
          <button type="button" role="radio" aria-checked={!choice.staffId} className={!choice.staffId ? 'chip on' : 'chip'} onClick={() => { onChange({ ...choice, staffId: null }); setDay(undefined); }}>Anyone</button>
          {people.map((p) => (
            <button key={p.id} type="button" role="radio" aria-checked={choice.staffId === p.id} className={choice.staffId === p.id ? 'chip on' : 'chip'} onClick={() => { onChange({ ...choice, staffId: p.id }); setDay(undefined); }}>{p.name.split(' ')[0]}</button>
          ))}
        </div>
      )}
      <div className="time-grid">
        <div className="card pad">
          <MonthCalendar
            month={month}
            today={today}
            lastDay={lastDay}
            open={openDays.data}
            loading={openDays.loading}
            selected={day}
            onMonth={setMonth}
            onSelect={setDay}
          />
        </div>
        <div className="card pad slots-panel">
          {!day ? (
            openDays.loading ? <div className="skeleton" style={{ height: 160 }} /> : (
              <div className="empty"><strong>No free times this month</strong>Try the next month{choice.staffId ? ', or choose Anyone' : ''}.</div>
            )
          ) : (
            <>
              <h2 className="slots-title">{dayLabel(day)}</h2>
              {slots.loading && !slots.data ? (
                <div className="slot-list">{Array.from({ length: 8 }, (_, i) => <div key={i} className="skeleton" style={{ height: 40 }} />)}</div>
              ) : slots.error ? (
                <div className="notice error">{slots.error.message}</div>
              ) : slots.data && slots.data.length === 0 ? (
                <div className="empty"><strong>Fully booked</strong>Pick another day.</div>
              ) : (
                <SlotGroups slots={slots.data ?? []} zone={zone} selected={choice.slot?.start} onPick={(slot) => onPick(day, slot)} />
              )}
            </>
          )}
        </div>
      </div>
    </div>
  );
}

function SlotGroups({ slots, zone, selected, onPick }: { slots: Slot[]; zone: string; selected?: string; onPick: (slot: Slot) => void }) {
  const groups: [string, Slot[]][] = [
    ['Morning', slots.filter((s) => Number(time(s.start, zone).slice(0, 2)) < 12)],
    ['Afternoon', slots.filter((s) => { const h = Number(time(s.start, zone).slice(0, 2)); return h >= 12 && h < 17; })],
    ['Evening', slots.filter((s) => Number(time(s.start, zone).slice(0, 2)) >= 17)],
  ];
  return (
    <div className="stack" style={{ '--gap': '16px' } as React.CSSProperties}>
      {groups.filter(([, list]) => list.length > 0).map(([label, list]) => (
        <div key={label} className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
          <h3 className="slot-group">{label}</h3>
          <div className="slot-list">
            {list.map((slot) => (
              <button key={slot.start} type="button" className={selected === slot.start ? 'slot on' : 'slot'} onClick={() => onPick(slot)}>
                {time(slot.start, zone)}
              </button>
            ))}
          </div>
        </div>
      ))}
    </div>
  );
}

function MonthCalendar(props: {
  month: string; today: string; lastDay: string; open?: string[]; loading: boolean; selected?: string;
  onMonth: (m: string) => void; onSelect: (d: string) => void;
}) {
  const { month, today, lastDay, open, loading, selected, onMonth, onSelect } = props;
  const first = new Date(`${month}T12:00:00Z`);
  const lead = (first.getUTCDay() + 6) % 7;
  const daysInMonth = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate();
  const cells: (string | null)[] = [...Array<null>(lead).fill(null), ...Array.from({ length: daysInMonth }, (_, i) => `${month.slice(0, 8)}${String(i + 1).padStart(2, '0')}`)];
  const openSet = new Set(open ?? []);
  const canBack = month > startOfMonth(today);
  const canForward = addMonths(month, 1) <= lastDay;

  return (
    <div className="month">
      <div className="row spread month-head">
        <button type="button" className="btn ghost icon-btn" disabled={!canBack} onClick={() => onMonth(addMonths(month, -1))} aria-label="Previous month"><ChevronLeft /></button>
        <h2 aria-live="polite">{dayLabel(month, { month: 'long', year: 'numeric' })}</h2>
        <button type="button" className="btn ghost icon-btn" disabled={!canForward} onClick={() => onMonth(addMonths(month, 1))} aria-label="Next month"><ChevronRight /></button>
      </div>
      <div className="month-grid" role="grid" aria-busy={loading}>
        {['Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa', 'Su'].map((d) => <span key={d} className="month-dow" aria-hidden="true">{d}</span>)}
        {cells.map((d, i) => d === null ? <span key={`x${i}`} /> : (
          <button
            key={d}
            type="button"
            className={['month-day', openSet.has(d) ? 'open' : '', d === selected ? 'on' : '', d === today ? 'today' : ''].join(' ')}
            disabled={!openSet.has(d)}
            onClick={() => onSelect(d)}
            aria-label={`${dayLabel(d)}${openSet.has(d) ? ', has free times' : ', no free times'}`}
            aria-pressed={d === selected}
          >
            {Number(d.slice(8))}
          </button>
        ))}
      </div>
    </div>
  );
}

function DetailsStep({ business, choice, onBooked, onTaken }: { business: Business; choice: Choice; onBooked: (b: CustomerBooking, token: string) => void; onTaken: () => void }) {
  const [form, setForm] = useState({ name: '', email: '', phone: '', note: '' });
  const [error, setError] = useState<ApiError | null>(null);
  const [busy, setBusy] = useState(false);
  const [key] = useState(idempotencyKey);
  const set = (field: keyof typeof form) => (event: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => setForm({ ...form, [field]: event.target.value });
  const fieldError = (name: string) => error?.errors?.[name.charAt(0).toUpperCase() + name.slice(1)]?.[0] ?? error?.errors?.[name]?.[0];

  const submit = async (event: React.FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const result = await api<{ manageToken: string; booking: CustomerBooking }>('/v1/public/bookings', {
        method: 'POST',
        headers: { 'Idempotency-Key': key },
        json: { serviceId: choice.service!.id, staffId: choice.staffId, start: choice.slot!.start, name: form.name, email: form.email, phone: form.phone || null, note: form.note || null },
      });
      onBooked(result.booking, result.manageToken);
    } catch (e) {
      const apiError = e as ApiError;
      setError(apiError);
      setBusy(false);
      if (apiError.code === 'slot_taken') window.setTimeout(onTaken, 2200);
    }
  };

  return (
    <form className="stack" style={{ '--gap': '20px' } as React.CSSProperties} onSubmit={submit} noValidate>
      <div>
        <h1>Your details</h1>
        <p className="muted lead">We'll email your confirmation and a reminder {business.cancellationCutoffHours > 0 ? 'the day before' : ''}. No account needed.</p>
      </div>
      {error && !error.errors && <div className={error.code === 'slot_taken' ? 'notice warn' : 'notice error'} role="alert">{error.message}{error.code === 'slot_taken' && ' Taking you back to the times…'}</div>}
      <div className="card pad stack" style={{ '--gap': '16px' } as React.CSSProperties}>
        <label className="field">
          <span>Full name</span>
          <input className="input" autoComplete="name" required value={form.name} onChange={set('name')} aria-invalid={!!fieldError('name')} />
          {fieldError('name') && <span className="field-error">{fieldError('name')}</span>}
        </label>
        <div className="grid-2">
          <label className="field">
            <span>Email</span>
            <input className="input" type="email" autoComplete="email" inputMode="email" required value={form.email} onChange={set('email')} aria-invalid={!!fieldError('email')} />
            {fieldError('email') && <span className="field-error">{fieldError('email')}</span>}
          </label>
          <label className="field">
            <span>Phone <span className="hint">optional</span></span>
            <input className="input" type="tel" autoComplete="tel" inputMode="tel" value={form.phone} onChange={set('phone')} aria-invalid={!!fieldError('phone')} />
            {fieldError('phone') && <span className="field-error">{fieldError('phone')}</span>}
          </label>
        </div>
        <label className="field">
          <span>Anything we should know? <span className="hint">optional</span></span>
          <textarea className="textarea" value={form.note} onChange={set('note')} maxLength={500} />
        </label>
      </div>
      <div className="row wrap spread">
        <p className="small muted">You can cancel online up to {business.cancellationCutoffHours} hours before.</p>
        <button type="submit" className="btn primary" disabled={busy || form.name.trim().length < 2 || !form.email.includes('@')}>
          {busy ? <span className="spinner" /> : <Check />} Confirm booking
        </button>
      </div>
    </form>
  );
}

function Summary({ business, choice }: { business: Business; choice: Choice }) {
  const staff = business.staff.find((s) => s.id === (choice.staffId ?? (choice.slot?.staffIds.length === 1 ? choice.slot.staffIds[0] : undefined)));
  return (
    <aside className={choice.service ? 'card pad summary' : 'card pad summary empty-summary'} aria-label="Your booking">
      <h3>Your booking</h3>
      {!choice.service ? (
        <p className="muted small">Nothing chosen yet.</p>
      ) : (
        <dl className="summary-list">
          <div><dt>Service</dt><dd>{choice.service.name}</dd></div>
          <div><dt>With</dt><dd>{staff?.name ?? 'Anyone available'}</dd></div>
          <div><dt>When</dt><dd>{choice.slot ? `${longDate(choice.slot.start, business.timeZone)}, ${time(choice.slot.start, business.timeZone)}` : <span className="faint">Not chosen</span>}</dd></div>
          <div><dt>Duration</dt><dd>{duration(choice.service.durationMinutes)}</dd></div>
          <div className="summary-total"><dt>Price</dt><dd>{money(choice.service.priceMinor, business.currency)}</dd></div>
        </dl>
      )}
      <p className="small faint">Pay at the studio.</p>
    </aside>
  );
}

function Done({ business, booking, token, onAgain }: { business: Business; booking: CustomerBooking; token: string; onAgain: () => void }) {
  return (
    <div className="done card">
      <div className="done-mark"><Check /></div>
      <h1>You're booked in</h1>
      <p className="muted lead">We've sent the details to <strong>{booking.customerEmail}</strong>.</p>
      <BookingDetails booking={booking} />
      <div className="row wrap" style={{ justifyContent: 'center' }}>
        <button type="button" className="btn" onClick={() => downloadIcs(booking, business.address)}><Calendar /> Add to calendar</button>
        <a className="btn" href={`/b/${token}`} onClick={linkHandler(`/b/${token}`)}>View or cancel</a>
        <button type="button" className="btn ghost" onClick={onAgain}>Book another</button>
      </div>
    </div>
  );
}

export function BookingDetails({ booking }: { booking: CustomerBooking }) {
  const zone = booking.timeZone;
  return (
    <dl className="details">
      <div><dt>Service</dt><dd>{booking.serviceName}</dd></div>
      <div><dt>When</dt><dd>{longDate(booking.start, zone)}<br /><span className="tabular">{time(booking.start, zone)} – {time(booking.end, zone)}</span></dd></div>
      <div><dt>With</dt><dd>{booking.staffName}</dd></div>
      <div><dt>Price</dt><dd>{money(booking.priceMinor, booking.currency)}</dd></div>
      <div><dt>Reference</dt><dd className="reference">{booking.reference}</dd></div>
    </dl>
  );
}

export function PageError({ message, onRetry }: { message: string; onRetry?: () => void }) {
  return (
    <div className="center-page">
      <div className="card pad stack" style={{ maxWidth: 420, textAlign: 'center' }}>
        <h2>Something went wrong</h2>
        <p className="muted">{message}</p>
        <div className="row" style={{ justifyContent: 'center' }}>
          {onRetry && <button type="button" className="btn primary" onClick={onRetry}>Try again</button>}
          <button type="button" className="btn" onClick={() => navigate('/')}>Home</button>
        </div>
      </div>
    </div>
  );
}

export function ShellSkeleton() {
  return (
    <div className="shop" aria-busy="true">
      <header className="shop-header"><div className="shop-header-inner"><div className="skeleton" style={{ width: 200, height: 34 }} /></div></header>
      <main className="shop-main"><div className="skeleton" style={{ height: 44, width: 320, marginBottom: 24 }} /><div className="skeleton" style={{ height: 320 }} /></main>
    </div>
  );
}

// Every time a person sees is in the business's time zone, whatever the visitor's own clock says.

export function money(minor: number, currency: string): string {
  return new Intl.NumberFormat('en-GB', { style: 'currency', currency, minimumFractionDigits: minor % 100 === 0 ? 0 : 2 }).format(minor / 100);
}

export function duration(minutes: number): string {
  if (minutes < 60) return `${minutes} min`;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest ? `${hours} h ${rest} min` : `${hours} h`;
}

const cache = new Map<string, Intl.DateTimeFormat>();
function formatter(zone: string, options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  const key = zone + JSON.stringify(options);
  let format = cache.get(key);
  if (!format) {
    format = new Intl.DateTimeFormat('en-GB', { timeZone: zone, ...options });
    cache.set(key, format);
  }
  return format;
}

export const time = (iso: string, zone: string) => formatter(zone, { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(new Date(iso));
export const longDate = (iso: string, zone: string) => formatter(zone, { weekday: 'long', day: 'numeric', month: 'long' }).format(new Date(iso));
export const shortDate = (iso: string, zone: string) => formatter(zone, { weekday: 'short', day: 'numeric', month: 'short' }).format(new Date(iso));
export const dateTime = (iso: string, zone: string) => `${shortDate(iso, zone)}, ${time(iso, zone)}`;

/** A local day (YYYY-MM-DD) as a readable label, without any time zone shift. */
export function dayLabel(day: string, options: Intl.DateTimeFormatOptions = { weekday: 'long', day: 'numeric', month: 'long' }): string {
  return new Intl.DateTimeFormat('en-GB', { timeZone: 'UTC', ...options }).format(new Date(`${day}T12:00:00Z`));
}

/** The local day (YYYY-MM-DD) an instant falls on in a zone. */
export function dayOf(iso: string | Date, zone: string): string {
  const parts = formatter(zone, { year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(iso));
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? '';
  return `${get('year')}-${get('month')}-${get('day')}`;
}

/** Minutes since local midnight in a zone, for placing an appointment on the calendar. */
export function minutesOfDay(iso: string, zone: string): number {
  const [h, m] = time(iso, zone).split(':').map(Number);
  return (h ?? 0) * 60 + (m ?? 0);
}

export function addDays(day: string, count: number): string {
  const date = new Date(`${day}T12:00:00Z`);
  date.setUTCDate(date.getUTCDate() + count);
  return date.toISOString().slice(0, 10);
}

/** Monday of the week a local day is in. */
export function startOfWeek(day: string): string {
  const weekday = new Date(`${day}T12:00:00Z`).getUTCDay();
  return addDays(day, -((weekday + 6) % 7));
}

export function startOfMonth(day: string): string {
  return `${day.slice(0, 7)}-01`;
}

export function addMonths(day: string, count: number): string {
  const date = new Date(`${day.slice(0, 7)}-01T12:00:00Z`);
  date.setUTCMonth(date.getUTCMonth() + count);
  return date.toISOString().slice(0, 10);
}

/**
 * The UTC instant of a wall-clock time in a zone. Used when the owner types a time for a manual
 * booking. Finds the zone's offset at that moment, so daylight saving is handled.
 */
export function zonedToIso(day: string, hhmm: string, zone: string): string {
  const guess = new Date(`${day}T${hhmm}:00Z`);
  const offsetAt = (date: Date) => {
    const parts = formatter(zone, { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' }).formatToParts(date);
    const get = (type: string) => Number(parts.find((p) => p.type === type)?.value);
    const asUtc = Date.UTC(get('year'), get('month') - 1, get('day'), get('hour'), get('minute'), get('second'));
    return asUtc - date.getTime();
  };
  const first = new Date(guess.getTime() - offsetAt(guess));
  return new Date(guess.getTime() - offsetAt(first)).toISOString();
}

export function initials(name: string): string {
  return name.split(/\s+/).filter(Boolean).slice(0, 2).map((part) => part[0]?.toUpperCase()).join('');
}

import { useState } from 'react';
import { api, ApiError } from '../lib/api';
import { linkHandler } from '../lib/router';
import type { Business, CustomerBooking } from '../lib/types';
import { useAsync } from '../lib/useAsync';
import { dateTime } from '../lib/format';
import { Calendar } from '../ui/Icons';
import { BookingDetails, PageError, ShellSkeleton, ShopFooter, ShopHeader } from './BookingFlow';
import { downloadIcs } from './ics';

/** What a customer sees from the link in their email: the booking, and a way to cancel it. */
export function ManageBooking({ token }: { token: string }) {
  const business = useAsync(() => api<Business>('/v1/public/business'), []);
  const booking = useAsync(() => api<CustomerBooking>(`/v1/public/bookings/${encodeURIComponent(token)}`), [token]);
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [current, setCurrent] = useState<CustomerBooking | null>(null);

  if (business.error) return <PageError message={business.error.message} onRetry={business.reload} />;
  if (!business.data) return <ShellSkeleton />;
  const b = business.data;
  const shown = current ?? booking.data;

  const cancel = async () => {
    setBusy(true);
    setError(null);
    try {
      setCurrent(await api<CustomerBooking>(`/v1/public/bookings/${encodeURIComponent(token)}/cancel`, { method: 'POST' }));
      setConfirming(false);
    } catch (e) {
      setError((e as ApiError).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="shop">
      <ShopHeader business={b} />
      <main className="shop-main">
        {booking.error ? (
          <div className="card done">
            <h1>Booking not found</h1>
            <p className="muted">This link is not valid any more. If you need help, call {b.phone ?? 'us'}.</p>
            <a className="btn primary" href="/" onClick={linkHandler('/')}>Book an appointment</a>
          </div>
        ) : !shown ? (
          <div className="skeleton" style={{ height: 360, maxWidth: 560, margin: '0 auto' }} />
        ) : (
          <div className="card done">
            <span className={shown.status === 'Confirmed' ? 'badge ok' : 'badge danger'}>
              {shown.status === 'Confirmed' ? 'Confirmed' : shown.status === 'Cancelled' ? 'Cancelled' : 'Missed'}
            </span>
            <h1>{shown.status === 'Cancelled' ? 'This booking is cancelled' : `Hi ${shown.customerName.split(' ')[0]}`}</h1>
            {shown.status === 'Confirmed' && <p className="muted lead">Here's your appointment at {shown.businessName}.</p>}
            <BookingDetails booking={shown} />
            {error && <div className="notice error" role="alert">{error}</div>}
            {shown.status === 'Confirmed' && (
              confirming ? (
                <div className="notice warn stack" style={{ width: '100%' }}>
                  <strong>Cancel this appointment?</strong>
                  <div className="row" style={{ justifyContent: 'center' }}>
                    <button type="button" className="btn" onClick={() => setConfirming(false)} disabled={busy}>Keep it</button>
                    <button type="button" className="btn primary" onClick={cancel} disabled={busy}>{busy && <span className="spinner" />} Yes, cancel</button>
                  </div>
                </div>
              ) : (
                <div className="row wrap" style={{ justifyContent: 'center' }}>
                  <button type="button" className="btn" onClick={() => downloadIcs(shown, b.address)}><Calendar /> Add to calendar</button>
                  {shown.canCancel ? (
                    <button type="button" className="btn danger" onClick={() => setConfirming(true)}>Cancel booking</button>
                  ) : null}
                </div>
              )
            )}
            {shown.status === 'Confirmed' && (
              <p className="small muted">
                {shown.canCancel
                  ? `You can cancel online until ${dateTime(shown.cancelUntil, shown.timeZone)}.`
                  : `Online cancellation closed at ${dateTime(shown.cancelUntil, shown.timeZone)}. Please call ${shown.businessPhone ?? 'us'}.`}
              </p>
            )}
            {shown.status !== 'Confirmed' && <a className="btn primary" href="/" onClick={linkHandler('/')}>Book again</a>}
          </div>
        )}
      </main>
      <ShopFooter business={b} />
    </div>
  );
}

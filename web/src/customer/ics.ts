import type { CustomerBooking } from '../lib/types';

/** An .ics file for the booking, so the customer can add it to any calendar app. */
export function downloadIcs(booking: CustomerBooking, address: string | null) {
  const stamp = (iso: string) => new Date(iso).toISOString().replace(/[-:]/g, '').replace(/\.\d{3}/, '');
  const escape = (text: string) => text.replace(/[\\,;]/g, (c) => `\\${c}`).replace(/\n/g, '\\n');
  const lines = [
    'BEGIN:VCALENDAR',
    'VERSION:2.0',
    'PRODID:-//Booking//EN',
    'BEGIN:VEVENT',
    `UID:${booking.reference}@booking`,
    `DTSTAMP:${stamp(new Date().toISOString())}`,
    `DTSTART:${stamp(booking.start)}`,
    `DTEND:${stamp(booking.end)}`,
    `SUMMARY:${escape(`${booking.serviceName} at ${booking.businessName}`)}`,
    `DESCRIPTION:${escape(`With ${booking.staffName}. Reference ${booking.reference}.`)}`,
    address ? `LOCATION:${escape(address)}` : '',
    'END:VEVENT',
    'END:VCALENDAR',
  ].filter(Boolean);
  const url = URL.createObjectURL(new Blob([lines.join('\r\n')], { type: 'text/calendar' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = `booking-${booking.reference}.ics`;
  link.click();
  URL.revokeObjectURL(url);
}

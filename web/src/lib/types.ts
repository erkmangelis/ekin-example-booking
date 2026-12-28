export type Guid = string;

export interface Business {
  name: string;
  tagline: string | null;
  address: string | null;
  phone: string | null;
  contactEmail: string | null;
  timeZone: string;
  currency: string;
  maxDaysAhead: number;
  cancellationCutoffHours: number;
  services: PublicService[];
  staff: PublicStaff[];
}

export interface PublicService {
  id: Guid;
  name: string;
  description: string | null;
  durationMinutes: number;
  priceMinor: number;
  staffIds: Guid[];
}

export interface PublicStaff {
  id: Guid;
  name: string;
  title: string | null;
}

export interface Slot {
  start: string;
  staffIds: Guid[];
}

export interface CustomerBooking {
  reference: string;
  serviceName: string;
  staffName: string;
  start: string;
  end: string;
  status: AppointmentStatus;
  priceMinor: number;
  currency: string;
  timeZone: string;
  customerName: string;
  customerEmail: string | null;
  canCancel: boolean;
  cancelUntil: string;
  businessName: string;
  businessAddress: string | null;
  businessPhone: string | null;
}

export type AppointmentStatus = 'Confirmed' | 'Cancelled' | 'NoShow';

export interface Appointment {
  id: Guid;
  reference: string;
  serviceId: Guid;
  serviceName: string;
  staffId: Guid;
  staffName: string;
  staffColor: string;
  start: string;
  end: string;
  status: AppointmentStatus;
  source: 'Online' | 'Owner';
  priceMinor: number;
  customerName: string;
  customerEmail: string | null;
  customerPhone: string | null;
  customerNote: string | null;
  createdAt: string;
  cancelledAt: string | null;
  confirmationSentAt: string | null;
  reminderSentAt: string | null;
}

export interface Settings {
  name: string;
  tagline: string | null;
  address: string | null;
  phone: string | null;
  contactEmail: string | null;
  timeZone: string;
  currency: string;
  slotStepMinutes: number;
  minNoticeMinutes: number;
  maxDaysAhead: number;
  cancellationCutoffHours: number;
  reminderLeadHours: number;
}

export interface Service {
  id: Guid;
  name: string;
  description: string | null;
  durationMinutes: number;
  bufferMinutes: number;
  priceMinor: number;
  isActive: boolean;
  sortOrder: number;
  staffIds: Guid[];
}

export type Day = 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday' | 'Sunday';

export interface Hours {
  day: Day;
  start: string;
  end: string;
}

export interface Staff {
  id: Guid;
  name: string;
  title: string | null;
  color: string;
  isActive: boolean;
  sortOrder: number;
  serviceIds: Guid[];
  hours: Hours[];
}

export interface TimeOff {
  id: Guid;
  staffId: Guid | null;
  firstDay: string;
  lastDay: string;
  reason: string | null;
}

export interface DemoEmail {
  id: string;
  sentAt: string;
  to: string;
  subject: string;
  textBody: string;
  htmlBody: string;
}

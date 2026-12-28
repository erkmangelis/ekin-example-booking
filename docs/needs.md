# What a small-business booking app needs

Written on 2026-12-28, before choosing any Ekin option. This is the yardstick the generated
project is measured against in [findings.md](findings.md).

One honest caveat: the person who wrote this list also helped build Ekin, so the list may lean
towards things Ekin already has. To push against that, every item below is phrased as what a
customer or the owner does, not as a technical feature.

## Who uses it

- **Customers** of one small business (a barber, a physiotherapist, a nail studio, a tutor). They
  book from a phone, once or twice a month, and never want an account.
- **The owner**, one person who runs the business and the app. Sometimes one or two more staff
  members whose calendars customers can book, but only the owner signs in.

## Must have

| # | Need | Why it matters |
| --- | --- | --- |
| N1 | Customers see the services with duration and price, pick one, then pick a free time on a day. | The whole point of the app. |
| N2 | Free times come from opening hours, minus breaks, days off and existing bookings, in steps that fit the service length plus a buffer after it. | Wrong slots mean double bookings or empty chairs. |
| N3 | Two customers can never book the same time with the same person, even at the same instant. | The one bug a booking app cannot have. |
| N4 | Booking needs only a name, an email and an optional phone number. No account, no password. | Every booking tool on the market works this way for customers. |
| N5 | The customer gets a confirmation email with a link to view or cancel the booking. | Customers lose track; owners hate no-shows. |
| N6 | A reminder email is sent a set number of hours before the appointment. | Reminders are the feature small businesses pay booking tools for. |
| N7 | Customers can cancel up to a cut-off (for example 12 hours before) through their link. | Freed slots can be rebooked. |
| N8 | The owner signs in and sees the appointments on a day and week calendar. | The owner's daily screen. |
| N9 | The owner can add a booking by hand (phone call or walk-in), cancel one and mark a no-show. | Not every booking comes in online. |
| N10 | The owner edits services, staff, weekly opening hours, breaks and days off. | The business changes; they must not need a developer. |
| N11 | Settings: business name, time zone, how far ahead and how soon customers may book, cancellation cut-off, reminder lead time. | Every business has different rules. |
| N12 | Times are stored once and shown in the business's time zone, including over daylight saving changes. | A 9:00 slot must stay 9:00 in March and October. |
| N13 | The public booking endpoints resist bots and floods (rate limits) and never leak other customers' data. | Public forms get abused. |
| N14 | Customer data can be exported or erased on request. | GDPR / KVKK: customers' names, emails and phones are personal data. |
| N15 | Runs on one small server or a laptop with one command, and can be backed up. | A small business has no ops team. |
| N16 | A clean web page for customers and one for the owner, usable on a phone. | Ekin is back end only, so this part is ours either way. |

## Nice to have, left out on purpose

Payments and deposits, SMS reminders, calendar sync (Google/Outlook), multiple locations, staff
logins, waiting lists, recurring appointments, reviews, coupons. Each is real, but a lab test
that takes a day should cover the core well rather than everything thinly.

## Demo only (not a booking need)

These exist so visitors can try the app, and do not count for or against Ekin:

- Each visitor gets their own copy of the sample data, can create, change and delete freely, and
  gets a fresh copy when they close and reopen the app. Nobody sees what anyone else typed.
- A one-click "sign in as the owner" button.
- A slim bar on top saying it is an Ekin example and how it was built.
- Emails are caught (not sent) and can be shown in the app.

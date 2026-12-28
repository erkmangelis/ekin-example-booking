# API

The booking API, and the conventions to keep when you add to it. The full list of endpoints with
their requests and responses is the OpenAPI document at `/openapi/v1.json` (in Development, the
reference at `/scalar`).

## Two sides

| Prefix | Who | What |
| --- | --- | --- |
| `/v1/public` | Anyone, no account | The business and its services, open days, free times, booking, and one booking by its manage link |
| `/v1/owner` | Signed-in users with `Permissions.BookingsManage` (the `admin` role) | Calendar, manual bookings, cancel and no-show, services, team and hours, days off, settings, customer data requests |
| `/v1/auth`, `/v1/me` | Signed-in users | Ekin's account endpoints: sign-in, password, two-factor, passkeys, sessions |

Customers never get an account. A booking answers with a `manageToken` once; the confirmation email
links to `/b/{token}`, and `GET /v1/public/bookings/{token}` and `POST .../cancel` take it. Only a
SHA-256 hash of the token is stored, so a leaked database does not leak working links. An unknown
token answers 404.

## Times

Every instant in the API is UTC with an offset (`2027-01-05T09:30:00+00:00`). Days (`2027-01-05`)
and hours (`09:30`) are local to the business's time zone (`BusinessSettings.TimeZone`, IANA, for
example `Europe/London`). `GET /v1/public/slots?serviceId=&day=` answers the free starts on that
local day, already in UTC, so a client only formats them in the business's zone. Daylight-saving
days have one hour more or less, and the slots follow it (`AvailabilityTests`).

## Errors

Every error is ProblemDetails. Booking errors carry a stable `code` extension a front end can
switch on, besides the translated `title` and `detail`:

| Code | Status | When |
| --- | --- | --- |
| `slot_taken` | 409 | Someone booked that time first, or it is no longer free |
| `too_late_to_cancel` | 422 | Inside the cancellation cut-off (`CancellationCutoffHours`) |
| `outside_booking_window` | 422 | Before the minimum notice or past `MaxDaysAhead` |
| `already_cancelled`, `not_allowed` | 409 | The change does not fit the appointment's state |
| `service_not_found`, `staff_not_found` | 404 | Unknown, hidden, or not offered by that person |
| `bad_range`, `bad_hours`, `unknown_time_zone`, `unknown_color` | 400 | Invalid input the attributes cannot check |

Validation errors (missing name, bad email) are the usual 400 with `errors` per field. Request
records must be `public` for the built-in validation to see them.

## No double booking

`POST /v1/public/bookings` recomputes the free times for that person inside a write transaction
and inserts only if the start is still free. The unique filtered index
`IX_Appointments_NoDoubleBooking` (person, start, confirmed only) is the last guard: when two
requests race, one gets 201 and the other `slot_taken` (`BookingTests`). The owner can book outside
the hours (`POST /v1/owner/appointments`) but never on top of another appointment.

## Retries and limits

`POST /v1/public/bookings`, `POST /v1/owner/appointments` and `POST /v1/owner/services` accept an
`Idempotency-Key` header: a retry with the same key replays the first answer instead of booking
twice. Customers have no account, so all anonymous callers share one key scope; use a random UUID
per attempt. Public writes have a tighter rate limit than the global one
(`Booking:BookingsPerMinute`, per address).

## Versions

The version is the first path segment (`/v1`). A new version exists only for a breaking change:
removing or renaming a field, changing a type or a status code. Adding a response field or an
optional request field ships in the current version. CI's `api-compatibility` job compares the
OpenAPI document with the base branch's and fails on a breaking change. To change an endpoint in a
new version, add it to `ApiVersions`, serve the group in both versions, and map the old and new
handlers with `.MapToApiVersion(...)`.

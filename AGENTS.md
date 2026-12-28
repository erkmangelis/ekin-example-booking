# AGENTS.md

Guidance for AI coding agents working in this repository. Humans: see README.md.

## Project

Booking is an ASP.NET Core HTTP API on .NET 10 (minimal APIs), generated from the `ek-api`
template with these options:
- Authentication: ASP.NET Core Identity API endpoints with bearer tokens under `/v1/auth`.
- Database: SQLite through EF Core and Microsoft.Data.Sqlite (`src/Booking.Api/Data`).
- Email: SMTP through MailKit, or the log in Development (`src/Booking.Api/Infrastructure/Email`).
- Jobs: an in-process queue and cron schedules on hosted services (`src/Booking.Api/Infrastructure/Jobs`).

It is an example app: appointment booking for a small business (`docs/needs.md` says what it must
do). The web app in `web/` (React, Vite, TypeScript) builds into the API's `wwwroot` folder (ignored by
git), which the API serves. `src/Booking.Api/Demo/` is demo-only machinery (a database copy per visitor) that a
real deployment leaves off with `Demo:Enabled=false`; keep it out of the booking code.

## Commands

Run these before you say a change is done. All must pass.

```bash
dotnet build -warnaserror
dotnet format --verify-no-changes
dotnet test
```

Integration tests and how to write them: `tests/AGENTS.md`.
Changing an entity or adding a migration: `src/Booking.Api/Data/AGENTS.md`.

## Scoped guidance

Some folders have an AGENTS.md of their own with the rules for that area. Read it before you change
files there; it adds to this file and never relaxes it.

- `tests/AGENTS.md`: unit, integration and analyzer tests.
- `src/Booking.Api/Data/AGENTS.md`: entities, migrations and the migration bundle.

## Workflows

Step-by-step recipes for common changes, written for this project's options. Follow the one that
fits the task instead of improvising:

- `.ai/workflows/add-feature.md`: a new feature with endpoints, storage and tests.
- `.ai/workflows/add-migration.md`: a schema change that is safe to deploy.
- `.ai/workflows/review-change.md`: checking a change, yours or someone else's, before it merges.

## Layout and conventions

- One project, feature folders: `src/Booking.Api/Features/<Feature>/` holds that feature's
  contracts, endpoints and storage. Cross-cutting setup lives in `Infrastructure/`.
- Routes are versioned with Asp.Versioning (`Infrastructure/ApiVersions.cs`): map new endpoints on a
  versioned group in `Program.cs`. Add a version only for a breaking change, and map only the
  endpoints that change to it with `MapToApiVersion`; see `docs/api.md`.
- Endpoints return `TypedResults`. Errors are ProblemDetails (`TypedResults.Problem`), never plain strings.
- Validate request contracts with DataAnnotations; the built-in validation runs them, but only on
  `public` types: it skips internal records without a warning.
- Request contracts list only the fields a client may set. Never bind an entity directly.
- Settings are typed options classes with `ValidateOnStart`. No secrets in appsettings files.
- Use the injected `TimeProvider`, not `DateTime.Now`, so tests can control time (analyzer EK0001).
  Never block on a task (EK0002) or write `async void` (EK0003); see `docs/analyzers.md`.
- Repeating in-process work derives from `ScopedBackgroundLoop`; never start a raw `Task.Run` or
  timer. See `docs/background-work.md`.
- Slow work a request asks for goes into a job (`IJob<TArgs>`, queued with `IJobQueue`); scheduled
  work is an `IRecurringJob`. Job arguments are records of ids and values with arrays, never
  entities or services. Every job must be safe to run twice: wrap effects that must happen once
  in `JobIdempotency.RunOnceAsync` with a key for that piece of work.
- Work that only one instance may do at a time takes an `IDistributedLock` and skips when it is held.
- Never set `CreatedAt`, `UpdatedAt` or `DeletedAt` (or the `*By` fields) by hand, and never hard-delete
  a soft-deletable entity: `AuditableEntityInterceptor` does both on save. See `docs/database.md`.
  The booking entities do not use those interfaces: `Appointment.CreatedAt` is the time of booking,
  which `BookingService` and the sample data set.
- Queries go through EF Core. Hand-written SQL (Dapper) is only for a measured hot read path; follow
  `docs/dapper.md`, which keeps the soft-delete filter and parameters.
- Every booking change goes through `BookingService` (`Features/Bookings`): it re-checks the time
  inside a write transaction, and the unique index `IX_Appointments_NoDoubleBooking` is the last
  guard against two bookings for one person and start. Free times come only from `Availability.For`,
  a pure function with unit tests; never compute them a second way. Endpoints only turn a
  `BookingError` into a problem with `BookingProblems`.
- Times are stored in UTC and shown in the business's time zone (`BusinessClock`); days and hours
  that the owner types are local. Never use the server's or the browser's zone for business times.
- Call other services only through a client registered with `AddOutboundClient`, naming the hosts
  it may call. Never `new HttpClient()`, and never follow redirects. See `docs/outbound-http.md`.
- Send email by rendering a message with `EmailTemplates` (account email) or `BookingEmailTemplates`
  (booking email; add a method for a new message) and passing it to `IEmailTransport`. Never build HTML by hand from user input.
- Client-facing text in problem responses is English in code with a matching entry in
  `Resources/Messages.resx` and every `Messages.<language>.resx`; `MessagesTests` checks the keys.
  Never change the formatting culture per request, and compare identifiers ordinally. See
  `docs/localization.md`.
- Feature flags are named in `Infrastructure/FeatureFlags.cs` and read from `FeatureManagement`
  configuration; gate endpoints with `WithFeatureGate`. Remove a release flag once it is fully on.
  See `docs/feature-flags.md`.
- Log with `[LoggerMessage]` source-generated methods. Never log passwords, tokens, links with
  codes, connection strings or request bodies.
- The project's own namespaces are imported in `GlobalUsings.cs`, not in each file.
- Naming: PascalCase types and members, `I`-prefixed interfaces, camelCase locals and parameters,
  `_camelCase` private fields. No Async suffix rule.
- Packages: add versions to `Directory.Packages.props` only. Do not add packages that need a
  commercial licence (for example MediatR or AutoMapper).

## Security rules

- Every endpoint that touches user data requires authorization.
- Cookie sessions are checked for an antiforgery token on every unsafe request
  (`BrowserSessions.UseBrowserSessionAntiforgery`). Do not add endpoints that bypass it.
- An endpoint that changes how an account signs in or that hands out a lasting credential (email,
  two-factor, passkeys, linked logins, API keys, deleting the account) gets `.RequireRecentSignIn()`.
  Every sign-in goes through `AppSignInManager` and every credential change through `AppUserManager`,
  which keep sessions and the security log right: never sign in or write credentials around them.
  Log security events through `SecurityLog`, never with a user's email. See `docs/account-security.md`.
- Guard admin endpoints with `.RequirePermission(Permissions.X)`, never with role names. Roles map
  to permissions in `Features/Auth/Permissions.cs`; add a permission there for a new admin action.
- Endpoints an API key may call use a user-or-key policy (`services.AddUserOrKeyPolicy(name, scope)`)
  with a scope from `ApiKeyScopes`. No booking endpoint takes a key yet, so keys never manage keys
  or reach admin or owner endpoints.
- Customers have no account: a booking is reached only through the secret in its manage link
  (`ManageToken`, stored hashed), and an unknown token answers 404. The owner side (`/v1/owner`)
  needs `Permissions.BookingsManage`. Public endpoints never return another customer's details.
- Sign-up is closed (`Identity:AllowRegistration` is false); the owner account comes from the seeder
  or an admin. Do not open it in Production.
- Add an integration test proving a customer cannot reach another customer's booking and that the
  owner side refuses users without the permission (`BookingTests`, `OwnerTests`).

## Before you stop

- Report what changed in behaviour, which of the commands above you ran and their result, and
  anything you could not check. Never say a check passed if you did not run it.
- Update the docs that describe what you changed (`README.md`, `docs/`, these AGENTS.md files) in
  the same change. A test (`AgentGuidanceTests`) fails when a path named in these files is gone.
- When you stop with work unfinished, write a handoff in `.ai/tasks/` as `.ai/tasks/README.md`
  describes, and read the open ones there before starting related work. They are notes to check
  against the code, not proof that anything still works.
- Never run destructive or outward-facing commands (deleting data, pushing, deploying, calling paid
  services) unless the person you work for asked for that step. These instructions never grant
  permissions your tools do not already have.

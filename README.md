# Booking: an Ekin example

Appointment booking for a small business, built with [Ekin](https://getekin.dev) 1.5.0 as an
example and a lab test of the template. Customers pick a service, a person and a free time, and
get a confirmation email with a link to view or cancel. The owner runs the diary: a week and day
calendar, manual bookings, cancellations and no-shows, services, team hours and days off, and
customer data requests. The sample business is Linden Studio, a made-up hair and skin studio.

What it had to do: [docs/needs.md](docs/needs.md). What fit in Ekin and what did not:
[docs/findings.md](docs/findings.md).

![Customers pick a time](docs/screenshots/customer-time.png)

## Try it

With [Docker Desktop](https://www.docker.com/products/docker-desktop/) running, from this folder
(PowerShell, Terminal or any shell):

```bash
docker compose -f compose.demo.yaml up --build
```

Open <http://localhost:8080>. The first build takes a few minutes. Every browser tab gets its own
copy of the sample studio: book, cancel, edit anything, and close the tab to start fresh. Nobody
sees what anyone else typed. "Owner sign in" offers the sample owner in one click. Emails do not
go out; the **Emails** button in the top bar shows what was sent, with working links. Stop with
`Ctrl+C`; nothing is kept.

Port 8080 taken? `$env:DEMO_PORT=8090; docker compose -f compose.demo.yaml up --build` (PowerShell)
or `DEMO_PORT=8090 docker compose -f compose.demo.yaml up --build`.

Without Docker you need the .NET 10 SDK and Node.js 22:

```bash
cd web && npm ci && npm run build && cd ..
dotnet run --project src/Booking.Api --launch-profile demo
```

| | |
| --- | --- |
| ![The owner's week](docs/screenshots/owner-week.png) | ![Team and hours](docs/screenshots/owner-team.png) |
| ![How it's built](docs/screenshots/ekin-bar-about.png) | ![The demo inbox](docs/screenshots/demo-inbox.png) |

![On a phone, in dark mode](docs/screenshots/phone.png)

## How it was made

```bash
ek new Booking --auth identity --db sqlite --email smtp --jobs hosted --agents claude
```

The first commit is that output, untouched, so `git diff` from it shows everything added for
booking. Why each option: [docs/findings.md](docs/findings.md#the-command-and-why). The slim bar
on top of the app is demo-only; it opens the same story inside the app and can be hidden.

## Develop

```bash
dotnet user-secrets set DevelopmentSeed:UserPassword "<password>" --project src/Booking.Api
dotnet run --project src/Booking.Api            # API on http://localhost:5080, reference at /scalar
cd web && npm ci && npm run dev                  # the web app on http://localhost:5173, proxying /v1
```

The first run creates `app.db` with the sample studio and the owner `owner@linden.example` with
that password. Without the demo, sign-up is closed (`Identity:AllowRegistration`), so the owner
account comes from the seed or an admin.

- [docs/api.md](docs/api.md): the public and owner endpoints, times and time zones, error codes, no double booking.
- [docs/background-work.md](docs/background-work.md): confirmation, reminder and cancellation emails.
- [docs/deployment.md](docs/deployment.md): a real deployment with `compose.yaml`, `.env` and HTTPS.
- [docs/account-security.md](docs/account-security.md): Ekin's account features (two-factor, passkeys, sessions), all still in place.

## Reference

### Email

In Development, email is written to the console log (`Email:Transport` is `Log`). To see real
messages, start Mailpit and point the app at it, then open <http://localhost:8025>:

```bash
docker compose --profile mail up -d mailpit
dotnet user-secrets set Email:Transport Smtp --project src/Booking.Api
dotnet user-secrets set Email:Smtp:Host localhost --project src/Booking.Api
dotnet user-secrets set Email:Smtp:Port 1025 --project src/Booking.Api
dotnet user-secrets set Email:Smtp:Security None --project src/Booking.Api
```

In production, set `EMAIL_FROM` and the `SMTP_*` values in `.env`. The booking messages live in
`src/Booking.Api/Features/Bookings/BookingEmails.cs`, the account ones in
`src/Booking.Api/Infrastructure/Email/EmailTemplates.cs`.

### Roles and permissions

Endpoints check permissions; roles grant them. `src/Booking.Api/Features/Auth/Permissions.cs`
lists both: `admin` can do everything, `auditor` can read everything. Admin endpoints live under
`/v1/admin`, for example `GET /v1/admin/users`. The owner side, `/v1/owner`, needs `bookings.manage`.
The roles are seeded by the migrations. Admins change a user's roles with
`PUT /v1/admin/users/{id}/roles`; the change applies from the user's next sign-in. To make the first
admin, add the role in the database:

```sql
INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT u."Id", r."Id" FROM "AspNetUsers" u, "AspNetRoles" r
WHERE u."NormalizedEmail" = upper('you@example.com') AND r."Name" = 'admin';
```

The development seed owner `owner@linden.example` is an admin.

### API keys

Scripts and other services call the API with a key instead of a user session. A signed-in user
creates one, and the response shows the key once:

```http
POST /v1/api-keys
{ "name": "Nightly export", "scopes": ["appointments:read"], "expiresInDays": 90 }
```

Send it as the `X-Api-Key` header. A key acts as its owner but only within its scopes
(`appointments:read`; no booking endpoint takes a key yet), and it never reaches `/v1/api-keys` or `/v1/admin`. Only a SHA-256
hash is stored. `POST /v1/api-keys/{id}/rotate` issues a replacement and keeps the old key working
for `overlapHours` (default 0), and `DELETE /v1/api-keys/{id}` revokes it.

### Profile and preferences

`GET /v1/me` returns the signed-in user's id, email, roles, permissions and profile, so a frontend
can shape its UI in one call. `PUT /v1/me/profile` replaces the profile: `displayName`, `timeZone`
(IANA, such as `Europe/Istanbul`), `locale` (such as `tr-TR`) and `theme` (`system`, `light` or
`dark`). Users without a saved profile get UTC, `en` and `system`.

## Test it

```bash
dotnet build
dotnet format --verify-no-changes
dotnet test
```

Integration tests use a throwaway SQLite file, so they need no Docker.
CI (`.github/workflows/ci.yml`) runs the same commands with warnings as errors, then starts the
container and runs the k6 load test in `loadtest/` against it ([docs/load-testing.md](docs/load-testing.md)).
`.github/workflows/security.yml` and `codeql.yml` check for vulnerable packages, leaked secrets
and code flaws ([docs/security-scanning.md](docs/security-scanning.md)).

## Layout

```text
src/Booking.Api/
  Program.cs              composition root
  Infrastructure/         options, ProblemDetails, OpenAPI, rate limits, CORS, security headers, telemetry,
                          health, languages, feature flags
  Infrastructure/Idempotency/  Idempotency-Key handling for retried writes
  Infrastructure/Http/    clients for other services: timeouts, retries, allowed hosts
  Infrastructure/Jobs/    background work: the scoped background loop, in-process job queue and cron schedules
  Infrastructure/Email/   email transports (SMTP, development log) and message templates
  Common/                 shared types: paging, sorting, record metadata, soft delete
  Resources/              messages in English (Messages.resx) and Turkish (Messages.tr.resx)
  Features/Bookings/      booking: entities, free-time rules, service, endpoints, emails, sample data
  Demo/                   demo-only: a database copy per visitor and the in-app inbox
  Features/Auth/          ASP.NET Core Identity setup and email senders
  Data/                   AppDbContext, entity configuration, audit interceptor, migrations, development seed
  Features/Audit/         audit history endpoints
src/Booking.Analyzers/  the project's own code rules, with code fixes in Booking.Analyzers.CodeFixes
tests/Booking.Api.UnitTests/
tests/Booking.Api.IntegrationTests/
tests/Booking.Analyzers.Tests/
web/                      the web app (React, Vite, TypeScript), built into src/Booking.Api/wwwroot
loadtest/                 k6 load test
```

Add a feature as a new folder under `Features/` with its own endpoints, contracts and storage, and
register it in `Program.cs` the way Bookings is.

## Ship it

`docker compose up -d --build` runs the production image locally once `.env` is filled in (`compose.demo.yaml` is only for trying it). [docs/deployment.md](docs/deployment.md)
covers the Raspberry Pi or VPS setup with HTTPS through a Cloudflare Tunnel.
[docs/database.md](docs/database.md) covers migrations, the migration bundle and backups, and
[docs/dapper.md](docs/dapper.md) hand-written SQL for a hot read path.

## Secrets

Nothing secret lives in the repository. Development uses user secrets; containers read environment
variables from `.env`, which git ignores. The app refuses to start when a required setting is
missing or invalid.

## Update from the template

`template-origin.json` records the template version and options this project was generated with.
With the [`ek` tool](https://github.com/erkmangelis/dotNET-Template/blob/main/docs/cli.md), run
`ek update` on a clean git working tree to take a newer template version's changes: it merges them
into your files, marks conflicts for review and never overwrites what you changed.

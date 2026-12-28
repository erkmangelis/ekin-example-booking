# Findings: building booking with Ekin 1.5.0

This app is a lab test of [Ekin](https://getekin.dev): appointment booking for a small business,
built from `ek-api` and taken as far as a small business could use it. The needs were written first
([needs.md](needs.md)), before looking at Ekin's options, so the project decided and the template
had to fit. Below is what fit, what was missing, what was in excess and what was confusing.
Demo-only machinery is kept apart at the end, so it counts neither for Ekin nor against it.

## The command and why

```bash
ek new Booking --auth identity --db sqlite --email smtp --jobs hosted --agents claude
```

| Option | Why |
| --- | --- |
| `--auth identity` | One owner signs in to manage the calendar. Customers have no account, so nothing heavier (Keycloak, OIDC) is needed. |
| `--db sqlite` | One shop, one machine, a few hundred bookings a month. A file needs no database server and backs up with a copy. |
| `--email smtp` | Confirmations, reminders and cancellations are the product. Any provider speaks SMTP. |
| `--jobs hosted` | Emails go out after the request, and reminders run on a schedule. In-process is enough for one instance; Hangfire would be a second moving part. |
| `--agents claude` | The build was done by an AI agent, and the project's AGENTS.md rules are part of what was tested. |
| Left at none | Cache, storage, realtime, tenancy, billing, AI, media, messaging, monitoring: no need for them in a one-shop booking app. |

## Fine: what fit without a fight

- **Generation and the green start.** 206 files, about 12,600 lines of C#, 255 tests passing out of
  the box, a 50 second first build.
- **Identity and permissions.** Bearer sign-in and `RequirePermission` fit the owner side as they
  were. A new `BookingsManage` permission was one line in `Permissions.cs`.
- **Time.** The `TimeProvider` analyzer (EK0001) and the UTC-ticks converter for `DateTimeOffset`
  on SQLite made range queries and tests with a fixed clock work without thinking about it.
- **Jobs and the lock.** `IJobQueue`, `AddRecurringJob` and `IDistributedLock` (a file lock on
  SQLite) gave queued confirmations and a reminder sweep in about 20 lines.
- **Idempotency keys.** `.WithIdempotency()` on the booking POST protects a customer who taps
  twice or retries on a bad connection.
- **ProblemDetails and localization.** Booking errors became problems with a `code`, translated
  through `Messages.resx` without new plumbing.
- **The database hook.** `AddDbContext` resolves its options from the request scope, so a three-line
  `DatabaseRouting` class was enough to point a request at another database (used by the demo).
- **AGENTS.md as guard rails.** The rules (no `DateTime.Now`, ProblemDetails only, permissions not
  role names, ownership answers 404) were right for this app and kept the code consistent.

## Missing: what had to be built by hand

1. **No way to close sign-up.** `MapIdentityApi` always maps `POST /v1/auth/register`. A business
   with one owner must not let strangers make accounts. Built `ClosedRegistration` (a 404 unless
   `Identity:AllowRegistration` is true). Suggest an `Identity:AllowRegistration` setting in the
   template, off by default for `--auth identity` apps that are not SaaS.
2. **No front-end hosting.** Ekin is back end only, which is fair, but it has no path to serve a web
   app: the CSP is `default-src 'none'` on every page, there is no static file setup, no fallback to
   `index.html`, and no Node stage in the Dockerfile. All four were added. Suggest an optional
   `--web` (or a documented recipe) that serves a built SPA with a strict CSP.
3. **Plain email templates.** `EmailTemplates.Render` is private and makes one `<p>` per paragraph.
   A booking email needs a details table, a button and the business's name, so a second template
   class was written. Suggest a small public layout (header, body, button, footer) to build on.
4. **No public, anonymous write pattern.** The global rate limit is per caller (100 a minute), and
   anonymous callers all share one idempotency scope. Booking needed its own tighter named policy
   per address. Suggest documenting a "public form" recipe: tight limit, idempotency key from the
   client, no account.
5. **Customer data requests without accounts.** Ekin's export and erase are for signed-in users.
   Customers here are rows with an email, so export and erase by email were built on the owner side.

6. **CI's container job fails on a fresh `--email smtp` project.** The generated `ci.yml` writes
   only `DATAPROTECTION_CERTIFICATE` to `.env`, but `compose.yaml` also requires `EMAIL_FROM` and
   `SMTP_HOST`, so `docker compose up` stops before it starts. Two lines in `ci.yml` fixed it here;
   the template should write them (or make them optional with `--email smtp`).

7. **Dependabot proposes the .NET 11 EF tool.** The generated `dependabot.yml` keeps
   `Microsoft.*` and `System.*` packages on .NET 10, but not `dotnet-ef` in
   `.config/dotnet-tools.json`, so the first run proposed dotnet-ef 11. It also opened 8 PRs the
   moment the repo got its first push, and all failed on the container gap above. Here
   `dotnet-ef` is ignored for majors and version-update PRs are off (security updates stay on).

## Excess: what came along and was not needed

1. **The notes example is woven through everything.** Removing it touched about 40 files: global
   usings, API key scopes, permissions, a feature flag, settings, the seeder, CI's load test, and
   ten docs that use notes as their worked example. Worse, Ekin's own infrastructure tests
   (idempotency, audit, ETags, API keys, record metadata, localization, feature flags) use notes as
   their vehicle, so deleting the example breaks or deletes them. Here 30-odd tests had to be
   rewritten onto other endpoints or removed. **This was the biggest cost of the whole build.**
   Suggest an `--example none` option, or infrastructure tests that bring their own tiny test-only
   endpoint instead of leaning on notes.
   CI's API compatibility check then fails once on the PR that removes notes (nine "path removed"
   errors against the generated base). That is the check doing its job, but every real project
   pays it on day one.
2. **Account features a one-owner shop does not use.** API keys, passkeys, two-factor, the audit,
   job and user admin endpoints, Turkish messages and API versioning all stayed (removing them was
   more risk than keeping them). They are not wrong, just weight: a small app carries an
   enterprise account system. A lighter `--auth identity` preset would suit apps like this one.
3. **A second API version only for notes.** `ApiVersions` ships `V2` and a `v2` document that only
   the notes example uses. With notes gone, an empty v2 document stays unless you edit it.

## Confusing: what cost time

1. **Validation silently skips internal types.** Request records were `internal` (the natural
   choice in one project), and .NET 10's built-in validation ignored every attribute on them
   without a warning: an empty name booked fine. Only an integration test caught it. AGENTS.md says
   "the built-in validation runs them". Suggest saying the type must be `public`, plus a test that
   every endpoint body type appears in the generated validation resolver.
2. **`docker compose up` needs a filled-in `.env` first** (`DATAPROTECTION_CERTIFICATE`,
   `EMAIL_FROM`, `SMTP_HOST`). That is right for production, but there is no one-command way to try
   the image. A `compose.demo.yaml` was added here for that.
3. **Enums serialise as numbers.** `DayOfWeek` came out as 0 to 6 and the hours page showed
   everyone as off. Each enum property needed `JsonStringEnumConverter`. Suggest strings by default.
4. **Password rules beyond the README.** The README says 12 characters or more; Identity also wants
   a digit and an uppercase letter, so the seed password failed at start-up.
5. **The audit columns do not fit customer rows.** `CreatedBy` assumes a signed-in user, and the
   rule "never set `CreatedAt` by hand" clashes with sample data that needs past booking times.
   The booking entities skip those interfaces; the reason is written in AGENTS.md and
   `docs/database.md`.

## What a small business still needs that this app does not do

Online payment or deposits, SMS reminders, a waiting list, and more than one location. They were
left out on purpose ([needs.md](needs.md)); payment would be Ekin's `--billing` option.

## Demo-only (not counted for or against Ekin)

So that every visitor can change anything without others seeing it:

- `Demo:Enabled` turns it on. Each browser tab gets its own SQLite file, copied from a seeded
  template, named by a random id kept in the tab's `sessionStorage` and sent as `X-Demo-Session`.
  Closing the tab forgets the id; idle copies are deleted after 45 minutes.
- Emails go to an in-memory inbox per visitor (the "Emails" button in the bar), not out.
- The sign-in page offers the sample owner account in one click.
- The Ekin bar on top and its "How it's built" panel.

All of it lives in `src/Booking.Api/Demo/` and `web/src/demo/`, and a real deployment leaves it off.

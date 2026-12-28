# Database

SQLite through EF Core and Microsoft.Data.Sqlite. The context is `AppDbContext` in
`src/Booking.Api/Data`. SQLite suits one API instance on one machine, which is what a small business
runs. It has no row version, so `Appointment.Version` is a GUID the service changes on each write,
and it cannot sort `DateTimeOffset`, so `AppDbContext` stores those as UTC ticks.

## Connection string

`ConnectionStrings:Default` names the database file. Development uses `app.db` in the project
folder (`appsettings.Development.json`, ignored by git); compose sets `Data Source=/data/app.db` on
the `app-data` volume. The app refuses to start without it.

## Local database

None to start: in Development the app creates `app.db`, applies migrations on start
(`Database:MigrateOnStartup`) and adds the sample studio from `SampleData` with the owner `owner@linden.example` (`Database:SeedDevelopmentData`). Neither runs
in any other environment unless you turn it on. Delete `app.db` to start over.

## Migrations

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Booking.Api --context AppDbContext --output-dir Data/Migrations
```

A unit test fails when the model changes without a migration.

## Record metadata, soft delete and audit history

`AuditableEntityInterceptor` (in `Data/`) runs before every save. Opt an entity in with interfaces:

| Interface | What the save does |
| --- | --- |
| `IRecordMetadata` | Sets `CreatedAt` and `UpdatedAt` from `TimeProvider`, and `CreatedBy` and `UpdatedBy` from the signed-in user. |
| `ISoftDeletable` | Turns `Remove` into an update that sets `DeletedAt` and `DeletedBy`. |
| `IAudited` | Writes an `AuditEntry` in the same transaction: the action, each changed property's value before and after, the actor, the time and the trace id. |

A soft-deletable entity also needs a query filter named `SoftDelete.Filter`, as Ekin's template
shows, and its unique indexes filtered to rows that are not deleted. Read deleted rows with
`IgnoreQueryFilters([SoftDelete.Filter])`; restore one by setting `DeletedAt` back to null. A save
that changes nothing writes no audit entry.

Audit entries hold the values they record, so never mark an entity `IAudited` if it keeps secrets in
plain properties, and give audited entities keys you set before saving (`Guid.CreateVersion7()`). The booking entities use none of these interfaces:
customers are not users, so `CreatedBy` would be empty, and `Appointment.CreatedAt` is the time of
booking that `BookingService` sets (sample data needs past values). Cancelled appointments are kept
with a status rather than deleted, and erasing a customer anonymises their rows.
Roles with the `audit.read` permission read every entry at `GET /v1/admin/audit`.

Soft-deleted rows and audit entries are kept until you delete them. Plan a retention rule (for
example a nightly job that purges rows deleted more than 90 days ago) before the tables grow large.

## Applying migrations in production: the migration bundle

The app does not migrate itself in production. The `migrator` stage of the `Dockerfile` builds a
[migration bundle](https://learn.microsoft.com/ef/core/managing-schemas/migrations/applying#bundles),
a single executable that applies pending migrations and exits. In `compose.yaml` the `migrate`
service runs it after the database is healthy, and the API starts only when it succeeds.

1. Back up first: `./scripts/backup.sh`.
2. `docker compose up -d --build` builds both images, runs `migrate`, then restarts `api`.
3. If `migrate` fails, the old API keeps running: `docker compose logs migrate`.

Write migrations so the previous API version still works against the new schema (add columns as
nullable, backfill, then tighten in a later release). That keeps rollbacks to an image tag change.

## Backups

`scripts/backup.sh` copies the database with SQLite's online backup (safe while the API writes) to
`backups/` and deletes copies older than 14 days (`KEEP_DAYS`). Run it nightly from cron on the host:

```bash
15 3 * * * cd /srv/booking && ./scripts/backup.sh >> backups/backup.log 2>&1
```

Copy `backups/` off the machine too (for example with `rclone` to object storage): a backup on the
same SD card or disk as the database is not a backup.

Restore into the running database:

```bash
docker compose stop api
docker run --rm -v booking_app-data:/data -v "$PWD/backups:/backups:ro" alpine:3.22 \
  sh -c 'cp /backups/<file>.db /data/app.db && rm -f /data/app.db-wal /data/app.db-shm && chown 1654 /data/app.db'
docker compose start api
```

Test a restore every few months on a scratch machine.

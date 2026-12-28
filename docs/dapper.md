# Hand-written SQL with Dapper

EF Core is the default for every query and every write. Reach for [Dapper](https://github.com/DapperLib/Dapper)
(Apache-2.0) only for a read path you have measured as hot, where EF's generated SQL or its
materialization costs too much: a large export, a dashboard aggregate, a report with window functions.

## Rules

- **Reads only.** Writes go through `AppDbContext`, so `AuditableEntityInterceptor` stamps record
  metadata, turns deletes into soft deletes and writes the audit history. SQL that writes skips all three.
- **Filter soft-deleted rows yourself.** EF adds `"DeletedAt" IS NULL` from the `SoftDelete` query
  filter; your SQL must say it.
- **Filter by owner yourself.** Every query a user reaches must filter to what that caller may see,
  as the EF queries do.
- **Parameters, never string building.** Values go in `@Name` parameters. Only identifiers you chose
  (a column from an allow-list, as `SortFields` does) may be put into the SQL text.
- **Use the context's connection.** `db.Database.GetDbConnection()` reuses the connection string,
  the pool and any open transaction. Do not open your own connection.
- **Keep a test** that compares the result with the same query through EF, so a model change that
  breaks the SQL fails the build instead of production.

## Setup

Add the package to `Directory.Packages.props` and the API project:

```xml
<PackageVersion Include="Dapper" Version="2.1.89" />
```

```xml
<PackageReference Include="Dapper" />
```

## Example

This app has no Dapper query: the free-time search reads a few rows per person and day, and EF is
fast enough there. Ekin's template has a worked example in its own `docs/dapper.md`; copy its shape
(query next to the feature, a record for the row, the context's connection, a test against EF) if
a read path here is ever measured as hot.

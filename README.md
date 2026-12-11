# efcore-query-tag-ledger

Tag every EF Core query with a stable call-site fingerprint and keep a local ledger of query shapes per build, so you can see which LINQ queries appeared, disappeared or changed SQL between releases.

## Why

A harmless-looking LINQ refactor (`OrderBy` moved, an `Include` added, a projection widened) can change the generated SQL without failing a single test. Code review shows the C# diff, not the SQL diff. This library records the SQL shape of every query your integration tests execute, keyed by the source location that issued it, and the `query-ledger` CLI turns the difference between two builds into a Markdown report you can post on the pull request.

## What it does

- `CallSiteTagInterceptor` - a `DbCommandInterceptor` that prepends `-- query-ledger: fp=<hash> site=<file:line> member=<name>` to every command and records it.
- `SqlNormalizer` - strips comments, literals and parameter names (`@p0`, `@__id_0`, `:id`, `$1`, `?`), collapses whitespace, upper-cases unquoted words and folds `IN (...)` lists so a query has the same shape no matter what values it ran with.
- `QueryFingerprint` - first 16 hex characters of SHA-256 over the normalized SQL.
- `QueryLedger` - SQLite store of fingerprint, normalized SQL, first-seen build and hit count per build and call site.
- `LedgerDiff` / `DiffFormatter` - compare two builds and render added, removed and changed call sites as Markdown or plain text.

Call sites are matched across builds by `file#member`, not by line number, so unrelated edits that shift code do not show up as changes.

## Install

```bash
dotnet add package EfCoreQueryTagLedger
dotnet tool install --local EfCoreQueryTagLedger.Cli
```

## Quick start

```csharp
services.AddDbContext<ShopContext>(o => o
    .UseSqlServer(connectionString)
    .UseQueryLedger(l => l
        .Store("artifacts/ledger.db")
        .Build(Environment.GetEnvironmentVariable("BUILD_VERSION") ?? "dev")
        .RelativeTo(repoRoot)));
```

Gate the ledger with `Enabled` so it stays inert outside CI. When disabled, `UseQueryLedger` creates no file and adds no interceptor:

```csharp
    .UseQueryLedger(l => l.Enabled(Environment.GetEnvironmentVariable("CI") == "true"))
```

Capture the call site at compile time with `TagCallSite()` (uses `CallerFilePath`, `CallerLineNumber` and `CallerMemberName`):

```csharp
var orders = await db.Orders
    .Where(o => o.CustomerId == id)
    .TagCallSite()
    .ToListAsync();
```

Untagged queries fall back to a stack walk that picks the first frame outside EF Core, `System.*` and `Microsoft.*`. Switch it off with `.StackWalk(false)`; untagged queries are then keyed by their fingerprint. Use `.IgnoreNamespace("MyApp.Data.Repositories.Base")` to skip shared repository layers.

### In CI

Run the integration tests once per build label, keep `ledger.db` as a cached artifact, then:

```bash
dotnet query-ledger diff --store artifacts/ledger.db --from 1.4.1 --to 1.4.2 \
  --format markdown --output artifacts/query-ledger.md --fail-on-change
```

Post `artifacts/query-ledger.md` as a PR comment (for example with `gh pr comment --body-file`). Exit codes: `0` no changes (or no `--fail-on-change`), `1` changes found, `2` usage error, `3` ledger error (the store is not a readable query ledger, or the output cannot be written).

Other commands:

```bash
dotnet query-ledger builds --store ledger.db
dotnet query-ledger show --build 1.4.2 --store ledger.db
```

## Out of scope

Performance timing, production telemetry export and SQL Server plan capture.

## Roadmap

- Folding of multi-row `VALUES` lists and EF batch statements
- Ledger merge for sharded/parallel CI jobs
- JSON output and a GitHub Actions example workflow
- Pruning of old builds and a `--baseline latest` shortcut
- Per-assembly opt-out attribute for generated or vendor code

## License

MIT

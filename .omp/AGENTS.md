# Identity

Greenfield ASP.NET Core DDD skeleton for an identity/auth service. There is **no domain
code yet**: no controllers, no handlers, no aggregates, no EF migrations. Read this file
as the shape of the scaffold, not as a description of features.

Stack: .NET 10 (SDK pinned `10.0.100`, rollForward `latestFeature`) · MediatR 12 ·
FluentValidation 12 · ErrorOr 2 · Mapperly 4 · EF Core 10 + Npgsql (PostgreSQL write model) ·
MongoDB.Driver 3 (read model) · Redis via `IDistributedCache` · JWT bearer · Serilog ·
OpenAPI + Scalar. CAP/Hangfire are referenced but not wired (see Gotchas).

## Commands

| Task | Command |
|---|---|
| Build | `dotnet build Identity.sln` |
| Test | `dotnet test Identity.sln` |
| Single test class | `dotnet test Identity.sln --filter FullyQualifiedName~ValidationBehaviorTests` |
| Run API | `dotnet run --project host/Identity.Api` → http://localhost:5080/scalar |
| Infrastructure | `docker compose up -d --wait` (postgres, mongo, redis, rabbitmq) |
| Stop infra | `docker compose down` |
| Scaffold targets | `make help` |

`dotnet ef` is a local tool (`dotnet-tools.json`, 10.0.15). The EF Design package lives in
the **Api** project, so migrations must name it as startup project — untested here, no
`Migrations/` exists yet:

```bash
dotnet ef migrations add <Name> --project src/Identity.Infrastructure.Persistence --startup-project host/Identity.Api
```

## Architecture

Entry point is `host/Identity.Api/Program.cs`; all wiring hangs off `AddApi` in
`host/Identity.Api/DependencyInjection.cs`, which calls one `Add*` extension per project.

- `src/Identity.Domain` — depends on nothing.
- `src/Identity.Contracts` — public request/response DTOs, depends on nothing.
- `src/Identity.Application` — commands/queries/handlers/validators, depends on Domain only,
  **never** on Contracts. MediatR + validation pipeline live here.
- `src/Identity.Infrastructure.{Persistence, Persistence.ReadModel, Cache}` — each references
  Application only; they are adapters, not a layer.
- `host/Identity.Api` — references every project, maps Application results to Contracts DTOs.

Full dependency rules: `ARCHITECTURE.md`. Keep them in sync; do not restate them elsewhere.

## Conventions that differ from the defaults

- Every project exposes `DependencyInjection.cs` with `public static IServiceCollection AddX(...)`;
  the Api aggregates them. No `[assembly: ...]` registration, no `IHostedService` wiring.
- `ConfigureAwait(false)` on every `await`, including in the Api. House style.
- File-scoped namespaces, 4-space indent, braces on their own line (`.editorconfig`).
- `TreatWarningsAsErrors` + Meziantou.Analyzer are on: a new package can fail the build.
  Fix the warning; do not disable the analyzer or add `NoWarn`.
- Handlers return `ErrorOr<T>`. Validation lives in FluentValidation validators, surfaced by
  `ValidationBehavior` (throws) and translated to 400 `application/problem+json` by
  `host/Identity.Api/ValidationExceptionHandler.cs`. Unexpected errors become 500 via `AddProblemDetails`.
- EF stores use snake_case (`UseSnakeCaseNamingConvention`); entity configs are picked up from
  the assembly, so add `IEntityTypeConfiguration<T>` classes rather than fluent calls in `OnModelCreating`.
- Missing required configuration throws `InvalidOperationException` at startup. Never add a
  silent fallback, default endpoint, or hardcoded credential.
- Unit tests: xunit in `tests/Identity.UnitTests`, referencing Application only. `Program` is
  declared `public partial` so a `WebApplicationFactory` host can be added later; none exists yet.

## Gotchas

- **`Makefile` is a template generator, not a build script for the current tree.** Every file
  except `Makefile` was written from a `define` block; each rule is guarded by
  `$(if $(wildcard X),,$(file >X,...))`, so an existing file is never overwritten. Editing a
  define does **not** change the repo — edit the live file. The defines only matter for a
  fresh `make init PROJECT=<Name>`.
- `PROJECT ?= Kasio` in the Makefile. Pass `PROJECT=Identity` to any generating target, or you
  scaffold a second project tree next to this one.
- CAP, `DotNetCore.CAP.RabbitMQ`/`PostgreSql` and `Hangfire.AspNetCore`/`PostgreSql` are in
  `host/Identity.Api/Identity.Api.csproj` but no `AddCap`/`UseCap`/`AddHangfire` call exists.
  The message bus and job server are currently inert — wiring them is unimplemented work,
  not a config change. `Newtonsoft.Json` is pinned only to keep Hangfire's transitive 11.x
  (NU1903) out.
- Health endpoints: `/health/live` (no checks) and `/health/ready` (postgres, mongo, redis,
  tag `ready`, 3s timeout each). Adding a dependency means adding a tagged check.

## Done

`dotnet build Identity.sln` reports 0 warnings and `dotnet test Identity.sln` is green.
Layer rules in `ARCHITECTURE.md` still hold.

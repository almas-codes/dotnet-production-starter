# AGENTS.md

## Purpose
`dotnet-production-starter` is a starter template for ASP.NET Core Web APIs. It uses Vertical Slice Architecture: code is grouped by feature (for example `Orders`), not by technical layer, so adding an endpoint touches one folder instead of several projects. It ships one sample feature, Orders, which shows the main patterns: Minimal API endpoints, CQRS through MediatR, EF Core for writes, Dapper for reads, an outbox table written in the same transaction as the order, global `ProblemDetails` error handling, and integration tests against a real PostgreSQL database.

## Tech stack
- .NET SDK 10 (`net10.0`, verified with SDK 10.0.401), C# with `Nullable` and `ImplicitUsings` enabled in every project. Solution file: `ProductionStarter.slnx` (XML solution format).
- ASP.NET Core Minimal APIs and Swashbuckle 10.2.3 (Swagger UI is enabled only in Development).
- MediatR 14.2.0 (in Features) and MediatR.Contracts 2.0.1 (in Core, for `INotification`).
- EF Core with Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3, plus Dapper 2.1.89.
- Tests: xUnit 2.9.3, FluentAssertions 8.11.0, Microsoft.AspNetCore.Mvc.Testing 10.0.12.
- No `Directory.*.props`, central package management, `.editorconfig`, CI workflow, Dockerfile, or docker-compose file.

## Repo map
| Path | Responsibility |
|---|---|
| `ProductionStarter.Core/` | Plain entities (`Entities/Order.cs`, `OrderItem.cs`, `OutboxMessage.cs`) and domain events (`Events/OrderCreatedEvent.cs`). No infrastructure code. |
| `ProductionStarter.Infrastructure/` | `Data/AppDbContext.cs` (EF Core), `Data/ISqlConnectionFactory.cs` and `SqlConnectionFactory.cs` (Npgsql for Dapper), and `DependencyInjection.AddInfrastructure()`. |
| `ProductionStarter.Features/` | Vertical slices: `Orders/Commands/*` and `Orders/Queries/*`. `DependencyInjection.cs` provides `AddFeatures()` (MediatR assembly scan) and `MapFeatureEndpoints()`. |
| `ProductionStarter.Api/` | Composition root: `Program.cs`, `Middleware/GlobalExceptionHandler.cs`, `appsettings*.json`, and `Properties/launchSettings.json` (http://localhost:5187, https://localhost:7058). |
| `ProductionStarter.IntegrationTests/` | `WebApplicationFactory<Program>` tests that call the real HTTP endpoints. |

Dependency direction: `Api -> Features, Infrastructure`; `Features -> Core, Infrastructure`; `Infrastructure -> Core`; `IntegrationTests -> Api`. Core depends on no other project. Keep it that way.

## Commands (run from repo root)
- Build: `dotnet build ProductionStarter.slnx` (verified: 0 warnings, 0 errors).
- Test: `dotnet test ProductionStarter.slnx` (verified: 1 test passes). Requires PostgreSQL on `localhost:5432` with user `postgres` and password `admin`. The fixture drops and recreates the database `test_production_starter`.
- Run: `dotnet run --project ProductionStarter.Api` (unverified). Uses `ConnectionStrings:DefaultConnection` in `ProductionStarter.Api/appsettings.json`. Swagger is at `/swagger` in Development.
- Format check: `dotnet format ProductionStarter.slnx --verify-no-changes` runs, but it currently reports existing whitespace/line-ending issues. Format only the files you change.
- Benchmarks and lint: none exist.

## Architecture and request flow
1. `Program.cs` calls `AddInfrastructure(configuration)` and then `AddFeatures()`. It registers `GlobalExceptionHandler` and `AddProblemDetails()`, runs `Database.EnsureCreated()` at startup (there are no migrations), and then calls `app.MapFeatureEndpoints()`.
2. Each endpoint is a static class with `MapEndpoint(IEndpointRouteBuilder app)`. The class binds the request and calls `IMediator.Send(...)`. It returns `Results.*` and declares `.WithName/.WithTags/.Produces*`.
3. Write path: `CreateOrderEndpoint` (POST `/api/orders`) sends `CreateOrderCommand` to `CreateOrderCommandHandler`. The handler adds an `Order` and its items through `AppDbContext`. It serializes `OrderCreatedEvent` into an `OutboxMessage` and saves both in one `SaveChangesAsync`, then returns `201 Created` with `Location: /api/orders/{id}`.
4. Read path: `GetOrderByIdEndpoint` (GET `/api/orders/{id:guid}`) sends `GetOrderByIdQuery` to `GetOrderByIdQueryHandler`. The handler runs raw SQL through Dapper on `ISqlConnectionFactory` and returns the `OrderResponse` record, or `404` when the result is null.
5. Unhandled exceptions are logged by `GlobalExceptionHandler` and returned as a `500` `ProblemDetails`.
6. Outbox: messages are only written. No background processor publishes them yet (`ProcessedOnUtc` and `Error` are never set).

## Conventions
- Namespaces match folders (`ProductionStarter.Features.Orders.Commands`). Each type has its own file, and file names match type names.
- Slice naming: `<Verb><Noun>Command|Query`, `...Handler`, `...Endpoint`, `...Dto` for request parts, `...Response` for read models.
- Commands, queries, DTOs, responses, and events are positional `record`s. Entities are mutable classes with `{ get; set; }` and `string.Empty` defaults.
- DI uses constructor injection into `private readonly _field`s. Each project exposes one `DependencyInjection` static class with `Add*`/`Map*` extension methods. Registrations are scoped.
- Everything is async and takes a `CancellationToken` (`ct` in endpoints, `cancellationToken` in handlers), which is passed down to EF Core and MediatR.
- Writes use EF Core. Reads use Dapper with raw SQL. PostgreSQL identifiers are double-quoted PascalCase (`"Orders"`, `"Id"`) because EF creates them that way.
- IDs are `Guid.NewGuid()` and timestamps are `DateTime.UtcNow`. `TenantId` is hard-coded to `"Default"`.
- Errors: do not catch exceptions in handlers; let `GlobalExceptionHandler` produce the `ProblemDetails`. Return `Results.NotFound()` for missing resources.
- Tests: xUnit `[Fact]`, `IClassFixture<CustomWebApplicationFactory>`, Arrange/Act/Assert comments, FluentAssertions `.Should()`, and an HTTP round-trip through `HttpClient`.

## Where to change X
- **Add an endpoint or feature:** create `ProductionStarter.Features/<Feature>/Commands|Queries/` containing a `<Name>Command|Query` record, a handler, and a static `<Name>Endpoint` class. Then add `<Name>Endpoint.MapEndpoint(app);` in `ProductionStarter.Features/DependencyInjection.cs` (`MapFeatureEndpoints`). Handlers are found by the assembly scan.
- **Add an entity or table:** add the class in `ProductionStarter.Core/Entities/`. Add a `DbSet<T>` and key config in `ProductionStarter.Infrastructure/Data/AppDbContext.cs`. `EnsureCreated()` does not change an existing database, so drop the dev database or introduce migrations.
- **Add a domain event:** add a record implementing `INotification` in `ProductionStarter.Core/Events/`, then write it to `OutboxMessages` inside the same `SaveChangesAsync` as the state change (see `CreateOrderCommandHandler`).
- **Add infrastructure (cache, auth, telemetry):** register it in `ProductionStarter.Infrastructure/DependencyInjection.cs` and add middleware in `ProductionStarter.Api/Program.cs`.
- **Add a test:** add a class in `ProductionStarter.IntegrationTests/` that uses `IClassFixture<CustomWebApplicationFactory>`. To replace a service, edit `ConfigureTestServices` in `CustomWebApplicationFactory.cs`.
- **Change error responses:** edit `ProductionStarter.Api/Middleware/GlobalExceptionHandler.cs`.

## Guardrails
- Do not edit `bin/`, `obj/`, or `TestResults/` (all gitignored). There are no generated files, migrations, or lock files.
- Keep `public partial class Program { }` at the end of `Program.cs`, because `WebApplicationFactory<Program>` needs it.
- Keep the existing routes, status codes, and the `OrderResponse` and `CreateOrderCommand` shapes. The tests and README depend on them.
- Keep the project dependency direction above, and do not reference Infrastructure from Core.
- Packages are referenced but not wired up: OpenTelemetry, Serilog, StackExchange.Redis, JwtBearer, HealthChecks, FeatureManagement, FluentValidation, and Testcontainers. Before claiming a feature exists, check that it is registered in `Program.cs` or a `DependencyInjection` class.
- Do not add packages or bump versions without being asked. Do not commit real connection strings.
- Before finishing, run `dotnet build ProductionStarter.slnx` and `dotnet test ProductionStarter.slnx`. The tests need local PostgreSQL.

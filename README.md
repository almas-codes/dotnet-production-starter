# Production Starter for .NET: ASP.NET Core, EF Core, OpenTelemetry, Serilog, Outbox

A production-ready ASP.NET Core 10 Web API starter using Vertical Slice Architecture, Minimal APIs, MediatR CQRS, EF Core with Dapper reads, a transactional outbox with a background publisher, OpenTelemetry tracing and metrics, Serilog logging, and EF Core migrations. It is also published as a `dotnet new` template.

Clone it or install it as a template, then add features one folder at a time.

## Features

- **Vertical Slice Architecture:** code is grouped by feature (`Orders`), not by technical layer. See [Architecture](#architecture).
- **Minimal APIs with CQRS:** endpoints send commands and queries through MediatR.
- **EF Core writes, Dapper reads:** the write side uses EF Core; the read side runs raw SQL with Dapper.
- **Transactional outbox:** the order and its event are saved in one transaction. A background publisher delivers the events. See [Outbox pattern](#outbox-pattern).
- **OpenTelemetry:** traces and metrics for ASP.NET Core, HttpClient, the runtime, and Npgsql, exported over OTLP. See [Observability](#observability).
- **Serilog:** structured logs, with a `RequestId` on every line for a request. See [Observability](#observability).
- **EF Core migrations:** applied automatically at startup.
- **Global error handling:** unhandled exceptions become `ProblemDetails` responses.
- **Integration tests:** `WebApplicationFactory` tests that run against a real PostgreSQL database.
- **`dotnet new` template:** `production-starter`, which renames every project to your name.

## What you get out of the box

| Concern | What is included |
|---|---|
| HTTP API | Minimal API endpoints, Swagger UI in Development, `X-Request-Id` on every response |
| Data | PostgreSQL, EF Core `AppDbContext`, migrations (`InitialCreate`), Dapper query factory |
| Events | Outbox table written with the order, MediatR publisher hosted in the API process |
| Observability | OpenTelemetry traces and metrics, OTLP exporter (optional), Serilog console logs, request logging |
| Errors | `GlobalExceptionHandler` and `ProblemDetails` |
| Tests | xUnit, FluentAssertions, `WebApplicationFactory`, outbox and telemetry tests |
| Packaging | `dotnet new production-starter` template |

## Quick start

Requirements: the .NET 10 SDK and PostgreSQL on `localhost:5432` (the sample connection string uses user `postgres` and password `admin`).

Run the API from a clone:

```bash
git clone https://github.com/almas-codes/dotnet-production-starter.git
cd dotnet-production-starter
dotnet run --project ProductionStarter.Api
```

Migrations run on startup, so the tables are created before the first request. Create an order with the request in [`ProductionStarter.Api/ProductionStarter.Api.http`](ProductionStarter.Api/ProductionStarter.Api.http), or with curl:

```bash
curl -i -X POST http://localhost:5187/api/orders -H "Content-Type: application/json" \
  -d '{"customerId":"customer-123","totalAmount":100,"items":[{"productId":"prod-1","quantity":2,"unitPrice":50}]}'
```

Create a new project from the template:

```bash
dotnet new install ./dotnet-production-starter
dotnet new production-starter -n MyShop -o MyShop
cd MyShop
dotnet build MyShop.slnx
```

Remove the template later with `dotnet new uninstall ./dotnet-production-starter`.

## Architecture

Each feature is a folder with its commands, queries, and endpoints. Projects depend in one direction:

```
Api  ->  Features  ->  Infrastructure  ->  Core
 |                                          ^
 +------>  Infrastructure  ----------------+
```

| Project | Contents |
|---|---|
| `ProductionStarter.Core` | Entities, domain events. No infrastructure code. |
| `ProductionStarter.Infrastructure` | EF Core `AppDbContext`, migrations, Dapper connection factory, Serilog and OpenTelemetry setup |
| `ProductionStarter.Features` | Feature slices (`Orders/Commands`, `Orders/Queries`) and the outbox publisher |
| `ProductionStarter.Api` | Composition root: `Program.cs`, middleware, settings |
| `ProductionStarter.IntegrationTests` | Endpoint, outbox, and telemetry tests |

To add a feature, see [`AGENTS.md`](AGENTS.md#where-to-change-x), which lists the change for each kind of work.

## Observability

**OpenTelemetry** is set up in [`ObservabilityExtensions.cs`](ProductionStarter.Infrastructure/Observability/ObservabilityExtensions.cs):

- Traces: ASP.NET Core server spans, HttpClient spans, and Npgsql spans for each database command (EF Core and Dapper both use Npgsql).
- Metrics: ASP.NET Core request metrics, HttpClient metrics, and runtime metrics.
- Export: OTLP. Set the collector endpoint in `ProductionStarter.Api/appsettings.json`:

```json
"OpenTelemetry": {
  "OtlpEndpoint": "http://localhost:4317"
}
```

Leave the value empty and nothing is exported. The default is gRPC on port 4317, which the OTLP collector accepts.

**Serilog** writes structured logs to the console. Each request's log lines include `RequestId`, and the same value is returned in the `X-Request-Id` response header. Serilog's request logging writes one summary line per request, for example `HTTP POST /api/orders responded 201`.

## Outbox pattern

When an order is created, `CreateOrderCommandHandler` writes the `Order` and an `OutboxMessage` in one `SaveChangesAsync`. Either both are saved or neither is.

`OutboxPublisherService`, a hosted background service in the API process, delivers the messages:

1. Start a transaction and select up to 20 rows where `ProcessedOnUtc IS NULL`, ordered by `OccurredOnUtc`, with `FOR UPDATE SKIP LOCKED`.
2. Deserialize each row using its `Type` name and publish it through MediatR's `IPublisher`.
3. Set `ProcessedOnUtc` on success, or set `Error` and leave the row for the next batch on failure.
4. Commit. Wait 2 seconds only when the batch was empty.

**Guarantees**

- **No lost events:** an event is stored in the same transaction as the order.
- **Several instances are safe:** `SKIP LOCKED` gives each instance its own rows, so no row is handled by two instances at once.
- **At-least-once delivery:** if the process crashes after publishing but before the commit, the batch is published again. Handlers must be idempotent.

**Limits**

- There is no dead-letter queue. A row that keeps failing is retried on every batch, and 20 or more such rows can hold back the rest.
- Publishing is in-process through MediatR. Sending events to a message broker needs a handler that forwards them.

## Configuration

| Setting | Where | Purpose |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `ProductionStarter.Api/appsettings.json` | PostgreSQL connection string. Migrations run against it at startup. |
| `OpenTelemetry:OtlpEndpoint` | `ProductionStarter.Api/appsettings.json` | OTLP collector URL. Empty disables the exporter. |

Environment variables override these settings, using `__` for nested keys:

```bash
ConnectionStrings__DefaultConnection="Host=localhost;Database=my_app;Username=postgres;Password=..."
OpenTelemetry__OtlpEndpoint="http://localhost:4317"
```

## Testing

Start PostgreSQL on `localhost:5432` (user `postgres`, password `admin`), then run:

```bash
dotnet test ProductionStarter.slnx
```

The tests use the database `test_production_starter`, which they drop and recreate through the migrations. Do not point the tests at a database you need to keep. The suite covers:

- Order creation and retrieval over HTTP
- The outbox publisher, including two publishers running at once and the failure path
- A telemetry smoke test that checks for server spans, database spans, request metrics, and the `X-Request-Id` header

## FAQ

**How do I set up the outbox pattern in ASP.NET Core?**
Write the domain event to an outbox table in the same `SaveChangesAsync` as the state change, then drain it with a background service. This repository does both: see `CreateOrderCommandHandler` and `OutboxPublisherService`, and the [Outbox pattern](#outbox-pattern) section above.

**How do I run several instances of the outbox publisher safely?**
Claim rows with `SELECT ... FOR UPDATE SKIP LOCKED` inside a transaction. The batch query in `ProductionStarter.Features/Outbox/OutboxProcessor.cs` does this, and `OutboxPublisherTests` runs two publishers against the same table.

**How do I set up OpenTelemetry with ASP.NET Core and EF Core?**
Call `AddOpenTelemetry()` with the ASP.NET Core and HttpClient instrumentation, add the `Npgsql` activity source (EF Core runs on Npgsql, so each SQL command becomes a span), and add an OTLP exporter. See [`ObservabilityExtensions.cs`](ProductionStarter.Infrastructure/Observability/ObservabilityExtensions.cs).

**How do I add Serilog request logging to an ASP.NET Core Minimal API?**
Call `builder.Services.AddSerilog(...)` so the `DiagnosticContext` is registered, set `Log.Logger`, then call `app.UseSerilogRequestLogging()`. Push a `RequestId` with `LogContext.PushProperty` in a middleware that runs before it.

**Does EF Core migrate the database on startup?**
Yes. `Program.cs` calls `Database.Migrate()` before the app starts listening. The first run creates the tables, and later runs apply only new migrations. To add a migration, run `dotnet ef migrations add <Name> --project ProductionStarter.Infrastructure --startup-project ProductionStarter.Api --output-dir Data/Migrations`.

**Can I use Dapper and EF Core in the same project?**
Yes. This starter writes with EF Core and reads with Dapper over `ISqlConnectionFactory`, so each side can use the tool that fits it.

**Is this a Clean Architecture template?**
No. It uses Vertical Slice Architecture: a feature's code is in one folder, and layers are kept to a few projects. The [Architecture](#architecture) section explains the dependency rules.

## Roadmap

- Dead-letter handling for outbox rows that keep failing
- Forwarding outbox events to a message broker
- Health checks

## License

No license file has been added to this repository yet, so the code is not licensed for reuse until one is added.

## Contributing

Ideas and pull requests are welcome. Run `dotnet build ProductionStarter.slnx` and `dotnet test ProductionStarter.slnx` before you open one.

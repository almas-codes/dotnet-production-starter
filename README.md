# Production-Ready .NET Architecture Starter 🚀

Start a production-grade ASP.NET Core application in 5 minutes.

I got tired of the usual "Clean Architecture" templates where I had to jump across 5 different projects (Domain, Application, Infrastructure, etc.) just to add a single database column or endpoint. So, I built this template using **Vertical Slice Architecture** combined with Minimal APIs.

It scales incredibly well for large projects because things that change together, stay together.

## What's in the box?
- **.NET 10 Minimal APIs:** Super fast, minimal boilerplate.
- **Vertical Slice Architecture:** Code is grouped by *Feature* (e.g., `Orders`), not by technical layers.
- **CQRS via MediatR:** Commands (writes) and Queries (reads) are strictly separated.
- **PostgreSQL & EF Core:** Used for safe, transactional writes, with EF Core migrations applied on startup.
- **Dapper:** Used for blazing-fast reads directly from the database.
- **The Outbox Pattern:** The order and its event are saved in one transaction. A background publisher delivers the events through MediatR. Several instances can run at once.
- **Global Error Handling:** Clean `ProblemDetails` responses out of the box.
- **OpenTelemetry & Serilog:** Traces and metrics over OTLP (set `OpenTelemetry:OtlpEndpoint`), structured logs with a `RequestId` on every line.
- **Integration Tests:** End-to-end tests against a real PostgreSQL database.

---

## 🧩 Use it as a template

Install the template from a local clone, then create a project with your own name:

```bash
dotnet new install ./dotnet-production-starter
dotnet new production-starter -n MyShop -o MyShop
```

`-n` sets the name used for every project, namespace and file, so `ProductionStarter.Api` becomes `MyShop.Api`. To remove it later, run `dotnet new uninstall ./dotnet-production-starter`.

---

## 🛠️ How to Add a New Feature / Endpoint

One of the best things about Vertical Slice Architecture is how easy it is to add a new feature. You don't need to touch 10 files across the solution. Everything lives in one place.

Let's say you want to add **Products**. The sample only has `Orders`, so the first step adds the table.

**Step 1: Add the entity and its table**
Create `ProductionStarter.Core/Entities/Product.cs`:
```csharp
namespace ProductionStarter.Core.Entities;

public class Product
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}
```
In `ProductionStarter.Infrastructure/Data/AppDbContext.cs`, add `public DbSet<Product> Products => Set<Product>();` and `modelBuilder.Entity<Product>().HasKey(p => p.Id);` to `OnModelCreating`. Then generate the migration:
```bash
dotnet ef migrations add AddProducts --project ProductionStarter.Infrastructure --startup-project ProductionStarter.Api --output-dir Data/Migrations
```
(`dotnet ef` needs the `dotnet-ef` tool: `dotnet tool install --global dotnet-ef`.) The app applies pending migrations on startup.

**Step 2: Create the Feature Folder**
Inside the `ProductionStarter.Features` project, create a new folder: `ProductionStarter.Features/Products/Commands/`.

**Step 3: Define your Command**
Create `CreateProductCommand.cs`:
```csharp
using MediatR;

namespace ProductionStarter.Features.Products.Commands;

public record CreateProductCommand(string Name, decimal Price) : IRequest<Guid>;
```

**Step 4: Handle the Logic**
Create `CreateProductCommandHandler.cs` to handle the database write using EF Core:
```csharp
using MediatR;
using ProductionStarter.Core.Entities;
using ProductionStarter.Infrastructure.Data;

namespace ProductionStarter.Features.Products.Commands;

public class CreateProductCommandHandler : IRequestHandler<CreateProductCommand, Guid>
{
    private readonly AppDbContext _dbContext;

    public CreateProductCommandHandler(AppDbContext dbContext) { _dbContext = dbContext; }

    public async Task<Guid> Handle(CreateProductCommand request, CancellationToken cancellationToken)
    {
        var product = new Product { Id = Guid.NewGuid(), Name = request.Name, Price = request.Price };
        _dbContext.Products.Add(product);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return product.Id;
    }
}
```

**Step 5: Expose the Endpoint via Minimal API**
Create `CreateProductEndpoint.cs` and wire it up to MediatR:
```csharp
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ProductionStarter.Features.Products.Commands;

public static class CreateProductEndpoint
{
    public static void MapEndpoint(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/products", async (CreateProductCommand command, IMediator mediator, CancellationToken ct) =>
        {
            var id = await mediator.Send(command, ct);
            return Results.Created($"/api/products/{id}", new { Id = id });
        })
        .WithTags("Products");
    }
}
```

**Step 6: Register the Endpoint**
Open `ProductionStarter.Features/DependencyInjection.cs` and map your new endpoint inside `MapFeatureEndpoints()`:
```csharp
CreateProductEndpoint.MapEndpoint(app);
```
That's it! You've just added a production-ready endpoint, and its code lives in one folder.

---

## Getting Started

1. Clone this repository.
2. Update the connection string in `ProductionStarter.Api/appsettings.json` to point to your local PostgreSQL instance.
3. Run the API:
```bash
dotnet run --project ProductionStarter.Api
```
4. Migrations run on startup, so the tables exist before the first request. Hit the `/api/orders` endpoints (see `ProductionStarter.Api/ProductionStarter.Api.http`) right away.

To run the tests, start PostgreSQL on `localhost:5432` (user `postgres`, password `admin`) and run `dotnet test ProductionStarter.slnx`. The tests drop and recreate `test_production_starter`.

## Contributing
If you've got ideas on how to make this template even better, feel free to open a PR!

---

### SEO & Keywords
*ASP.NET Core 10 Web API Template, Vertical Slice Architecture C#, CQRS MediatR Example .NET, Dapper vs EF Core CQRS, Open Source .NET Boilerplate, Production Ready .NET Microservices, PostgreSQL EF Core Outbox Pattern, Minimal API Best Practices, OpenTelemetry C# Setup, High Performance API .NET 10, Enterprise .NET Architecture Github.*

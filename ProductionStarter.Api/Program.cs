using ProductionStarter.Features;
using ProductionStarter.Infrastructure;
using ProductionStarter.Infrastructure.Data;
using ProductionStarter.Infrastructure.Observability;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Serilog.Context;

var builder = WebApplication.CreateBuilder(args);

builder.AddObservability();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddFeatures();

builder.Services.AddExceptionHandler<ProductionStarter.Api.Middleware.GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

// Every log line written during a request carries RequestId; the same id is returned to the caller.
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Request-Id"] = context.TraceIdentifier;
    using (LogContext.PushProperty("RequestId", context.TraceIdentifier))
    {
        await next();
    }
});
app.UseSerilogRequestLogging();

app.MapFeatureEndpoints();

app.Run();

public partial class Program { }

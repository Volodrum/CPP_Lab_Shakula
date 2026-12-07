using System.Text.Json;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Api.Health;

// Тиждень 14: /health на вбудованому механізмі ASP.NET Core (AddHealthChecks + MapHealthChecks) замість
// MapGet, що завжди відповідав «ok». Перевірка "db" відкриває з'єднання з SQLite через AppDbContext,
// тож 200 означає «процес живий і база доступна», а 503 — «процес живий, але БД ні» (наприклад, том не змонтовано).
// Цей адрес опитують healthcheck у docker-compose.yml і depends_on сервісу web.
public static class HealthEndpoint
{
    public const string Route = "/health";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("db");
        return services;
    }

    public static IEndpointConventionBuilder MapApiHealthChecks(this IEndpointRouteBuilder app) =>
        app.MapHealthChecks(Route, new HealthCheckOptions { ResponseWriter = WriteAsync });

    // {"status":"healthy","checks":{"db":"healthy"},"durationMs":4} — без тексту винятків: їх видно лише в журналі.
    private static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var body = new
        {
            status = Name(report.Status),
            checks = report.Entries.ToDictionary(e => e.Key, e => Name(e.Value.Status)),
            durationMs = (int)report.TotalDuration.TotalMilliseconds
        };
        return JsonSerializer.SerializeAsync(context.Response.Body, body, Json, context.RequestAborted);
    }

    private static string Name(HealthStatus status) => status.ToString().ToLowerInvariant();
}

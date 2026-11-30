using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Endpoints;
using Api.Errors;
using Core.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

// Тиждень 13: контракт на межі Api — один формат помилок, явний camelCase, версіонування маршрутів.
public class ApiContractTests
{
    private const string Books = BookEndpoints.Route;          // /api/v1/books
    private const string Legacy = BookEndpoints.LegacyRoute;   // /api/books

    private static readonly string[] ProblemFields = ["type", "title", "status", "detail", "instance", "traceId"];

    private static SaveBookRequest ValidRequest() =>
        new("979" + Random.Shared.NextInt64(0, 10_000_000_000).ToString("D10"), "Кобзар", "Тарас Шевченко", 1840, 1);

    [Fact] // 404 на GET, PUT і DELETE — ProblemDetails з id у detail, а не порожнє тіло
    public async Task MissingId_OnGetPutDelete_Returns404ProblemDetails()
    {
        using var client = new ApiFactory().CreateClient();
        string url = $"{Books}/B-404";

        HttpResponseMessage[] responses =
        [
            await client.GetAsync(url),
            await client.PutAsJsonAsync(url, ValidRequest()),
            await client.DeleteAsync(url)
        ];

        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
            Assert.Equal(404, problem!.Status);
            Assert.Equal("Видання не знайдено.", problem.Title);
            Assert.Contains("B-404", problem.Detail);
            Assert.EndsWith($"{Books}/B-404", problem.Instance);
        }
    }

    [Fact] // самоперевірка 4: 400, 404 і 409 мають однаковий набір полів; 400 — ще й errors
    public async Task BadRequest_NotFound_Conflict_ShareProblemDetailsShape()
    {
        using var client = new ApiFactory().CreateClient();
        var duplicate = ValidRequest();
        await client.PostAsJsonAsync(Books, duplicate);

        JsonElement badRequest = await Body(await client.PostAsJsonAsync(Books, new { title = "", year = 3000 }));
        JsonElement notFound = await Body(await client.GetAsync($"{Books}/B-404"));
        JsonElement conflict = await Body(await client.PostAsJsonAsync(Books, duplicate));

        foreach (var (problem, status) in new[] { (badRequest, 400), (notFound, 404), (conflict, 409) })
        {
            Assert.Equal(status, problem.GetProperty("status").GetInt32());
            foreach (string field in ProblemFields.Where(f => !(status == 400 && f == "detail")))
                Assert.True(problem.TryGetProperty(field, out _), $"{status}: немає поля {field}");
            Assert.False(problem.TryGetProperty("exception", out _));
            Assert.False(problem.TryGetProperty("stackTrace", out _));
        }

        Assert.Equal(Api.Validation.ValidationFilterExtensions.Title, badRequest.GetProperty("title").GetString());
        Assert.All(badRequest.GetProperty("errors").EnumerateObject(),
            e => Assert.True(char.IsLower(e.Name[0]), $"ключ errors «{e.Name}» не в camelCase"));
    }

    [Fact] // імена JSON — camelCase і в списку, і в елементах
    public async Task Responses_UseCamelCasePropertyNames()
    {
        using var client = new ApiFactory().CreateClient();

        JsonElement page = await Body(await client.GetAsync($"{Books}?pageSize=1"));

        Assert.Equal(["items", "total", "page", "pageSize"], page.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "isbn", "title", "author", "year", "copies", "available"],
            page.GetProperty("items")[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact] // дод. завдання 3: старий маршрут працює, але повідомляє, що застарів, і куди переходити
    public async Task LegacyRoute_ServesV1_WithDeprecationHeaders()
    {
        using var client = new ApiFactory().CreateClient();

        var legacy = await client.GetAsync($"{Legacy}/B-001");
        var v1 = await client.GetAsync($"{Books}/B-001");

        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        Assert.Equal(await v1.Content.ReadAsStringAsync(), await legacy.Content.ReadAsStringAsync());
        Assert.Equal(BookEndpoints.DeprecatedSince, Assert.Single(legacy.Headers.GetValues("Deprecation")));
        Assert.Equal(BookEndpoints.SunsetDate, Assert.Single(legacy.Headers.GetValues("Sunset")));
        Assert.Contains("rel=\"successor-version\"", Assert.Single(legacy.Headers.GetValues("Link")));
        Assert.False(v1.Headers.Contains("Deprecation"));
    }

    [Fact] // POST на старий маршрут повертає Location старого ж маршруту — клієнт не «перестрибує» версію сам
    public async Task LegacyRoute_Post_ReturnsLegacyLocation()
    {
        using var client = new ApiFactory().CreateClient();

        var response = await client.PostAsJsonAsync(Legacy, ValidRequest());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.StartsWith($"{Legacy}/", response.Headers.Location?.OriginalString, StringComparison.Ordinal);
    }

    [Fact] // в OpenAPI лише v1: застарілий псевдонім не документується
    public async Task OpenApi_DescribesOnlyV1()
    {
        using var client = new ApiFactory().CreateClient();

        JsonElement paths = (await Body(await client.GetAsync("/openapi/v1.json"))).GetProperty("paths");

        Assert.True(paths.TryGetProperty(Books, out _));
        Assert.False(paths.TryGetProperty(Legacy, out _));
        Assert.True(paths.GetProperty($"{Books}/{{id}}").GetProperty("get").GetProperty("responses")
            .TryGetProperty("404", out _));
    }

    [Fact] // аргумент сутності з Core (рік 3000 у Book.Create) → 400, а не 500
    public async Task Handler_ArgumentExceptionFromCore_Returns400()
    {
        var exception = Assert.ThrowsAny<ArgumentException>(() => Book.Create("B-1", "9786171234567", "Т", 3000));

        var (status, problem) = await Handle(exception);

        Assert.Equal(400, status);
        Assert.Equal("Дані порушують правила доменної моделі.", problem.Title);
        Assert.DoesNotContain("Parameter", problem.Detail);
    }

    [Fact] // той самий тип винятку, але не з Core (баг у нашому коді чи бібліотеці) — це 500
    public async Task Handler_ArgumentExceptionOutsideCore_Returns500()
    {
        var exception = Assert.Throws<ArgumentException>(() => ThrowOutsideCore());

        var (status, problem) = await Handle(exception);

        Assert.Equal(500, status);
        Assert.DoesNotContain("секрет", problem.Detail);
    }

    [Fact] // доменне правило (стан бібліотеки) — 409 з повідомленням домену в detail
    public async Task Handler_DomainException_Returns409WithMessage()
    {
        var (status, problem) = await Handle(new Core.DomainException("Примірник C-1 уже видано."));

        Assert.Equal(409, status);
        Assert.Equal("Примірник C-1 уже видано.", problem.Detail);
    }

    private static void ThrowOutsideCore() => throw new ArgumentException("секрет внутрішньої бібліотеки");

    private static async Task<(int Status, ProblemDetails Problem)> Handle(Exception exception)
    {
        var writer = new CapturingProblemDetailsService();
        var handler = new ApiExceptionHandler(writer, NullLogger<ApiExceptionHandler>.Instance);
        var http = new DefaultHttpContext();

        Assert.True(await handler.TryHandleAsync(http, exception, CancellationToken.None));
        return (http.Response.StatusCode, writer.Problem!);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    private sealed class CapturingProblemDetailsService : IProblemDetailsService
    {
        public ProblemDetails? Problem { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Problem = context.ProblemDetails;
            return ValueTask.CompletedTask;
        }

        // ApiExceptionHandler викликає саме TryWriteAsync; реалізація за замовчуванням в інтерфейсі повертає false.
        public async ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            await WriteAsync(context);
            return true;
        }
    }
}

using Api.Contracts;
using Api.Validation;
using Core.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;

namespace Api.Endpoints;

// П'ять маршрутів CRUD над каталогом бібліотеки. Обробники тонкі: зв'язати параметри → викликати Core → вибрати
// HTTP-результат. Валідація — у фільтрі (до обробника), DomainException → 409 — в ApiExceptionHandler.
// Results<...> перелічує всі можливі відповіді: компілятор не дасть повернути щось поза списком,
// а OpenAPI бере звідси коди і схеми для Scalar.
//
// Тиждень 13:
//   • 404 — не порожнє тіло, а ProblemDetails з title/detail, як 400 і 409 (один формат для всіх помилок);
//   • версіонування маршрутів: /api/v1/books — основний шлях, /api/books — застарілий псевдонім тієї самої v1
//     (ті самі обробники, + заголовки Deprecation/Sunset/Link), прихований з OpenAPI.
public static class BookEndpoints
{
    public const string Route = "/" + BookRoutes.V1;
    public const string LegacyRoute = "/" + BookRoutes.Legacy;

    // RFC 9745: Deprecation — момент, з якого маршрут застарів (@unix-час); RFC 8594: Sunset — коли його приберуть.
    public const string DeprecatedSince = "@1795996800";          // 2026-11-30T00:00:00Z, тиждень 13
    public const string SunsetDate = "Wed, 30 Jun 2027 00:00:00 GMT";

    public static IEndpointRouteBuilder MapBooks(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup(Route)
            .WithTags("Books")
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                // У .NET 10 замість застарілого .WithOpenApi() (ASPDEPR002): спільний опис 500 для всіх операцій групи.
                operation.Responses ??= new OpenApiResponses();
                operation.Responses.TryAdd("500", new OpenApiResponse
                {
                    Description = "Неочікувана помилка: ProblemDetails без технічних деталей, лише traceId."
                });
                return Task.CompletedTask;
            });
        MapRoutes(v1, Route, documented: true);

        // Старі клієнти (curl-скрипти лаб. 10, Api.http) продовжують працювати, але бачать, що маршрут застарів.
        var legacy = app.MapGroup(LegacyRoute)
            .ExcludeFromDescription()
            .AddEndpointFilter(async (context, next) =>
            {
                IHeaderDictionary headers = context.HttpContext.Response.Headers;
                headers["Deprecation"] = DeprecatedSince;
                headers["Sunset"] = SunsetDate;
                headers.Link = $"<{Route}>; rel=\"successor-version\"";
                return await next(context);
            });
        MapRoutes(legacy, LegacyRoute, documented: false);

        return app;
    }

    private static void MapRoutes(RouteGroupBuilder group, string route, bool documented)
    {
        // GET /api/v1/books?author=&search=&sort=title&page=1&pageSize=20 — список з фільтрами, сортуванням і пагінацією.
        var list = group.MapGet("/", async Task<Ok<PagedResponse<BookDto>>> (
                [AsParameters] BookListQuery query, CatalogService catalog, CancellationToken ct) =>
            {
                CatalogPage page = await catalog.SearchAsync(query.ToQuery(), ct);
                return TypedResults.Ok(page.ToResponse());
            })
            .Validate<BookListQuery>();

        // GET /api/v1/books/{id} — одне видання або 404. Без обмеження типу: id — короткий рядок "B-001".
        var get = group.MapGet("/{id}", async Task<Results<Ok<BookDto>, ProblemHttpResult>> (
                string id, CatalogService catalog, CancellationToken ct) =>
                await catalog.GetAsync(id, ct) is { } entry
                    ? TypedResults.Ok(entry.ToDto())
                    : NotFound(id))
            .ProducesProblem(StatusCodes.Status404NotFound);

        // POST /api/v1/books — нове видання з copies примірниками: 201 + Location на GET /api/v1/books/{id}.
        var create = group.MapPost("/", async Task<Created<BookDto>> (
                SaveBookRequest request, CatalogService catalog, CancellationToken ct) =>
            {
                CatalogEntry created = await catalog.CreateAsync(request.ToDraft(), ct);
                return TypedResults.Created($"{route}/{created.Book.Id}", created.ToDto());
            })
            .Validate<SaveBookRequest>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        // PUT /api/v1/books/{id} — повна заміна. Те саме тіло вдруге дає той самий стан (ідемпотентність).
        var replace = group.MapPut("/{id}", async Task<Results<Ok<BookDto>, ProblemHttpResult>> (
                string id, SaveBookRequest request, CatalogService catalog, CancellationToken ct) =>
                await catalog.ReplaceAsync(id, request.ToDraft(), ct) is { } replaced
                    ? TypedResults.Ok(replaced.ToDto())
                    : NotFound(id))
            .Validate<SaveBookRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // DELETE /api/v1/books/{id} — 204; повторний DELETE — 404 (ресурсу вже немає).
        var delete = group.MapDelete("/{id}", async Task<Results<NoContent, ProblemHttpResult>> (
                string id, CatalogService catalog, CancellationToken ct) =>
                await catalog.DeleteAsync(id, ct)
                    ? TypedResults.NoContent()
                    : NotFound(id))
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        if (!documented)
            return; // імена операцій (operationId) мають бути унікальні — їх отримує лише v1

        list.WithName("ListBooks")
            .WithSummary("Список видань")
            .WithDescription("Фільтри author (частина імені автора) і search (назва, автор або ISBN); " +
                             "sort: title | author | year | copies, з мінусом — спадання; " +
                             "пагінація page/pageSize. Відповідь: { items, total, page, pageSize }.");
        get.WithName("GetBook").WithSummary("Видання за id");
        create.WithName("CreateBook").WithSummary("Додати видання")
            .WithDescription("409 — видання з таким ISBN уже є.");
        replace.WithName("ReplaceBook").WithSummary("Замінити видання")
            .WithDescription("copies — бажана кількість примірників: бракує — додаються, зайві вільні — вилучаються. " +
                             "409 — ISBN зайнятий іншим виданням, зміна ISBN при наявних примірниках " +
                             "або вилучення виданих примірників.");
        delete.WithName("DeleteBook").WithSummary("Вилучити видання")
            .WithDescription("Разом із вільними примірниками. 409 — є видані примірники або історія видач.");
    }

    // Той самий формат, що й 400/409: { type, title, status, detail, instance, traceId }.
    private static ProblemHttpResult NotFound(string id) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Видання не знайдено.",
        detail: $"Видання з id «{id}» немає в каталозі.");
}

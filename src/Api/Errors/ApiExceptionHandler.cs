using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Api.Validation;
using Core;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Api.Errors;

// Дод. завдання 3: один обробник винятків для всього API (викликає його UseExceptionHandler).
// Кожен виняток стає ProblemDetails (RFC 9457) з людським текстом; тип винятку, stack trace і шляхи
// з диска клієнт не бачить ніколи — вони йдуть лише в журнал сервера.
//   DomainException                         → 409 Conflict  (правило бібліотеки: дубль ISBN, видані примірники)
//   ArgumentException, кинутий у Core       → 400           (інваріант сутності: рік, ISBN — те, що мав зловити валідатор)
//   BadHttpRequestException + JsonException → 400 з errors  ("copies":"abc" — помилка біля поля Copies)
//   BadHttpRequestException                 → 400           (порожнє тіло, page=abc)
//   решта                                   → 500           (загальний текст + traceId для пошуку в журналі)
public sealed class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Клієнт сам закрив з'єднання — відповідати нікому.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
            return true;

        ProblemDetails problem = exception switch
        {
            DomainException domain => Conflict(domain),
            ArgumentException argument when ThrownByCore(argument) => InvalidArgument(argument),
            BadHttpRequestException { InnerException: JsonException json } => InvalidJson(json),
            BadHttpRequestException bad => BadRequest(bad),
            _ => Unexpected(exception)
        };

        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
    }

    private ProblemDetails Conflict(DomainException exception)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Доменна відмова: {Message}", exception.Message);
        return new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Операція суперечить правилам бібліотеки.",
            Detail = exception.Message // повідомлення доменних винятків пишуться для людини і без технічних деталей
        };
    }

    // Тиждень 13: аргументи фабрик сутностей (Book.Create, BookCopy.Register) — помилка запиту, а не стану
    // бібліотеки, тому 400, а не 409. Зазвичай до Core такі дані не доходять (їх зупиняє FluentValidation),
    // але якщо валідатор і домен розійдуться, клієнт отримає 400 з поясненням, а не 500.
    // ArgumentException з самого ASP.NET чи EF (баг у нашому коді) лишається 500 — тому перевірка, де кинуто.
    private static ProblemDetails InvalidArgument(ArgumentException exception) => new()
    {
        Status = StatusCodes.Status400BadRequest,
        Title = "Дані порушують правила доменної моделі.",
        Detail = exception.ParamName is { } name
            ? exception.Message.Replace($" (Parameter '{name}')", "", StringComparison.Ordinal)
            : exception.Message
    };

    // Місце кидка — перший кадр стеку поза BCL (ArgumentException.ThrowIfNull… живуть у System.Private.CoreLib).
    // Перевіряти «хоч один кадр із Core» не можна: CatalogService є в стеку будь-якого запиту, і виняток EF
    // зі сховища теж став би 400.
    private static bool ThrownByCore(Exception exception)
    {
        Assembly? origin = new StackTrace(exception).GetFrames()
            .Select(f => f.GetMethod()?.DeclaringType?.Assembly)
            .FirstOrDefault(a => a is not null && a != typeof(object).Assembly);
        return origin == typeof(DomainException).Assembly;
    }

    // Тіло — JSON, але поле не того типу: "$.copies" → ключ "Copies", як у валідатора
    // (у відповіді обидва стають "copies" через DictionaryKeyPolicy = camelCase).
    private static HttpValidationProblemDetails InvalidJson(JsonException exception)
    {
        string field = FieldFromPath(exception.Path);
        return new HttpValidationProblemDetails(new Dictionary<string, string[]>
        {
            [field] = [field == "body"
                ? "Тіло запиту не є коректним JSON-об'єктом."
                : "Значення має неправильний тип або формат."]
        })
        {
            Status = StatusCodes.Status400BadRequest,
            Title = ValidationFilterExtensions.Title
        };
    }

    private static ProblemDetails BadRequest(BadHttpRequestException exception) => new()
    {
        Status = exception.StatusCode,
        Title = "Запит не вдалося розібрати.",
        Detail = "Тіло порожнє або не JSON, чи параметр запиту має неправильний тип (наприклад, page=abc)."
    };

    private ProblemDetails Unexpected(Exception exception)
    {
        logger.LogError(exception, "Неочікувана помилка під час обробки запиту");
        return new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Внутрішня помилка сервера.",
            Detail = "Запит не виконано. Повторіть пізніше; якщо помилка повторюється — повідомте traceId адміністратору."
        };
    }

    private static string FieldFromPath(string? path)
    {
        // "$.copies" → "Copies"; "$" або null (тіло — не об'єкт) → "body"; вкладене "$.a.b" → "A.b".
        string trimmed = (path ?? "$").TrimStart('$').TrimStart('.');
        return trimmed.Length == 0 ? "body" : char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }
}

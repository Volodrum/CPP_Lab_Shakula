# CrossApp

Наскрізний навчальний проєкт з дисципліни **«Крос-платформне програмування»**.

- **Студент**: Шакула Володимир, група ФЕІ-32с
- **Предметна область**: Бібліотека (варіант Б)
- **Репозиторій**: <https://github.com/Volodrum/CPP_Lab_Shakula>
- **Середовище вимірювань**: Windows 11 Home x64 (10.0.26200), .NET SDK 10.0.400, runtime .NET 10.0.11, dotnet-ef 10.0.15, bUnit 2.15.2

> Опис лабораторних 1–4 (з виводами консолі) — у [README_labs1-4.md](README_labs1-4.md), лабораторної 5 — у [README_lab05.md](README_lab05.md), 6 — у [README_lab06.md](README_lab06.md), 7 — у [README_lab07.md](README_lab07.md), 8 — у [README_lab08.md](README_lab08.md), 9 — у [README_lab09.md](README_lab09.md), 10 — у [README_lab10.md](README_lab10.md), 11 — у [README_lab11.md](README_lab11.md), 12 — у [README_lab12.md](README_lab12.md).

---

## Архітектура

Залежності спрямовані **всередину**, до доменної моделі. Стрілка `A → B` означає «A посилається на B» (перевірено `dotnet list <проєкт> reference`, а не назвами папок):

```
Core            нічого з наших проєктів і жодного NuGet-пакета (лише BCL)
Infrastructure  → Core                       EF Core + SQLite: AppDbContext, міграції, EfBookStore
Contracts       нічого                       DTO HTTP-контракту і маршрути (BookDto, SaveBookRequest, BookRoutes)
Api             → Core, Infrastructure, Contracts    Minimal API, мапінг, валідація, ProblemDetails, DI (composition root)
Cli             → Core                       консольний клієнт; файлове сховище й SampleData, БД не читає
Web             → Contracts                  Blazor-клієнт; з Api говорить лише по HTTP
Core.Tests → Core · Infrastructure.Tests → Infrastructure · Api.Tests → Api · Web.Tests → Web (+ Api для наскрізних тестів)
```

```mermaid
flowchart LR
    Web -->|HTTP /api/v1/books| Api
    Web --> Contracts
    Api --> Contracts
    Api --> Infrastructure
    Api --> Core
    Cli --> Core
    Infrastructure --> Core
```

**Інверсія залежностей.** Core оголошує абстракції сховища (`Core/Abstractions/IBookStore.cs`, `IBookStoreAsync.cs`), Infrastructure дає реалізацію (`Infrastructure/EfBookStore.cs`), а склеює їх лише `src/Api/Program.cs`:

```csharp
builder.Services.AddScoped<EfBookStore>();
builder.Services.AddScoped<IBookStore>(sp => sp.GetRequiredService<EfBookStore>());
builder.Services.AddScoped<IBookStoreAsync>(sp => sp.GetRequiredService<IBookStore>().AsAsync());
```

Заміна SQLite на PostgreSQL змінить `Infrastructure` (провайдер і міграції) та рядок підключення, але не Core. Цю межу охороняють тести `Core.Tests/ArchitectureTests` і `Infrastructure.Tests/InfrastructureArchitectureTests` (розділ 6).

**Бізнес-правило варіанта «Бібліотека»** («примірник не видається, якщо вже на руках») живе в Core: `src/Core/Domain/BookCopy.cs` → `BookCopy.Issue()` кидає `DomainException`, якщо `IsIssued`; його викликає `Loan.Open(...)` до створення видачі, а `LendingService.IssueCopy` лише координує. Унікальність ISBN — `CatalogService.EnsureIsbnFreeAsync`. Api нічого про SQL цих перевірок не знає: він перекладає `DomainException` у 409.

**Міграції EF Core** (DbContext у `src/Infrastructure`, конфігурація — з `src/Api`):

```bash
dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/Api
dotnet ef database update --project src/Infrastructure --startup-project src/Api
dotnet ef migrations list --project src/Infrastructure --startup-project src/Api   # InitialCreate, AddLoans
```

---

## Лабораторна робота 13. Рефакторинг за шарами, контракти API, .editorconfig

**Мета**: упорядкувати структуру перед завершальним етапом — залежності до домену, єдиний формат помилок на межі Api, однаковий стиль коду, без мертвого коду й необґрунтованих залежностей.

Виконано всі три додаткові завдання: `Directory.Build.props` (спільні `LangVersion`, `Nullable`, `TreatWarningsAsErrors`), тести-«вартові» архітектури, версіонування маршрутів `/api/v1/...`.

Робота велася в гілці `refactor/lab13` малими комітами (формат окремо, перенесення окремо від перейменувань), після кожного — `dotnet build` і `dotnet test`; гілку злито в `main` через `git merge --no-ff`.

### 1. Шари: що перевірено і що перенесено

```text
$ dotnet list src/Core/Core.csproj reference
There are no Project to Project references in project src/Core/Core.csproj.
$ dotnet list src/Core/Core.csproj package
Project 'Core' has the following package references
   [net10.0]: No packages were found for this framework.
   [net8.0]: No packages were found for this framework.
```

EF Core уже на тижні 11 жив у `src/Infrastructure`, тож DbContext переносити не довелося. Переміщено й перейменовано інше:

| Тип | Звідки → куди | Чому |
| :-- | :------------ | :--- |
| `EnvironmentInfo`, `EnvironmentReport` | `src/Core` → `src/Cli` | опис процесу для консолі (`--info`), а не домен; ціль Core тепер читається з `TargetFrameworkAttribute` замість `#if` |
| `SynchronizedBookStore` | `src/Core/Storage` → `tests/Core.Tests` | з лаб. 11 у робочому коді не викликався (Api — Scoped `EfBookStore`); єдиний споживач — тест паралельних POST |
| `Core.Dto.BookDto`, `BookCopyDto`, `LoanDto`, `ReaderDto`, `LibraryItemDto` | `Core.Dto` → `Core.Records` (`BookRecord`, …) | у рішенні було два різні `BookDto` (файловий формат і HTTP-контракт); JSON файлів не змінився |
| `ImportResult<T>` | `Core.Dto` → `Core.Import` | результат імпорту, а не запис файлу |
| `Book.ToDto/FromDto` (і `BookCopy`, `Loan`) | → `ToRecord/FromRecord` | узгоджено з новою назвою записів |
| `BookListQuery`, `BookMapping` | `src/Api/Contracts` → `src/Api/Mapping` | не плутати з проєктом `src/Contracts` |
| `src/Core/Dto/.gitkeep` | видалено | папка порожня після перенесення |
| `FileBookStore` | лишився, `[Obsolete(..., DiagnosticId = "CROSSAPP001")]` | замінено `EfBookStore` у лаб. 11; потрібен Cli (`--file`, JSON з лаб. 9) |

`[Obsolete]` з власним `DiagnosticId` + `TreatWarningsAsErrors` означає: новий код у Api чи Web не збереться (`error CROSSAPP001: 'FileBookStore' is obsolete: 'Замінено EfBookStore …'`), а два наявні споживачі вимикають попередження точково `#pragma warning disable CROSSAPP001` з поясненням. Закоментованих блоків «щоб не забути» в `src` і `tests` немає (перевірено пошуком).

`AppOptions` (секції `Storage`, `Library`, `Logging`) лишився в Core: `StorageOptions.ResolveFullPath` — частина файлового сховища і покритий `Core.Tests`.

### 2. Контракт Api

- **JSON — camelCase явно**: `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`, `DictionaryKeyPolicy = CamelCase` (ключі `errors` — `"isbn"`, як поле тіла запиту; Web зіставляє їх з полями форми без урахування регістру).
- **Один формат помилки** — ProblemDetails (RFC 9457): `AddProblemDetails` (+ `instance` = метод і шлях), `UseExceptionHandler`, `UseStatusCodePages`.
- **400** — `ValidationProblem` з `errors` (FluentValidation-фільтр, кривий JSON); **404** — `TypedResults.Problem(404, "Видання не знайдено.", detail з id)` на GET/PUT/DELETE; **409** — `DomainException` (стан бібліотеки); `ArgumentException`, кинутий у Core (інваріант сутності), — 400; решта — 500 без типу винятку, stack trace і шляхів, лише `traceId`, у будь-якому середовищі.
- **Web** читає саме цей формат: `BooksApiClient` бере `errors` для 400 (біля полів), `detail` для 409, статус 404 — для «не знайдено» (`docs/lab13/03-web-server-validation.png`, `02-web-not-found.png`).

**400 vs 409.** 400 — запит сам по собі неправильний, незалежно від стану (порожній ISBN, рік 3000, `"copies":"abc"`): повтор того самого запиту ніколи не вдасться. 409 — запит коректний, але суперечить поточному стану (ISBN уже зайнятий, примірник видано): після зміни стану той самий запит може пройти.

```text
$ curl -i -X POST http://localhost:5080/api/v1/books -H "Content-Type: application/json" -d @samples/api/book-invalid.json
HTTP/1.1 400 Bad Request
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"Дані запиту не пройшли перевірку.","status":400,"instance":"POST /api/v1/books","errors":{"isbn":["ISBN обов'язковий."],"year":["Рік видання має бути в межах 1450..2026."],"copies":["Кількість примірників має бути від 0 до 100."]},"traceId":"00-9b16e1cc2dd94f332c8d9ef50ba11ab6-a40e7bc916856753-00"}

$ curl -i http://localhost:5080/api/v1/books/B-404
HTTP/1.1 404 Not Found
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Видання не знайдено.","status":404,"detail":"Видання з id «B-404» немає в каталозі.","instance":"GET /api/v1/books/B-404","traceId":"00-fd7cc6a3f65cd3b9326493723059a843-83478c584786033f-00"}

$ curl -i -X POST http://localhost:5080/api/v1/books -H "Content-Type: application/json" -d @samples/api/book.json   # той самий ISBN удруге
HTTP/1.1 409 Conflict
Content-Type: application/problem+json

{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.10","title":"Операція суперечить правилам бібліотеки.","status":409,"detail":"Видання з ISBN 978-617-12-3456-7 уже є в каталозі: B-d07cd0a6.","instance":"POST /api/v1/books","traceId":"00-70e18fbd5f1cac318615cb68a920570a-fc1450babd3040aa-00"}
```

**DTO не копія сутності.** `BookDto` (`id, isbn, title, author, year, copies, available`) — проєкція: `copies`/`available` рахуються з примірників, яких у `Book` немає; `SaveBookRequest` не має `id` і `available`. Без DTO перейменування `Book.Title` → `Book.Name` в Core змінило б JSON і зламало Web (`title` став би `name`); з DTO змінюється лише `BookMapping.ToDto`.

### 3. Версіонування маршрутів (дод. завдання 3)

| Маршрут | Статус | Відповідь |
| :------ | :----- | :-------- |
| `/api/v1/books`, `/api/v1/books/{id}` | поточна версія, в OpenAPI | як нижче |
| `/api/books`, `/api/books/{id}` | застарілий псевдонім v1 (маршрути тижнів 10–12) | те саме тіло + `Deprecation: @1795996800`, `Sunset: Wed, 30 Jun 2027 00:00:00 GMT`, `Link: </api/v1/books>; rel="successor-version"` |

Рядки маршрутів лежать у `src/Contracts/BookRoutes.cs`, тож Api і Web беруть один і той самий `api/v1/books`.

**Що буде з v1 після змін контракту.** v1 заморожено у стані тижня 13: не перейменовуються й не видаляються поля, не змінюються типи, коди відповідей і формат помилок. Дозволено лише сумісні зміни — нове необов'язкове поле у відповіді, новий query-параметр зі значенням за замовчуванням. Ламаюча зміна (наприклад, `author` → масив `authors`) з'являється як `/api/v2/books` поруч із v1; v1 і далі працює, отримує заголовки `Deprecation`/`Sunset` (як зараз `/api/books`) і прибирається не раніше дати `Sunset`, після того як Web перейде на v2.

### 4. .editorconfig і аналізатори

Фрагмент `.editorconfig` (повний файл у корені поруч із `CrossApp.sln`):

```ini
root = true
[*]
charset = utf-8
end_of_line = lf
insert_final_newline = true
trim_trailing_whitespace = true
indent_style = space
indent_size = 4
[*.{json,yml,yaml,csproj,props,targets,xml,http}]
indent_size = 2
[*.cs]
csharp_new_line_before_open_brace = all
csharp_style_namespace_declarations = file_scoped:warning
dotnet_sort_system_directives_first = true
dotnet_diagnostic.CA1001.severity = warning
dotnet_diagnostic.IDE0005.severity = warning
[src/Infrastructure/Migrations/**.cs]
generated_code = true
```

`Directory.Build.props` (дод. завдання 1) задає для всіх 10 проєктів `LangVersion=latest`, `Nullable`, `ImplicitUsings`, `EnableNETAnalyzers`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild`, `TreatWarningsAsErrors`; дублікати `Nullable`/`ImplicitUsings` з `.csproj` прибрано. `.gitattributes` (`eol=lf`) тримає LF у репозиторії.

| Що знайшли | Скільки | Як виправлено |
| :--------- | ------: | :------------ |
| `dotnet format --verify-no-changes` до форматування: ENDOFLINE (робоча копія з `core.autocrlf=true`) / WHITESPACE / FINALNEWLINE | 7068 / 13 / 1 | окремий коміт «format only» (CRLF → LF, ініціалізатори, пробіли) |
| IDE0005 — зайвий `using` | 7 | видалено (`using Api.Contracts;`, `using Microsoft.AspNetCore.Mvc.Testing;` …) |
| CA1310 — `StartsWith/EndsWith` без `StringComparison` | 15 | `StringComparison.Ordinal` (Cli, тести) |
| CA1001 — `CatalogWriteGate` володіє `SemaphoreSlim`, але не `IDisposable` | 1 | `CatalogWriteGate : IDisposable` (Singleton звільняє DI-контейнер) |
| CA2016 — токен не передано в `StreamAsync` | 1 | `importer.StreamAsync(path, ct)` |
| CA1725, CA1826, CA1859, CA1873 | 6 | імена параметрів як у інтерфейсі, патерн списку, точний тип, `logger.IsEnabled` |

```text
$ dotnet format --verify-no-changes; echo $?
0
$ dotnet build -warnaserror
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

### 5. Тести

```text
$ dotnet restore && dotnet build -warnaserror && dotnet test
Passed!  - Failed: 0, Passed: 74, Skipped: 0, Total: 74 - Core.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 22, Skipped: 0, Total: 22 - Infrastructure.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 38, Skipped: 0, Total: 38 - Web.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 38, Skipped: 0, Total: 38 - Api.Tests.dll (net10.0)
```

172 тести (до рефакторингу — 144; жоден не видалено): +17 `Core.Tests/ArchitectureTests`, +2 `Infrastructure.Tests/InfrastructureArchitectureTests`, +9 `Api.Tests/ApiContractTests` (404 на GET/PUT/DELETE, однакові поля 400/404/409, camelCase, псевдонім `/api/books` з `Deprecation`, Location старого маршруту, OpenAPI лише з v1, обробник: `ArgumentException` з Core → 400, поза Core → 500, `DomainException` → 409). Тести тижнів 10–12 змінено лише там, де змінився контракт: маршрут `/api/v1/books` і ключі `errors` у camelCase.

### 6. Тест-«вартовий» архітектури (дод. завдання 2)

`tests/Core.Tests/ArchitectureTests.cs` перевіряє рефлексією (`typeof(Book).Assembly.GetReferencedAssemblies()`) і розбором `Core.csproj`:

- збірка Core посилається лише на BCL (`System.*`);
- окремий випадок `[Theory]` на кожен заборонений префікс: `Microsoft.EntityFrameworkCore`, `Microsoft.Data.Sqlite`, `Microsoft.AspNetCore`, `Microsoft.OpenApi`, `Scalar.AspNetCore`, `FluentValidation`, `Microsoft.Extensions`, а також `Infrastructure`, `Api`, `Web`, `Cli`, `Contracts`;
- `Core.csproj` без `PackageReference` і `ProjectReference`; у Core немає `Ef*`/`DbContext`-типів і просторів імен `Http`/`Api`.

Перевірено, що «вартовий» справді спрацьовує: тимчасово додано в `Core.csproj` пакет `Microsoft.EntityFrameworkCore` і клас з `typeof(DbContext)` → `Failed: 4, Passed: 70` (`CoreAssembly_DoesNotReference(forbidden: "Microsoft.EntityFrameworkCore")`, `CoreAssembly_ReferencesOnlyBaseClassLibrary`, `CoreProject_HasNoPackageOrProjectReferences`, `Core_DeclaresStoreAbstractions_WithoutDatabaseImplementations`); після відкату — зелено.

### 7. Ручний прогін

Api (`dotnet run --project src/Api --urls http://localhost:5080`, окрема БД `ConnectionStrings__AppDb="Data Source=data/lab13.db"`) → `POST /api/v1/books` 201 з `Location: /api/v1/books/B-…`, `GET` 200; Web (`dotnet run --project src/Web --urls http://localhost:5090`) → `/books` показує засіяний каталог через `/api/v1/books`.

| Скриншот | Що показує |
| :------- | :--------- |
| [01-web-books-list.png](docs/lab13/01-web-books-list.png) | список видань у Web після рефакторингу |
| [02-web-not-found.png](docs/lab13/02-web-not-found.png) | `/books/B-404`: 404 від Api → повідомлення замість форми |
| [03-web-server-validation.png](docs/lab13/03-web-server-validation.png) | ISBN `12-34`: 400 від Api, ключ `errors.isbn` показано біля поля |

![Список видань](docs/lab13/01-web-books-list.png)

### 8. Самоперевірка

1. **Чи посилається Core на інфраструктурний пакет?** Ні: `dotnet list … package` — порожньо для обох цілей. Core описує правила й абстракції, а технології (EF, HTTP) підключають зовнішні шари; так Core тестується без сервера й БД, і його бере Cli, якому EF не потрібен.
2. **Де бізнес-правило?** `src/Core/Domain/BookCopy.cs`, `BookCopy.Issue()` («примірник уже видано» → `DomainException`), викликається з `Loan.Open`; унікальність ISBN — `CatalogService.EnsureIsbnFreeAsync`.
3. **Що станеться з Core, якщо викинути Api?** Нічого: Core на Api не посилається; Cli далі працює з Core (InMemory/File-сховища), тести Core зелені.
4. **Однаковий формат 400 і 404?** Так: `application/problem+json`, поля `type, title, status, instance, traceId` (+ `detail` для 404/409, `errors` для 400) — тест `BadRequest_NotFound_Conflict_ShareProblemDetailsShape`.
5. **Чи DTO — копії сутностей?** Ні: `BookDto` має обчислені `copies/available`, `SaveBookRequest` — без `id`; `BookRecord` (файл) і `BookDto` (HTTP) — різні типи з різним призначенням.
6. **Що видалено і чому безпечно?** `SynchronizedBookStore` з Core (не мав викликів у `src`, тест переїхав разом із ним), `Core/Dto/.gitkeep`; `FileBookStore` позначено `[Obsolete]`. Безпечно, бо `dotnet build -warnaserror` (компілятор знаходить кожне використання) і 172 тести зелені, а Cli `--info`/`export` перевірено вручну.

### 9. Definition of Done

- [x] Core без посилань на EF Core та ASP.NET (`dotnet list` + `ArchitectureTests`)
- [x] Схема шарів у README актуальна (розділ «Архітектура»)
- [x] Єдиний формат помилок 400/404/409 на всіх ендпоінтах (`ApiContractTests`)
- [x] `.editorconfig` у репозиторії, `dotnet format --verify-no-changes` → 0
- [x] Аналізатори увімкнені (`latest-recommended`, `EnforceCodeStyleInBuild`), збірка без попереджень (`TreatWarningsAsErrors`)
- [x] Мертвий код видалено або позначено `[Obsolete]` з причиною
- [x] `dotnet build` + `dotnet test` OK після перенесення типів (172/172)
- [x] Коміти lab13, гілку `refactor/lab13` злито в `main` (`--no-ff`)

### 10. Технічний борг, що лишився

1. **Core збирається під `net8.0` і `net10.0`** (мультитаргетинг з лаб. 1), хоча всі споживачі — `net10.0`. Друга ціль подвоює час збірки Core; прибрати можна, коли більше не потрібна демонстрація лаб. 1–2.
2. **Файлове сховище (`FileBookStore`, `LibraryJson`, `JsonCatalogImporter`) лишається в Core.** Воно залежить лише від BCL, але за суттю — інфраструктура. Винести його в окремий `Infrastructure.Files` можна тоді, коли Cli перестане потребувати `--file`.
3. **`CatalogService` фільтрує й сортує в пам'яті** після `ListAsync<Book>()`: для 20 видань це непомітно, для тисяч — ні. Потрібен запит з фільтром/сортуванням на рівні `IBookStoreAsync` (IQueryable-подібний контракт або окремий метод пошуку), реалізований у `EfBookStore` через SQL.

### 11. Відповіді на питання на захисті

1. **«Залежності спрямовані всередину»** — внутрішній шар (Core) не знає зовнішніх (Api, Infrastructure, Web). На практиці: правила тестуються без БД (74 тести Core за 0,2 с), а заміна SQLite чи HTTP-фреймворку не зачіпає домен.
2. **Чому Core не посилається на EF, якщо це працює?** Тоді атрибути й `DbSet` протікають у домен, Cli тягне EF без потреби, а заміна сховища змінює домен. «Працює» ≠ «можна змінювати незалежно».
3. **Де інверсія залежностей?** `IBookStore`/`IBookStoreAsync` у `Core/Abstractions`, реалізація `EfBookStore` в Infrastructure, склеює `Api/Program.cs` (DI); у Cli — `StoreFactory`.
4. **Навіщо DTO окремо від сутності?** Стабільний зовнішній формат. Приклад: перейменування `Book.Title` → `Name` без DTO змінило б JSON і зламало б Web; з DTO змінюється лише `BookMapping`.
5. **ProblemDetails** — RFC 9457 (замінив 7807), `application/problem+json` з полями `type, title, status, detail, instance`, плюс розширення (`errors`, `traceId`).
6. **400 vs 409** — див. розділ 2: 400 — запит неправильний сам по собі; 409 — коректний, але суперечить стану.
7. **Чому не 500 зі stack trace?** 500 означає «зламався сервер», а це очікувана відмова — клієнт не відрізнить її від збою і не покаже людині причину; stack trace розкриває внутрішню будову (типи, шляхи, версії) і не допомагає клієнту.
8. **.editorconfig** — правила форматування й severity аналізаторів; читають IDE (VS, Rider, VS Code), компілятор (`EnforceCodeStyleInBuild`), `dotnet format`, CI.
9. **suggestion / warning / error** — підказка в IDE (збірку не зачіпає) / попередження у збірці (у нас стає помилкою через `TreatWarningsAsErrors`) / помилка компіляції завжди.
10. **Як переконалися, що поведінка та сама?** Малі коміти, після кожного build + test; 144 старі тести лишились і зелені; ручний прогін curl і Web; змінено лише те, що змінено свідомо (маршрут v1, 404 з тілом, camelCase-ключі `errors`).
11. **Що видалено?** `SynchronizedBookStore` (з робочого коду, без викликів), `.gitkeep`; тести не постраждали, бо єдиний тест-споживач переїхав разом із класом.

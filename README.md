# CrossApp

Наскрізний навчальний проєкт з дисципліни **«Крос-платформне програмування»**.

- **Студент**: Шакула Володимир, група ФЕІ-32с
- **Предметна область**: Бібліотека (варіант Б)
- **Репозиторій**: <https://github.com/Volodrum/CPP_Lab_Shakula>
- **Середовище вимірювань**: Windows 11 Home x64 (10.0.26200), .NET SDK 10.0.400, runtime .NET 10.0.11, dotnet-ef 10.0.15, bUnit 2.15.2; Docker Engine 29.3.1, Docker Compose v5.1.1

> Опис лабораторних 1–4 (з виводами консолі) — у [README_labs1-4.md](README_labs1-4.md), лабораторної 5 — у [README_lab05.md](README_lab05.md), 6 — у [README_lab06.md](README_lab06.md), 7 — у [README_lab07.md](README_lab07.md), 8 — у [README_lab08.md](README_lab08.md), 9 — у [README_lab09.md](README_lab09.md), 10 — у [README_lab10.md](README_lab10.md), 11 — у [README_lab11.md](README_lab11.md), 12 — у [README_lab12.md](README_lab12.md), 13 — у [README_lab13.md](README_lab13.md).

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

Заміна SQLite на PostgreSQL змінить `Infrastructure` (провайдер і міграції) та рядок підключення, але не Core. Цю межу охороняють тести `Core.Tests/ArchitectureTests` і `Infrastructure.Tests/InfrastructureArchitectureTests` (див. [README_lab13.md](README_lab13.md), розділ 6).

**Бізнес-правило варіанта «Бібліотека»** («примірник не видається, якщо вже на руках») живе в Core: `src/Core/Domain/BookCopy.cs` → `BookCopy.Issue()` кидає `DomainException`, якщо `IsIssued`; його викликає `Loan.Open(...)` до створення видачі, а `LendingService.IssueCopy` лише координує. Унікальність ISBN — `CatalogService.EnsureIsbnFreeAsync`. Api нічого про SQL цих перевірок не знає: він перекладає `DomainException` у 409.

**Міграції EF Core** (DbContext у `src/Infrastructure`, конфігурація — з `src/Api`):

```bash
dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/Api
dotnet ef database update --project src/Infrastructure --startup-project src/Api
dotnet ef migrations list --project src/Infrastructure --startup-project src/Api   # InitialCreate, AddLoans
```

---

## Запуск у Docker

Потрібен лише Docker Desktop / Podman з Compose — .NET SDK на машині не потрібен. З кореня репозиторію:

```bash
docker compose up --build        # зібрати образи й запустити api + web (з -d — у фоні)
docker compose ps                # стан сервісів (api має бути "healthy")
docker compose logs -f api       # журнал Api: міграції, "Now listening on: http://[::]:8080"
docker compose restart api       # перезапуск без втрати даних
docker compose down              # зупинити й видалити контейнери; дані в ./data лишаються
docker compose down -v           # те саме + видалити named volumes (у нас їх немає: БД у bind mount ./data)
```

| Що | Адреса з хоста |
| :-- | :------------- |
| Api, перевірка стану | <http://localhost:8080/health> → `{"status":"healthy","checks":{"db":"healthy"}}` |
| Api, CRUD | <http://localhost:8080/api/v1/books> |
| Scalar (документація) | <http://localhost:8080/scalar/v1> — у compose увімкнено `OpenApi__Enabled=true` |
| Web (Blazor) | <http://localhost:5090/books> |

**Порт зайнятий** (`Bind for 0.0.0.0:8080 failed: port is already allocated`) — код і образ не змінюються, змінюється ліва частина `ports`. Найпростіше через `.env`:

```bash
cp .env.example .env      # PowerShell: Copy-Item .env.example .env
# у .env: API_PORT=8081 (і/або WEB_PORT=5091), потім:
docker compose up -d      # Api → http://localhost:8081, посилання Scalar у Web теж стане :8081
```

**Як Web звертається до Api.** Web у контейнері ходить до Api мережею compose: `Api__BaseUrl=http://api:8080` — хост тут ім'я сервісу, а не `localhost` (усередині контейнера `localhost` — це сам контейнер Web). Браузер на хості цієї адреси не бачить, тому посилання «Scalar UI» будується з окремого `Api__PublicUrl=http://localhost:${API_PORT}`. Якщо Web запущено локально (`dotnet run --project src/Web`), а Api — у контейнері, достатньо `Api__BaseUrl=http://localhost:8080` (змінна середовища або `appsettings.json` Web).

**Дані.** SQLite лежить на хості в `./data/app.db` (bind mount `./data:/app/data`). `down`/`up`, `restart` і перезбирання образу його не чіпають; щоб почати з чистої БД — зупинити compose і видалити `./data/app.db*` (при старті Api застосує міграції й засіє каталог знову). У git з `./data` лише `.gitkeep`.

---

## Лабораторна робота 14. Dockerfile і Compose: контейнеризація Api з персистентними даними

**Мета**: запакувати Api в образ і описати запуск усієї системи Compose-файлом так, щоб її можна було підняти на іншій ОС однією командою `docker compose up --build`.

Виконано додаткові завдання 1–3: сервіс `web` у compose (уся система однією командою), багатоплатформна збірка `linux/amd64` + `linux/arm64`, файл `.env` з портами й іменем БД. Завдання 4 (публікація в GHCR) не виконано: потрібен вхід у GitHub Container Registry обліковим записом студента — команди наведено в розділі 7.

Робота — у гілці `feature/lab14` малими комітами (код Api → Dockerfile → compose → web → тести → README). Бізнес-логіку не змінено: Core, Infrastructure, контракт і маршрути ті самі, що на тижні 13.

**Середовище**: Docker Desktop, Docker Engine 29.3.1 (linux/x86_64, containerd image store), Docker Compose v5.1.1, образи `mcr.microsoft.com/dotnet/sdk:10.0` (SDK 10.0.404) і `mcr.microsoft.com/dotnet/aspnet:10.0`.

### 1. Нові файли

```
CrossApp/
  Dockerfile            образ Api (multi-stage: sdk → aspnet)
  .dockerignore         що не йде в build context
  docker-compose.yml    сервіси api і web, том ./data, healthcheck
  .env.example          API_PORT, WEB_PORT, DB_FILE (копія .env — у .gitignore)
  data/.gitkeep         каталог для тому; *.db у .gitignore
  src/Web/Dockerfile    образ Blazor-клієнта (дод. завдання 1)
  src/Api/Health/HealthEndpoint.cs   /health на AddHealthChecks з перевіркою БД
  tests/Api.Tests/ContainerTests.cs  /health і «вартові» файлів контейнеризації
```

### 2. Dockerfile (Api)

```dockerfile
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY CrossApp.sln Directory.Build.props ./
COPY src/Core/Core.csproj src/Core/
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Infrastructure/Infrastructure.csproj src/Infrastructure/
COPY src/Api/Api.csproj src/Api/
RUN dotnet restore src/Api/Api.csproj -a $TARGETARCH
COPY . .
RUN dotnet publish src/Api/Api.csproj -c Release -a $TARGETARCH --no-restore --no-self-contained -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN mkdir -p /app/data
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_HTTP_PORTS= \
    ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__AppDb="Data Source=/app/data/app.db"
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]
```

- **Етап `build`** (SDK): копіює лише рішення, `Directory.Build.props` (спільні властивості з тижня 13) і чотири csproj, робить `restore`, потім решту коду і `publish`. Порядок навмисний: шар `restore` залежить тільки від csproj і береться з кешу, доки не змінено залежності.
- **Етап `final`** (ASP.NET Core Runtime): лише результат `publish`. SDK, компілятор, вихідний код, `obj/` і NuGet-кеш лишаються в етапі `build` і в образ не потрапляють.
- `--platform=$BUILDPLATFORM` + `-a $TARGETARCH` — для дод. завдання 2: SDK працює в рідній архітектурі машини, а збірку під arm64 робить крос-публікація, без емуляції.
- `ASPNETCORE_HTTP_PORTS=` — образ aspnet сам задає `HTTP_PORTS=8080`; разом з `ASPNETCORE_URLS` це давало попередження «Overriding HTTP_PORTS». Порт задаємо одним способом.
- `EXPOSE 8080` лише документує порт; відкриває його на хості `ports:` у compose.

`.dockerignore`: `bin/ obj/ **/bin/ **/obj/ publish/ .git/ .vs/ .vscode/ .idea/ data/ **/data/ *.db *.db-shm *.db-wal .env .env.* secrets.json Dockerfile docker-compose*.yml *.md docs/ samples/ tests/` — у контексті збирання немає Windows-артефактів, локальних БД і секретів.

### 3. docker-compose.yml

```yaml
services:
  api:
    build: { context: ., dockerfile: Dockerfile }
    image: crossapp-api:lab14
    ports:
      - "${API_PORT:-8080}:8080"
    environment:
      - ASPNETCORE_ENVIRONMENT=Production
      - ASPNETCORE_URLS=http://+:8080
      - ConnectionStrings__AppDb=Data Source=/app/data/${DB_FILE:-app.db}
      - Database__MigrateOnStartup=true
      - OpenApi__Enabled=true
      - Cors__WebOrigin=http://localhost:${WEB_PORT:-5090}
    volumes:
      - ./data:/app/data
    healthcheck:
      test: ["CMD", "bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
      interval: 10s
      timeout: 3s
      retries: 5
      start_period: 15s
    restart: unless-stopped
  web:
    build: { context: ., dockerfile: src/Web/Dockerfile }
    image: crossapp-web:lab14
    ports:
      - "${WEB_PORT:-5090}:8080"
    environment:
      - Api__BaseUrl=http://api:8080
      - Api__PublicUrl=http://localhost:${API_PORT:-8080}
    depends_on:
      api: { condition: service_healthy }
```

(скорочено; повний файл — у корені). Пояснення:

- **Змінні середовища.** `ConnectionStrings__AppDb` → ключ `ConnectionStrings:AppDb` (подвійне підкреслення — роздільник секцій, бо `:` не можна в імені змінної в Linux). Ім'я `AppDb` — те саме, що з тижня 11 (`SqliteConnectionStrings.Name`). `appsettings.json` в образі не змінюється: один образ працює з різними портами й БД.
- **Том.** `./data:/app/data` — bind mount: файл `app.db` лежить на хості. Named volume (`dbdata:/app/data`) теж працював би, але ним керує Docker і файл не видно в провіднику; для демонстрації і резервної копії bind mount зручніший. Шлях `./data` відносний — однаковий у Windows, Linux і macOS.
- **Healthcheck.** В образі aspnet (Ubuntu) немає ні `curl`, ні `wget`, а ставити їх лише заради перевірки — зайві шари й поверхня атаки. `bash` є, тож HTTP-запит до `/health` робиться через `/dev/tcp`. `web` чекає `service_healthy`, тобто поки Api застосує міграції і відповість 200.
- **Паролі.** SQLite не має облікових даних, тож у compose немає жодного секрету (це перевіряє тест). Для PostgreSQL пароль був би лише в `.env` (у `.gitignore`), а в продакшені — у secrets оркестратора чи сховищі секретів.

### 4. Міграції в контейнері

Обрано **спосіб «а» — `Database.Migrate()` при старті**, вмикається змінною `Database__MigrateOnStartup=true` (цей перемикач у `Program.cs` є з тижня 11 для інтеграційних тестів, тож код не змінювався, додано лише запис у журнал). Причини: в образі aspnet немає `dotnet-ef` (спосіб «б» вимагав би SDK-образ або bundle міграцій), Api — один екземпляр, тож гонки двох міграцій немає, а EF Core 10 ще й бере exclusive lock на час міграції. `EnsureCreated` не використано: він не веде `__EFMigrationsHistory` і не застосує наступну міграцію.

```text
$ docker compose logs api        (перший запуск, порожній ./data)
api-1  | info: Microsoft.EntityFrameworkCore.Migrations[20402]
api-1  |       Applying migration '20261116173406_InitialCreate'.
api-1  | info: Microsoft.EntityFrameworkCore.Migrations[20402]
api-1  |       Applying migration '20261116173414_AddLoans'.
api-1  | info: Api[0]
api-1  |       Схема БД актуальна: 20261116173406_InitialCreate, 20261116173414_AddLoans
api-1  | info: Microsoft.Hosting.Lifetime[14]
api-1  |       Now listening on: http://[::]:8080
api-1  |       Hosting environment: Production
```

Повторний старт: `No migrations were applied. The database is already up to date.`

### 5. Результати

```text
$ docker compose ps
NAME             IMAGE                COMMAND            SERVICE   STATUS                   PORTS
crossapp-api-1   crossapp-api:lab14   "dotnet Api.dll"   api       Up 7 seconds (healthy)   0.0.0.0:8080->8080/tcp, [::]:8080->8080/tcp
crossapp-web-1   crossapp-web:lab14   "dotnet Web.dll"   web       Up 1 second              0.0.0.0:5090->8080/tcp, [::]:5090->8080/tcp

$ docker images
IMAGE                                  ID             DISK USAGE   CONTENT SIZE
crossapp-api:lab14                     f4f977895944        367MB          105MB
crossapp-web:lab14                     1de7994730fa        368MB          105MB
mcr.microsoft.com/dotnet/aspnet:10.0   446dbac5f411        351MB          100MB
mcr.microsoft.com/dotnet/sdk:10.0      cf3f65c82e25       1.31GB          359MB
```

Образ Api більший за базовий aspnet лише на 16 МБ (наш publish) і в 3,6 раза менший за SDK.

**CRUD з хоста** (`samples/api/*.json`):

```text
$ curl -i http://localhost:8080/health
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
{"status":"healthy","checks":{"db":"healthy"},"durationMs":6}

$ curl -i -X POST http://localhost:8080/api/v1/books -H "Content-Type: application/json" -d @samples/api/book.json
HTTP/1.1 201 Created
Location: /api/v1/books/B-b69996ed
{"id":"B-b69996ed","isbn":"978-617-12-3456-7","title":"Кобзар","author":"Тарас Шевченко","year":1840,"copies":2,"available":2}

$ curl -i -X PUT http://localhost:8080/api/v1/books/B-b69996ed -H "Content-Type: application/json" -d @samples/api/book-put.json
HTTP/1.1 200 OK
{"id":"B-b69996ed","isbn":"978-617-12-3456-7","title":"Кобзар (перше видання)","author":"Тарас Шевченко","year":1840,"copies":3,"available":3}

$ curl -i http://localhost:8080/api/v1/books/B-404
HTTP/1.1 404 Not Found
Content-Type: application/problem+json
{"type":"https://tools.ietf.org/html/rfc9110#section-15.5.5","title":"Видання не знайдено.","status":404,"detail":"Видання з id «B-404» немає в каталозі.","instance":"GET /api/v1/books/B-404","traceId":"00-…"}
```

**Персистентність: POST → down → up → GET.**

```text
$ docker compose down
 Container crossapp-web-1 Removed
 Container crossapp-api-1 Removed
 Network crossapp_default Removed
$ ls data
app.db
$ docker compose up -d
 Container crossapp-api-1 Healthy
 Container crossapp-web-1 Started
$ curl -i http://localhost:8080/api/v1/books/B-b69996ed
HTTP/1.1 200 OK
{"id":"B-b69996ed","isbn":"978-617-12-3456-7","title":"Кобзар (перше видання)","author":"Тарас Шевченко","year":1840,"copies":3,"available":3}
```

Після `docker compose restart api` той самий GET теж повертає 200. Для порівняння — той самий образ **без тому**: після `docker restart` книга на місці (записуваний шар контейнера живий), а після `docker rm` і нового `docker run` той самий GET дає **404** — БД зникла разом із контейнером.

| Скриншот | Що показує |
| :------- | :--------- |
| [01-web-books-list.png](docs/lab14/01-web-books-list.png) | Web із контейнера: список з БД у `./data`, у шапці `Api: http://api:8080/` |
| [02-web-edit-persisted.png](docs/lab14/02-web-edit-persisted.png) | форма редагування «Кобзар (перше видання)» після `down`/`up` |
| [03-scalar-from-host.png](docs/lab14/03-scalar-from-host.png) | Scalar на `http://localhost:8080/scalar/v1`, сервер — адреса хоста |

![Web у контейнері](docs/lab14/01-web-books-list.png)

### 6. Перевірка «інша ОС» і кеш шарів

- У `Dockerfile`, `src/Web/Dockerfile` і `docker-compose.yml` немає абсолютних Windows-шляхів і зворотних слешів (крім переносу рядка); регістр шляхів COPY збігається з репозиторієм. Це перевіряє `ContainerTests`.
- Переноси рядків: `.gitattributes` (тиждень 13) — `eol=lf`; навіть з `core.autocrlf=true` чистий клон дає `w/lf` для `Dockerfile`, `docker-compose.yml`, `.dockerignore` (`git ls-files --eol`).
- **Чистий клон без кешу** (`git clone` → немає `bin/`, `obj/`, у `data/` лише `.gitkeep`) → `docker compose build --no-cache` — успішно за 15,9 с; запуск на інших портах (`API_PORT=8180 WEB_PORT=5190`) створив свою `app.db`, застосував міграції й засіяв 19 видань. Замість `docker builder prune` (стирає кеш усіх проєктів на машині) використано `--no-cache` — той самий доказ, що збірка не залежить від кешу.

| Збірка образу Api | Час |
| :---------------- | --: |
| перша, з завантаженням базових образів | ≈ 50 с |
| `--no-cache` (restore з nuget.org + publish) | 13,4 с |
| після зміни одного `.cs` | 7,8 с |

Після зміни `.cs` кроки `COPY *.csproj` і `RUN dotnet restore` — `CACHED`; повторно виконуються лише `COPY . .`, `dotnet publish` (5,3 с) і `COPY --from=build` у фінальний образ.

### 7. Додаткові завдання

1. **Сервіс web** — `src/Web/Dockerfile` за тією ж схемою, `depends_on: api: condition: service_healthy`, `Api__BaseUrl=http://api:8080`. Уся система — `docker compose up --build`.
2. **Багатоплатформна збірка** — `docker buildx build --platform linux/amd64,linux/arm64 -t crossapp-api:lab14-multi --load .` (14,5 с). Навіщо: той самий тег працює на x86-серверах і ПК та на ARM (Apple Silicon, AWS Graviton, Raspberry Pi) — Docker сам вибирає варіант під архітектуру. Завдяки `--platform=$BUILDPLATFORM` збірка arm64 — це крос-публікація `dotnet publish -a arm64` на x64 (`[linux/amd64->arm64 build]`), без повільної емуляції SDK.
   ```text
   $ docker image ls --tree crossapp-api:lab14-multi
   crossapp-api:lab14-multi   c446dda2ba67   761MB   206MB
   ├─ linux/amd64             7d0407d98bc9   367MB   105MB
   └─ linux/arm64             881f9c3a5bbd   394MB   101MB
   $ docker run -d --platform linux/arm64 -p 8095:8080 -e Database__MigrateOnStartup=true crossapp-api:lab14-multi
   $ docker exec arm uname -m
   aarch64
   $ curl -s http://localhost:8095/health
   {"status":"healthy","checks":{"db":"healthy"},"durationMs":439}
   ```
3. **`.env`** — `.env.example` у git (`API_PORT=8080`, `WEB_PORT=5090`, `DB_FILE=app.db`), `.env` — у `.gitignore`; compose підставляє `${API_PORT:-8080}`, тож чистий клон працює й без `.env`. Перевірено: порт 8080 зайнятий → `Bind for 0.0.0.0:8080 failed: port is already allocated`; `API_PORT=8081` у `.env` → `0.0.0.0:8081->8080/tcp`, `/health` 200.
4. **GHCR** — не виконано (потрібен токен GitHub зі scope `write:packages` власника репозиторію). Команди:
   ```bash
   echo $CR_PAT | docker login ghcr.io -u Volodrum --password-stdin
   docker tag crossapp-api:lab14 ghcr.io/volodrum/crossapp-api:lab14
   docker push ghcr.io/volodrum/crossapp-api:lab14
   ```

### 8. Проблеми та їх вирішення

| Проблема | Причина | Рішення |
| :------- | :------ | :------ |
| Web у контейнері — порожня сторінка, `GET /_framework/blazor.web.js` → 404 | у .NET 10 цей скрипт постачає пакет `Microsoft.AspNetCore.App.Internal.Assets`; SDK додає його до restore, лише якщо бачить `.razor`, а Dockerfile робить restore до `COPY . .` (лише csproj) | `<RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>` у `Web.csproj` + тест; локально проблеми не було, бо restore бачить усі файли |
| `warn: Overriding HTTP_PORTS '8080' … Binding to values defined by URLS` | образ aspnet задає `ASPNETCORE_HTTP_PORTS=8080`, compose — `ASPNETCORE_URLS` | `ASPNETCORE_HTTP_PORTS=` (порожнє) в `ENV` обох Dockerfile |
| посилання «Scalar UI» у Web вело на `http://api:8080/…` | `Api:BaseUrl` — адреса для запитів сервер → сервер у мережі compose, браузер її не резолвить | окремий `Api:PublicUrl` для посилань; без нього — та сама `BaseUrl` |
| Scalar у контейнері — 404 | у Production документацію вимкнено (тест тижня 10) | перемикач `OpenApi:Enabled`, у compose — `true` |
| healthcheck з `curl -f` не працює | в образі aspnet немає `curl`/`wget` | `bash` + `/dev/tcp` |
| CA1873 на `LogInformation(…, string.Join(…))` | аналізатори тижня 13 (`TreatWarningsAsErrors`) | обчислення під `Logger.IsEnabled(LogLevel.Information)` |

### 9. Тести

```text
$ dotnet build -warnaserror && dotnet test
Build succeeded.  0 Warning(s)  0 Error(s)
Passed!  - Failed: 0, Passed: 74, Skipped: 0, Total: 74 - Core.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 22, Skipped: 0, Total: 22 - Infrastructure.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 38, Skipped: 0, Total: 38 - Web.Tests.dll (net10.0)
Passed!  - Failed: 0, Passed: 48, Skipped: 0, Total: 48 - Api.Tests.dll (net10.0)
$ dotnet format --verify-no-changes; echo $?
0
```

182 тести (на тижні 13 — 172): +10 у `Api.Tests/ContainerTests` — `/health` 200 з перевіркою `db` і 503 без тексту винятку, коли БД недоступна; `OpenApi:Enabled` у Production; обидва Dockerfile — два `FROM`, фінальний `aspnet:` тієї ж версії, що `TargetFramework`, `restore` до `COPY . .`, без Windows-шляхів; `.dockerignore`; compose — порт, рядок підключення й том через `environment`/`volumes`, без паролів; `RequiresAspNetWebAssets` у `Web.csproj`.

### 10. Самоперевірка

1. **Що у фінальному образі?** ASP.NET Core Runtime 10 (Ubuntu) + вміст `/app/publish`: `Api.dll`, `Core.dll`, `Infrastructure.dll`, `Contracts.dll`, залежності NuGet, `appsettings*.json`. Лише в етапі build лишилися SDK, компілятор, вихідний код, `obj/`, NuGet-кеш.
2. **Де БД і що після `down -v`?** У `./data/app.db` на хості (у контейнері — `/app/data`). `down -v` видаляє named volumes, а bind mount — ні, тож у нашій конфігурації `app.db` лишиться; з named volume (`dbdata:`) база зникла б.
3. **Звідки рядок підключення?** Зі змінної `ConnectionStrings__AppDb` у compose (вона перекриває `ENV` образу і `appsettings.json`).
4. **Чому `ports`, а не `EXPOSE`?** `EXPOSE` — метадані образу; публікацію порту на хості робить лише `ports` (`-p`).
5. **8080 зайнятий?** `API_PORT=8081` у `.env` або `"8081:8080"` у compose — без зміни коду й образу.
6. **Повторна збірка після зміни `.cs`?** 7,8 с: restore — з кешу, перевиконуються лише `COPY . .` і `publish`.

### 11. Технічний борг

1. **Контейнер працює від root.** Образ aspnet має користувача `app` (`USER $APP_UID`), але bind mount `./data` на Linux належить користувачу хоста, і без `chown`/спільного UID SQLite не зміг би писати (`unable to open database file`). Для навчального запуску на будь-якій ОС обрано root; у продакшені — named volume з правами для `app` або `user:` у compose.
2. **Міграції при старті** зручні для одного екземпляра, але при кількох репліках Api їх слід винести в окремий крок розгортання (EF bundle або `dotnet ef migrations script`).
3. **Web без HTTPS і без збереження ключів Data Protection** — за реверс-проксі з TLS і з томом для ключів у реальному розгортанні; для локального compose достатньо HTTP.

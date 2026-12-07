# Тиждень 14: образ Api. Збирається з кореня репозиторію (context: .), щоб бачити всі csproj рішення:
#   docker compose up --build          або          docker build -t crossapp-api .
# Шляхи лише з прямими слешами і в точному регістрі: збирання йде в Linux, де Src/api ≠ src/Api.

# ---------- Етап 1: build — SDK (≈ 900 МБ) відновлює пакети, компілює і публікує. У фінальний образ не потрапляє.
# --platform=$BUILDPLATFORM: SDK завжди працює в рідній архітектурі машини-збирача (без емуляції QEMU),
# а під цільову архітектуру (linux/amd64 чи linux/arm64, дод. завдання 2) dotnet публікує через -a $TARGETARCH.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Спочатку лише те, від чого залежить restore: рішення, спільні MSBuild-налаштування і csproj.
# Поки ці файли не змінюються, шар з `dotnet restore` береться з кешу — зміна будь-якого .cs його не скасовує.
COPY CrossApp.sln Directory.Build.props ./
COPY src/Core/Core.csproj src/Core/
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Infrastructure/Infrastructure.csproj src/Infrastructure/
COPY src/Api/Api.csproj src/Api/
RUN dotnet restore src/Api/Api.csproj -a $TARGETARCH

# Тепер решта коду (без bin/obj/.git/data — див. .dockerignore) і публікація без повторного restore.
COPY . .
RUN dotnet publish src/Api/Api.csproj -c Release -a $TARGETARCH --no-restore --no-self-contained -o /app/publish

# ---------- Етап 2: final — лише ASP.NET Core Runtime (≈ 230 МБ) і результат publish. Ні SDK, ні вихідного коду.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Каталог для SQLite. Сюди compose монтує том (./data на хості); без тому БД жила б у записуваному шарі контейнера.
RUN mkdir -p /app/data
COPY --from=build /app/publish .

# Значення за замовчуванням; compose і `docker run -e` їх перевизначають без перезбирання образу.
# Образ aspnet сам задає ASPNETCORE_HTTP_PORTS=8080; порт ми вказуємо через ASPNETCORE_URLS (його ж передає compose),
# тож HTTP_PORTS очищаємо — інакше Kestrel попереджає «Overriding HTTP_PORTS ... Binding to values defined by URLS».
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_HTTP_PORTS= \
    ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__AppDb="Data Source=/app/data/app.db"

# Документує порт застосунку всередині контейнера; на хост його відкриває `ports:` у compose.
EXPOSE 8080
ENTRYPOINT ["dotnet", "Api.dll"]

# Тиждень 14 (дод. завдання 1): образ Blazor-клієнта. Будується з кореня репозиторію:
#   context: .   dockerfile: src/Web/Dockerfile
# Та сама схема, що й для Api: SDK лише на етапі build, у фінальному образі — ASP.NET Core Runtime.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Web посилається лише на Contracts (тест WebArchitectureTests), тож для restore потрібні два csproj.
COPY CrossApp.sln Directory.Build.props ./
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Web/Web.csproj src/Web/
RUN dotnet restore src/Web/Web.csproj -a $TARGETARCH

COPY . .
RUN dotnet publish src/Web/Web.csproj -c Release -a $TARGETARCH --no-restore --no-self-contained -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .

# Адресу Api образ не знає: її задає compose (Api__BaseUrl=http://api:8080 — ім'я сервісу в мережі compose).
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_HTTP_PORTS= \
    ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080
ENTRYPOINT ["dotnet", "Web.dll"]

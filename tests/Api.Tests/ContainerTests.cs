using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;

namespace Api.Tests;

// Тиждень 14: /health для healthcheck контейнера і «вартові» файлів контейнеризації — Definition of Done
// перевіряється тестом, а не лише очима: фінальний образ на aspnet, жодних Windows-шляхів, БД у томі,
// рядок підключення і порт — через environment.
public class ContainerTests
{
    [Fact] // 200 і JSON зі статусом процесу та перевіркою БД
    public async Task Health_ReturnsHealthy_WithDatabaseCheck()
    {
        using var client = new ApiFactory().CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("healthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("healthy", json.RootElement.GetProperty("checks").GetProperty("db").GetString());
    }

    [Fact] // БД недоступна (немає файлу, режим лише читання) → 503, і в тілі немає тексту винятку
    public async Task Health_WhenDatabaseUnavailable_Returns503()
    {
        string missing = Path.Combine(Path.GetTempPath(), "crossapp-tests", $"missing-{Guid.NewGuid():N}.db");
        using var factory = new ApiFactory().WithWebHostBuilder(b => b
            .UseEnvironment("Production")
            .UseSetting("Database:MigrateOnStartup", "false")
            .UseSetting("ConnectionStrings:AppDb", $"Data Source={missing};Mode=ReadOnly;Pooling=False"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("\"db\":\"unhealthy\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
    }

    [Fact] // OpenApi:Enabled (compose) відкриває документацію в Production; без нього — 404 (тест BooksApiTests)
    public async Task OpenApiEnabled_InProduction_ExposesDocs()
    {
        using var factory = new ApiFactory().WithWebHostBuilder(b => b
            .UseEnvironment("Production")
            .UseSetting("OpenApi:Enabled", "true"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/scalar/v1")).StatusCode);
    }

    [Fact] // restore у Dockerfile іде до COPY . . (без .razor) — SDK має знати, що Web потрібен blazor.web.js
    public void WebProject_DeclaresAspNetWebAssets_ForRestoreWithoutSources()
    {
        var csproj = XDocument.Load(Path.Combine(Root, "src", "Web", "Web.csproj"));

        Assert.Equal("true", csproj.Descendants("RequiresAspNetWebAssets").Single().Value);
    }

    private static readonly string Root = FindRoot();

    private static readonly string[] RequiredIgnores = ["bin/", "obj/", "**/bin/", "**/obj/", ".git/", "data/", "*.db", ".env"];

    private static string Read(string relative) => File.ReadAllText(Path.Combine(Root, relative));

    [Theory] // multi-stage: SDK лише на етапі build, фінальний образ — ASP.NET Core Runtime тієї ж версії, що TargetFramework
    [InlineData("Dockerfile", "src/Api/Api.csproj")]
    [InlineData("src/Web/Dockerfile", "src/Web/Web.csproj")]
    public void Dockerfile_IsMultiStage_WithRuntimeFinalImage(string dockerfile, string csproj)
    {
        string[] from = Read(dockerfile).Split('\n').Where(l => l.StartsWith("FROM ", StringComparison.Ordinal)).ToArray();
        string tfm = XDocument.Load(Path.Combine(Root, csproj)).Descendants("TargetFramework").Single().Value; // net10.0

        Assert.Equal(2, from.Length);
        Assert.Contains("/dotnet/sdk:", from[0], StringComparison.Ordinal);
        Assert.Contains($"/dotnet/aspnet:{tfm["net".Length..]}", from[1], StringComparison.Ordinal);
    }

    [Theory] // кеш шарів: restore — до COPY . . ; шляхи лише Linux-формату
    [InlineData("Dockerfile")]
    [InlineData("src/Web/Dockerfile")]
    public void Dockerfile_RestoresBeforeCopyingSources_AndHasNoWindowsPaths(string dockerfile)
    {
        string text = Read(dockerfile);
        string[] instructions = text.Split('\n').Where(l => !l.TrimStart().StartsWith('#')).ToArray();

        Assert.True(text.IndexOf("dotnet restore", StringComparison.Ordinal) < text.IndexOf("COPY . .", StringComparison.Ordinal));
        Assert.DoesNotContain(instructions, l => l.Contains('\\') && !l.TrimEnd().EndsWith('\\')); // \ лише як перенос рядка
        Assert.DoesNotContain(instructions, l => Regex.IsMatch(l, @"\b[A-Za-z]:[\\/]"));
    }

    [Fact] // .dockerignore: у build context немає bin/obj з Windows, .git і локальних БД
    public void DockerIgnore_ExcludesBuildOutputGitAndDatabases()
    {
        string[] patterns = Read(".dockerignore").Split('\n').Select(l => l.Trim()).ToArray();

        Assert.All(RequiredIgnores, p => Assert.Contains(p, patterns));
    }

    [Fact] // compose: порт, рядок підключення і том — через environment/volumes; БД у змонтованому каталозі
    public void Compose_ConfiguresApiThroughEnvironment_AndVolume()
    {
        string compose = Read("docker-compose.yml");

        Assert.Matches(@"-\s+""\$\{API_PORT:-8080\}:8080""", compose);
        Assert.Contains("ConnectionStrings__AppDb=Data Source=/app/data/", compose, StringComparison.Ordinal);
        Assert.Contains("- ./data:/app/data", compose, StringComparison.Ordinal);
        Assert.Contains("Api__BaseUrl=http://api:8080", compose, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b[A-Za-z]:[\\/]", compose);
        Assert.DoesNotContain("password", compose, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(Root, "data", ".gitkeep")));
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CrossApp.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Не знайдено CrossApp.sln");
    }
}

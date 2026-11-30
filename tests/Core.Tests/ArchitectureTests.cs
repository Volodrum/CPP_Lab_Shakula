using System.Reflection;
using System.Xml.Linq;
using Core.Abstractions;
using Core.Domain;

namespace Core.Tests;

// Тиждень 13 (дод. завдання 2): тест-«вартовий» архітектури. Падає, щойно Core почне залежати від зовнішнього шару:
// EF Core, ASP.NET Core, SQLite, OpenAPI/Scalar чи будь-якого нашого проєкту. Перевіряються дві речі:
//   • скомпільована збірка (рефлексія: GetReferencedAssemblies) — ловить і транзитивні пакети, і using, що «прослизнув»;
//   • Core.csproj — ловить PackageReference/ProjectReference ще до того, як хтось ними скористався.
public class ArchitectureTests
{
    private static readonly Assembly CoreAssembly = typeof(Book).Assembly;

    // Префікси збірок, які означають «зовнішній шар». Microsoft.Extensions.* — теж: Core отримує готові об'єкти
    // (AppOptions, числа), а не IConfiguration чи ILogger.
    private static readonly string[] ForbiddenPrefixes =
    [
        "Microsoft.EntityFrameworkCore", "Microsoft.Data.Sqlite", "SQLitePCL",
        "Microsoft.AspNetCore", "Microsoft.OpenApi", "Scalar.AspNetCore", "FluentValidation",
        "Microsoft.Extensions"
    ];

    private static readonly string[] OurOuterProjects = ["Infrastructure", "Api", "Web", "Cli", "Contracts"];

    [Fact]
    public void CoreAssembly_ReferencesOnlyBaseClassLibrary()
    {
        string[] references = CoreAssembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        Assert.All(references, name => Assert.True(
            name.StartsWith("System", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Core посилається на «{name}» — це не BCL"));
    }

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void CoreAssembly_DoesNotReference(string forbidden)
    {
        var offenders = CoreAssembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith(forbidden, StringComparison.Ordinal) || n == forbidden)
            .ToList();

        Assert.Empty(offenders);
    }

    public static TheoryData<string> Forbidden() => new(ForbiddenPrefixes.Concat(OurOuterProjects));

    [Fact] // csproj: жодного пакета і жодного посилання на проєкт
    public void CoreProject_HasNoPackageOrProjectReferences()
    {
        var csproj = XDocument.Load(Path.Combine(FindRoot(), "src", "Core", "Core.csproj"));

        Assert.Empty(csproj.Descendants("PackageReference").Select(p => p.Attribute("Include")?.Value));
        Assert.Empty(csproj.Descendants("ProjectReference").Select(p => p.Attribute("Include")?.Value));
    }

    [Fact] // інверсія залежностей: Core оголошує абстракції сховища, але не містить жодної їх реалізації поверх БД
    public void Core_DeclaresStoreAbstractions_WithoutDatabaseImplementations()
    {
        Type[] types = CoreAssembly.GetTypes();

        Assert.True(typeof(IBookStoreAsync).IsInterface);
        Assert.DoesNotContain(types, t => t.Name.StartsWith("Ef", StringComparison.Ordinal)
                                          || t.Name.Contains("DbContext", StringComparison.Ordinal));
    }

    [Fact] // назви просторів імен Core не натякають на транспорт чи представлення
    public void CoreNamespaces_HaveNoTransportOrUiNames()
    {
        string[] namespaces = CoreAssembly.GetTypes()
            .Select(t => t.Namespace ?? "")
            .Distinct()
            .ToArray();

        Assert.DoesNotContain(namespaces, ns => ns.Contains("Http", StringComparison.Ordinal)
                                                || ns.Contains("Api", StringComparison.Ordinal)
                                                || ns.Contains("Razor", StringComparison.Ordinal));
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CrossApp.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Не знайдено CrossApp.sln");
    }
}

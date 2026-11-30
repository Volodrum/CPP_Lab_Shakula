using System.Reflection;

namespace Infrastructure.Tests;

// Тиждень 13: другий бік напрямку залежностей. Infrastructure реалізує абстракції Core (IBookStore, IBookStoreAsync)
// і нічого не знає про HTTP: ні Api, ні Web, ні ASP.NET Core, ні DTO контракту.
public class InfrastructureArchitectureTests
{
    private static readonly Assembly InfrastructureAssembly = typeof(EfBookStore).Assembly;

    [Fact]
    public void Infrastructure_DependsOnCore_ButNotOnOuterLayers()
    {
        string[] names = InfrastructureAssembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        Assert.Contains("Core", names);
        Assert.DoesNotContain(names, n => n is "Api" or "Web" or "Cli" or "Contracts"
                                          || n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact] // інверсія залежностей: реалізація сховища тут, інтерфейс — у Core
    public void EfBookStore_ImplementsCoreAbstractions()
    {
        Type[] interfaces = typeof(EfBookStore).GetInterfaces();

        Assert.Contains(typeof(Core.Abstractions.IBookStore), interfaces);
        Assert.Contains(typeof(Core.Abstractions.IBookStoreAsync), interfaces);
        Assert.All(interfaces.Where(i => i.Namespace?.StartsWith("Core", StringComparison.Ordinal) == true),
            i => Assert.Equal("Core", i.Assembly.GetName().Name));
    }
}

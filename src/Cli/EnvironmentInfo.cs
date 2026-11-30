using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Core.Domain;

namespace Cli;

public static class EnvironmentInfo
{
    public static EnvironmentReport Collect()
    {
        // Тиждень 13: клас перенесено з Core у Cli — це опис процесу для консолі, а не доменна логіка.
        // Раніше #if NET10_0_OR_GREATER у Core показував, яку з цілей Core (net10.0 / net8.0) підхопив Cli;
        // тепер те саме читається з атрибута збірки Core, без умовної компіляції.
        string targetNote = typeof(Book).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkDisplayName
                            ?? "невідомо";

        return new EnvironmentReport(
            RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            DetectRid(),
            RuntimeInformation.RuntimeIdentifier,
            AppContext.BaseDirectory,
            targetNote);
    }

    private static string DetectRid()
    {
        string os =
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win" :
            RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux" :
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "osx" : "unknown";

        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm => "arm",
            _ => "unknown"
        };

        return $"{os}-{arch}";
    }
}

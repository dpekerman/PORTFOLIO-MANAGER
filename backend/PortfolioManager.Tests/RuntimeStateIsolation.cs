using System.Runtime.CompilerServices;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

internal static class RuntimeStateIsolation
{
    // Keeps tests from reading or overwriting the developer's real runtime settings.
    [ModuleInitializer]
    internal static void Init() =>
        Environment.SetEnvironmentVariable(RuntimeStatePaths.OverrideEnvVar,
            Path.Combine(Path.GetTempPath(), "pm-tests-runtime-state"));
}

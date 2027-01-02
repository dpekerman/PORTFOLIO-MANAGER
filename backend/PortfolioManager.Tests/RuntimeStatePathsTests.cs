using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public class RuntimeStatePathsTests
{
    [Fact]
    public void Resolve_MigratesNewestLegacyCopy_AndDoesNotOverwriteExistingStableFile()
    {
        var name = $"rsp-{Guid.NewGuid():N}.json";
        var legacyDir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(legacyDir, name), "{\"enabled\":true}");

            var stable = RuntimeStatePaths.Resolve(name, legacyDir);
            Assert.StartsWith(RuntimeStatePaths.StateDirectory, stable);
            Assert.Equal("{\"enabled\":true}", File.ReadAllText(stable));

            File.WriteAllText(Path.Combine(legacyDir, name), "{\"enabled\":false}");
            Assert.Equal("{\"enabled\":true}", File.ReadAllText(RuntimeStatePaths.Resolve(name, legacyDir)));
            File.Delete(stable);
        }
        finally { Directory.Delete(legacyDir, true); }
    }

    [Fact]
    public void Resolve_ReturnsStablePath_WhenNoLegacyCopyExists()
    {
        var name = $"rsp-{Guid.NewGuid():N}.json";
        var path = RuntimeStatePaths.Resolve(name);
        Assert.Equal(Path.Combine(RuntimeStatePaths.StateDirectory, name), path);
        Assert.False(File.Exists(path));
    }
}

namespace PortfolioManager.Api.Services;

/// <summary>
/// Stable home for runtime-editable settings files (automation-config.json, scanner-eod-config.json,
/// opportunities-schedule.json, notification-recipients.json). They used to live next to the binaries,
/// so a rebuild, a target-framework change (net8.0 -> net10.0) or a publish silently reset them to
/// defaults — on 2026-12-07 that left Automation disabled and the EOD run was skipped. Files now live in
/// %LOCALAPPDATA%\PortfolioManager\config (override: PM_RUNTIME_STATE_DIR) and are migrated once from
/// the newest legacy copy found next to the binaries or in sibling bin\* / publish folders.
/// </summary>
public static class RuntimeStatePaths
{
    public const string OverrideEnvVar = "PM_RUNTIME_STATE_DIR";
    private const string ProjectFile = "PortfolioManager.Api.csproj";

    public static string StateDirectory
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable(OverrideEnvVar);
            return !string.IsNullOrWhiteSpace(overridden)
                ? overridden
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortfolioManager", "config");
        }
    }

    /// <summary>Returns the stable path for <paramref name="fileName"/>, copying the newest legacy copy there first if the stable file does not exist yet.</summary>
    public static string Resolve(string fileName, params string[] extraLegacyDirs)
    {
        var stableDir = StateDirectory;
        var target = Path.Combine(stableDir, fileName);
        try
        {
            Directory.CreateDirectory(stableDir);
            if (!File.Exists(target))
            {
                var legacy = FindNewestLegacyCopy(fileName, extraLegacyDirs);
                if (legacy is not null) File.Copy(legacy, target, overwrite: false);
            }
        }
        catch { /* fall through: callers already tolerate missing/unwritable config files */ }
        return target;
    }

    /// <summary>Walks up from the binaries to the folder that contains the API project file; null when running somewhere else.</summary>
    public static string? FindProjectDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, ProjectFile))) return dir.FullName;
        return null;
    }

    /// <summary>Repo root = the parent of "backend" that contains the API project; works from bin\*, publish\ or the project folder.</summary>
    public static string? FindRepoSubdirectory(params string[] relativeParts)
    {
        var project = FindProjectDirectory();
        var root = project is null ? null : Directory.GetParent(project)?.Parent?.FullName;
        if (root is null) return null;
        var candidate = Path.Combine([root, .. relativeParts]);
        return Directory.Exists(candidate) ? candidate : null;
    }

    private static string? FindNewestLegacyCopy(string fileName, string[] extraLegacyDirs)
    {
        var dirs = new List<string> { AppContext.BaseDirectory };
        dirs.AddRange(extraLegacyDirs);

        var project = FindProjectDirectory();
        if (project is not null)
        {
            dirs.Add(project);
            dirs.Add(Path.Combine(project, "publish"));
            var bin = Path.Combine(project, "bin");
            if (Directory.Exists(bin))
                foreach (var configDir in Directory.GetDirectories(bin))
                    dirs.AddRange(Directory.GetDirectories(configDir));
        }

        return dirs
            .Select(d => Path.Combine(d, fileName))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }
}

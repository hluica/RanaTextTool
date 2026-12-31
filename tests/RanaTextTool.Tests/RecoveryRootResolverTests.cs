using RanaTextTool.Models;
using RanaTextTool.Services;

namespace RanaTextTool.Tests;

public class RecoveryRootResolverTests
{
    private static Func<Environment.SpecialFolder, string?> Folders(string? local, string? profile)
        => folder => folder switch
        {
            Environment.SpecialFolder.LocalApplicationData => local,
            Environment.SpecialFolder.UserProfile => profile,
            _ => throw new InvalidOperationException($"Unexpected special folder: {folder}"),
        };

    [Fact]
    public void ConfiguredRoot_TakesPriority_AndIsNotExtended()
    {
        using var temp = new TempDirectory();
        string configured = Path.Combine(temp.Path, "custom-backup");
        string local = Path.Combine(temp.Path, "local");
        string profile = Path.Combine(temp.Path, "home");

        string resolved = RecoveryRootResolver.Resolve(configured, Folders(local, profile));

        Assert.Equal(Path.GetFullPath(configured), resolved);
    }

    [Fact]
    public void UnsetOrEmptyConfiguredRoot_UsesLocalApplicationDataSubdirectory()
    {
        using var temp = new TempDirectory();
        string local = Path.Combine(temp.Path, "local");
        string profile = Path.Combine(temp.Path, "home");

        foreach (string? configured in new[] { null, string.Empty })
        {
            string resolved = RecoveryRootResolver.Resolve(configured, Folders(local, profile));
            Assert.Equal(Path.GetFullPath(Path.Combine(local, "RanaTextTool")), resolved);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative/local")]
    public void UnavailableLocalApplicationData_FallsBackToUserProfileDotDirectory(string? local)
    {
        using var temp = new TempDirectory();
        string profile = Path.Combine(temp.Path, "home");

        string resolved = RecoveryRootResolver.Resolve(null, Folders(local, profile));

        Assert.Equal(Path.GetFullPath(Path.Combine(profile, ".RanaTextTool")), resolved);
    }

    [Fact]
    public void LocalApplicationDataFailure_FallsBackToUserProfileDotDirectory()
    {
        using var temp = new TempDirectory();
        string profile = Path.Combine(temp.Path, "home");
        string? GetFolder(Environment.SpecialFolder folder)
        {
            if (folder == Environment.SpecialFolder.LocalApplicationData)
            {
                throw new PlatformNotSupportedException();
            }

            return profile;
        }

        string resolved = RecoveryRootResolver.Resolve(null, GetFolder);

        Assert.Equal(Path.GetFullPath(Path.Combine(profile, ".RanaTextTool")), resolved);
    }

    [Theory]
    [InlineData("relative/root")]
    [InlineData("   ")]
    public void InvalidConfiguredRoot_IsRejectedWithoutFallback(string configured)
    {
        using var temp = new TempDirectory();

        RecoveryException error = Assert.Throws<RecoveryException>(
            () => RecoveryRootResolver.Resolve(configured, Folders(temp.FileName("local"), temp.FileName("home"))));

        Assert.Contains("RANATEXTTOOL_BACKUP_ROOT", error.Message);
    }

    [Fact]
    public void MissingAllLocations_IsRejectedWithGuidance()
    {
        RecoveryException error = Assert.Throws<RecoveryException>(
            () => RecoveryRootResolver.Resolve(null, Folders(null, "relative/home")));

        Assert.Contains("RANATEXTTOOL_BACKUP_ROOT", error.Message);
    }
}

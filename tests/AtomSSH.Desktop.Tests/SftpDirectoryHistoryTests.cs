using AtomSSH.Core.Profiles;
using AtomSSH.Core.ValueObjects;
using AtomSSH.Desktop.Sftp;

namespace AtomSSH.Desktop.Tests;

public sealed class SftpDirectoryHistoryTests
{
    [Fact]
    public void RecentPathsAreReusableOnlyWithinTheSameHostProfileAndLogin()
    {
        var histories = new SftpDirectoryHistory();
        var profile = new SshProfile(SshProfileId.New(), "Files", new(new("files.example"), 22),
            "operator", SshAuthMethod.PrivateKey, null, null, null);
        var paths = histories.ForHost(profile);
        paths.Visit("/logs");
        paths.Visit("/Logs");
        paths.Visit("/logs");

        Assert.Equal(new[] { "/logs", "/Logs" }, histories.ForHost(profile with { Name = "Renamed" }).Paths);
        Assert.Empty(histories.Local.Paths);
        Assert.Empty(histories.ForHost(profile with { Id = SshProfileId.New() }).Paths);
        Assert.Empty(histories.ForHost(profile with { UserName = "guest" }).Paths);
        Assert.Empty(histories.ForHost(profile with { Endpoint = new(new("other.example"), 22) }).Paths);
    }

    [Fact]
    public void RevisitingAPathMovesItToTheFrontWithoutEvictingAnotherPath()
    {
        var paths = new RecentDirectories(StringComparer.Ordinal);
        for (var index = 0; index < 13; index++) paths.Visit($"/{index}");
        paths.Visit("/1");

        Assert.Equal("/1", paths.Paths[0]);
        Assert.Equal("/12", paths.Paths[1]);
        Assert.Equal(12, paths.Paths.Count);
        Assert.DoesNotContain("/0", paths.Paths);
    }
}

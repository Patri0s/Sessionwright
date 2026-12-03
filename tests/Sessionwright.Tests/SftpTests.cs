using Xunit;

namespace Sessionwright.Tests;

/// <summary>The file panel's pieces: paths on the server, sizes, a listing's attributes, scp into a folder there.</summary>
public class SftpTests
{
    [Theory]
    [InlineData("/home/demo", "/home")]
    [InlineData("/home/demo/", "/home")]
    [InlineData("/home", "/")]
    [InlineData("/", null)]
    [InlineData("C:/Users", "C:")]
    public void TheFolderAboveOne(string path, string? expected) => Assert.Equal(expected, Sftp.Parent(path));

    [Fact]
    public void ANameJoinsItsFolder()
    {
        Assert.Equal("/a.txt", Sftp.Join("/", "a.txt"));
        Assert.Equal("/home/demo/a b.txt", Sftp.Join("/home/demo", "a b.txt"));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(2L * 1024 * 1024, "2 MB")]
    public void ASizeReadsInUnits(long bytes, string expected) =>
        Assert.Equal(expected, Sftp.Size(bytes).Replace(',', '.'));

    // Size, owner, permissions, times and one extension, as OpenSSH's sftp-server sends them.
    [Fact]
    public void AttributesReadWhatThePanelShows()
    {
        byte[] data =
        [
            0x80, 0, 0, 0x0F, // flags: size, owner, permissions, times, extended
            0, 0, 0, 0, 0, 0, 0x04, 0x00, // size 1024
            0, 0, 0x03, 0xE8, 0, 0, 0x03, 0xE8, // uid, gid
            0, 0, 0x41, 0xED, // 040755: a folder
            0, 0, 0, 1, 0x65, 0x53, 0xF1, 0x00, // last read, last written (2023-11-14 22:13:20 UTC)
            0, 0, 0, 1, 0, 0, 0, 1, (byte)'k', 0, 0, 0, 1, (byte)'v',
        ];
        var (size, permissions, modified) = new Sftp.Reader(data, 0).Attributes();
        Assert.Equal(1024, size);
        Assert.Equal(0x4000u, permissions & 0xF000);
        Assert.Equal(new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc), modified!.Value.ToUniversalTime());
    }

    [Fact]
    public void ScpSendsIntoAFolderThere()
    {
        Assert.Equal(["-P", "22", "-r", "--", "C:/a.txt", "deploy@lnx01:/var/www/my site/"],
            Ssh.ScpArguments("lnx01", 22, "deploy", ["C:/a.txt"], folder: "/var/www/my site"));
        Assert.Equal(["-P", "22", "-r", "--", "C:/a.txt", "lnx01:/"], Ssh.ScpArguments("lnx01", 22, null, ["C:/a.txt"], folder: "/"));
        Assert.Null(Ssh.ScpArguments("lnx01", 22, null, ["C:/a.txt"], folder: "/tmp\n/x"));
    }
}

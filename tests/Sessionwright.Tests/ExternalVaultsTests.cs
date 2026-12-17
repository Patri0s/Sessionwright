using Sessionwright;
using Xunit;

public class ExternalVaultsTests
{
    // What the credentials form saves is what is read back: the source, the item and (KeePass) the database file.
    [Theory]
    [InlineData(VaultKind.Azure, "https://kv-dev.vault.azure.net/secrets/admin", "", "https://kv-dev.vault.azure.net/secrets/admin")]
    [InlineData(VaultKind.Bitwarden, " srv01 admin ", "", "bitwarden:srv01 admin")]
    [InlineData(VaultKind.KeePass, "Servers/srv01", "\"C:\\Vaults\\Team.kdbx\"", "keepass:C:\\Vaults\\Team.kdbx|Servers/srv01")]
    public void ComposesAndParsesAReference(VaultKind kind, string item, string file, string reference)
    {
        Assert.Equal(reference, ExternalVaults.Compose(kind, item, file));
        Assert.Equal((kind, item.Trim(), file.Trim('"')), ExternalVaults.Parse(reference));
    }

    // Nothing named, nothing to read: the password is then the one saved here (or asked for).
    [Fact]
    public void NoItem_NoReference()
    {
        Assert.Null(ExternalVaults.Compose(VaultKind.Bitwarden, "  ", ""));
        Assert.Null(ExternalVaults.Compose(VaultKind.None, "x", ""));
        Assert.Equal(VaultKind.None, ExternalVaults.Parse(null).Kind);
        Assert.False(ExternalVaults.Locked("https://kv-dev.vault.azure.net/secrets/admin"));
        Assert.True(ExternalVaults.Locked("bitwarden:srv01"));
    }
}

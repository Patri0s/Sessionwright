using System.IO;
using System.Text.Json;
using Sessionwright;
using Xunit;

public class AzureVmsTests
{
    // The address a token for Key Vault goes to: only a secret of a vault in Azure's public cloud, over https.
    [Theory]
    [InlineData("https://kv-dev.vault.azure.net/secrets/admin", true)]
    [InlineData("https://kv-dev.vault.azure.net/secrets/admin/0123456789abcdef", true)]
    [InlineData("https://KV-DEV.VAULT.AZURE.NET/Secrets/admin/", true)]
    [InlineData("http://kv-dev.vault.azure.net/secrets/admin", false)]
    [InlineData("https://kv-dev.vault.azure.net:8443/secrets/admin", false)]
    [InlineData("https://kv-dev.vault.azure.net.example.test/secrets/admin", false)]
    [InlineData("https://user@kv-dev.vault.azure.net/secrets/admin", false)]
    [InlineData("https://kv-dev.vault.azure.net/keys/admin", false)]
    [InlineData("https://kv-dev.vault.azure.net/secrets/", false)]
    [InlineData("https://kv-dev.vault.azure.net/secrets/admin?api-version=1", false)]
    [InlineData("https://kv-dev.vault.azure.net/secrets/a/b/c", false)]
    [InlineData("kv-dev", false)]
    [InlineData(null, false)]
    public void KnowsAKeyVaultSecretAddress(string? address, bool valid) => Assert.Equal(valid, AzureVms.IsVaultSecret(address));

    // The vault's answer without a token names its tenant: the token is asked for there, not in the account's home.
    [Fact]
    public void ReadsTheVaultsTenantFromItsChallenge()
    {
        Assert.Equal("72f988bf-86f1-41af-91ab-2d7cd011db47", AzureVms.VaultTenant(
            """Bearer authorization="https://login.microsoftonline.com/72f988bf-86f1-41af-91ab-2d7cd011db47", resource="https://vault.azure.net" """));
        Assert.Null(AzureVms.VaultTenant("Bearer realm=\"x\""));
        Assert.Null(AzureVms.VaultTenant(null));
    }

    // A region's code and the name Azure shows for it, from the subscription's locations.
    [Fact]
    public void ReadsRegionNames()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""{"name":"westeurope","displayName":"West Europe","regionalDisplayName":"(Europe) West Europe"}""");
        Assert.Equal(("westeurope", "West Europe"), AzureVms.ParseRegion(doc.RootElement));
        using var bad = System.Text.Json.JsonDocument.Parse("""{"name":"westeurope"}""");
        Assert.Null(AzureVms.ParseRegion(bad.RootElement));
    }

    [Fact]
    public void ParsesVmFromStatusOnlyList()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "/subscriptions/1111/resourceGroups/DEV-RG/providers/Microsoft.Compute/virtualMachines/DEV-12",
              "name": "DEV-12",
              "location": "westeurope",
              "properties": { "instanceView": { "statuses": [
                { "code": "ProvisioningState/succeeded" },
                { "code": "PowerState/deallocated" }
              ] } }
            }
            """);
        var vm = AzureVms.ParseVm(doc.RootElement);
        Assert.Equal(new AzureVms.ParsedVm("DEV-RG", "DEV-12", "westeurope", VmPowerState.Deallocated), vm);
    }

    [Theory]
    [InlineData("""{ "statuses": [ { "code": "PowerState/running" } ] }""", VmPowerState.Running)]
    [InlineData("""{ "statuses": [ { "code": "PowerState/Starting" } ] }""", VmPowerState.Starting)]
    [InlineData("""{ "statuses": [ { "code": "PowerState/hibernated" } ] }""", VmPowerState.Unknown)]
    [InlineData("""{ "statuses": [ { "code": "ProvisioningState/updating" } ] }""", VmPowerState.Unknown)]
    [InlineData("""{ }""", VmPowerState.Unknown)]
    public void ReadsPowerState(string instanceView, VmPowerState expected)
    {
        using var doc = JsonDocument.Parse(instanceView);
        Assert.Equal(expected, AzureVms.PowerState(doc.RootElement));
    }

    [Fact]
    public void IgnoresItemsWithoutResourceGroup()
    {
        using var doc = JsonDocument.Parse("""{ "id": "/subscriptions/1111/providers/x" }""");
        Assert.Null(AzureVms.ParseVm(doc.RootElement));
    }
}

public class AzureSignInPageTests
{
    [Fact]
    public void ErrorPageTakesMsalPlaceholders()
    {
        var page = string.Format(AzureVms.SignInPage(false, "Sign-in failed", "Try again. {0}: {1}"), "access_denied", "User cancelled");
        Assert.Contains("access_denied: User cancelled", page);
        Assert.Contains(":root{color-scheme", page);
    }

    [Fact]
    public void SuccessPageIsPlainHtmlWithEntities()
    {
        var page = AzureVms.SignInPage(true, "Zalogowano", "Możesz zamknąć");
        Assert.DoesNotContain("{{", page);
        Assert.Contains("Mo&#380;esz", page);
        if (Environment.GetEnvironmentVariable("SESSIONWRIGHT_PAGE_PREVIEW") is { } dir)
        {
            File.WriteAllText(Path.Combine(dir, "ok.html"), page);
            File.WriteAllText(Path.Combine(dir, "err.html"), string.Format(AzureVms.SignInPage(false, "Logowanie nie powiodło się", "Zamknij tę kartę i spróbuj ponownie w Sessionwright. {0}: {1}"), "access_denied", "The user cancelled."));
        }
    }
}

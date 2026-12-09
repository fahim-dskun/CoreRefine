using CoreRefine.Rules;
using Xunit;

namespace CoreRefine.Tests;

public sealed class RuleCatalogAuthenticatorTests
{
    [Fact]
    public void VerifyCatalogSignature_AcceptsValidEcdsaSignature_AndRejectsTamperedPayload()
    {
        const string payload = """{"schemaVersion":"1.1","catalogVersion":"test","generatedBy":"DSKUN.DEV","rules":[]}""";
        var (sig, pubKey) = RuleCatalogAuthenticator.SignForTesting(payload);

        Assert.True(RuleCatalogAuthenticator.VerifyCatalogSignature(payload, sig, pubKey));

        // Attacker modifies payload (even if they recomputed a SHA-256 hash, ECDSA verification fails)
        const string tamperedPayload = """{"schemaVersion":"1.1","catalogVersion":"evil","generatedBy":"DSKUN.DEV","rules":[]}""";
        Assert.False(RuleCatalogAuthenticator.VerifyCatalogSignature(tamperedPayload, sig, pubKey));
        Assert.False(RuleCatalogAuthenticator.VerifyCatalogSignature(payload, "invalid-base64!", pubKey));
        Assert.False(RuleCatalogAuthenticator.VerifyCatalogSignature(payload, string.Empty, pubKey));
    }
}

using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Rules;
using Xunit;

namespace CoreRefine.Tests;

public sealed class RuleCatalogTests
{
    [Fact]
    public async Task ShippedCatalog_EnablesSupportedRepairsAndKeepsProtectedActionsDisabled()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        var provider = new JsonRuleCatalogProvider(catalogPath);

        var catalog = await provider.LoadCatalogAsync();

        Assert.Equal("1.1", catalog.SchemaVersion);
        Assert.True(catalog.Rules.Count >= 40);
        Assert.All(catalog.Rules, rule =>
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Id));
            Assert.NotEmpty(rule.SourceReferences);
        });

        Assert.All(catalog.Rules.Where(rule => rule.ExecutionMethod is AllowlistedExecutionMethod.RunDismRestoreHealth
            or AllowlistedExecutionMethod.RunSfcScanNow), rule =>
            {
                Assert.True(rule.ExecutionEnabled);
                Assert.True(rule.RequiresAdmin);
                Assert.False(rule.Reversible);
            });
        Assert.False(catalog.Rules.Single(r => r.Id == "DEB-WIDGETS-COPILOT-003").ExecutionEnabled);
        Assert.False(catalog.Rules.Single(r => r.Id == "WUP-RESET-CACHE-002").ExecutionEnabled);
    }

    [Fact]
    public async Task ShippedCatalog_Sha256Verification_SucceedsForValidAndFailsOnTamper()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        var provider = new JsonRuleCatalogProvider(catalogPath);
        var hash = await provider.ComputeCatalogSha256Async();
        var rawJson = await File.ReadAllTextAsync(catalogPath);

        var verified = JsonRuleCatalogProvider.ParseFromJson(rawJson, expectedSha256: hash);
        Assert.NotEmpty(verified.Rules);

        Assert.Throws<InvalidDataException>(() =>
            JsonRuleCatalogProvider.ParseFromJson(rawJson, expectedSha256: "0000000000000000"));
    }

    [Fact]
    public void ParseFromJson_RejectsArbitraryUnlistedExecutionMethod()
    {
        const string invalidJson = """
        {
          "schemaVersion": "1.0",
          "catalogVersion": "test",
          "generatedBy": "test",
          "rules": [
            {
              "id": "BAD-001",
              "title": "Bad",
              "category": "Cleaner",
              "description": "Bad",
              "detectionCriteria": "None",
              "sourceReferences": ["https://learn.microsoft.com/"],
              "windowsCompatibility": { "minBuild": 19045 },
              "riskLevel": "Low",
              "requiresAdmin": false,
              "executionMethod": "ArbitraryRemotePowerShell",
              "executionEnabled": false,
              "validationStatus": "DocumentedCandidate",
              "reversible": false,
              "potentialSideEffects": "None",
              "recoveryProcedure": "None",
              "verificationMethod": "None"
            }
          ]
        }
        """;

        Assert.Throws<JsonException>(() => JsonRuleCatalogProvider.ParseFromJson(invalidJson));
    }

    [Fact]
    public void ParseFromJson_RejectsDuplicateRuleIds()
    {
        const string duplicateJson = """
        {
          "schemaVersion": "1.0",
          "catalogVersion": "test",
          "generatedBy": "test",
          "rules": [
            {
              "id": "DUP-001",
              "title": "First",
              "category": "Cleaner",
              "description": "First",
              "detectionCriteria": "None",
              "sourceReferences": ["https://learn.microsoft.com/"],
              "windowsCompatibility": { "minBuild": 19045 },
              "riskLevel": "Low",
              "requiresAdmin": false,
              "executionMethod": "ReadOnlyInspection",
              "executionEnabled": false,
              "validationStatus": "DocumentedCandidate",
              "reversible": true,
              "potentialSideEffects": "None",
              "recoveryProcedure": "None",
              "verificationMethod": "Check"
            },
            {
              "id": "DUP-001",
              "title": "Second",
              "category": "Cleaner",
              "description": "Second",
              "detectionCriteria": "None",
              "sourceReferences": ["https://learn.microsoft.com/"],
              "windowsCompatibility": { "minBuild": 19045 },
              "riskLevel": "Low",
              "requiresAdmin": false,
              "executionMethod": "ReadOnlyInspection",
              "executionEnabled": false,
              "validationStatus": "DocumentedCandidate",
              "reversible": true,
              "potentialSideEffects": "None",
              "recoveryProcedure": "None",
              "verificationMethod": "Check"
            }
          ]
        }
        """;

        Assert.Throws<InvalidDataException>(() => JsonRuleCatalogProvider.ParseFromJson(duplicateJson));
    }
}

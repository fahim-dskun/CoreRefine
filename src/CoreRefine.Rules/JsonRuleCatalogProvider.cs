using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Rules;

public sealed class JsonRuleCatalogProvider : IRuleCatalogProvider
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _catalogPath;

    public JsonRuleCatalogProvider(string? catalogPath = null)
    {
        _catalogPath = catalogPath ?? Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
    }

    public async Task<RuleCatalog> LoadCatalogAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_catalogPath))
            throw new FileNotFoundException($"Rule catalog file not found at '{_catalogPath}'.", _catalogPath);

        await using var stream = File.OpenRead(_catalogPath);
        var catalog = await JsonSerializer.DeserializeAsync<RuleCatalog>(stream, SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException($"Failed to deserialize rule catalog at '{_catalogPath}'.");

        ValidateCatalog(catalog);
        return catalog;
    }

    public async Task<string> ComputeCatalogSha256Async(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_catalogPath))
            throw new FileNotFoundException($"Rule catalog file not found at '{_catalogPath}'.", _catalogPath);

        await using var stream = File.OpenRead(_catalogPath);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    public static RuleCatalog ParseFromJson(string json, string? expectedSha256 = null)
    {
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actualHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
            if (!string.Equals(actualHash, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Rule catalog SHA-256 integrity check failed.");
        }

        var catalog = JsonSerializer.Deserialize<RuleCatalog>(json, SerializerOptions)
            ?? throw new InvalidDataException("Failed to deserialize rule catalog JSON.");

        ValidateCatalog(catalog);
        return catalog;
    }

    private static void ValidateCatalog(RuleCatalog catalog)
    {
        if (catalog.SchemaVersion is not ("1.0" or "1.1"))
            throw new InvalidDataException($"Unsupported rule schema version '{catalog.SchemaVersion}'. Expected '1.0' or '1.1'.");

        if (catalog.Rules.Count == 0)
            throw new InvalidDataException("Rule catalog must contain at least one rule.");

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in catalog.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Id))
                throw new InvalidDataException("Rule ID cannot be blank.");

            if (!seenIds.Add(rule.Id))
                throw new InvalidDataException($"Duplicate rule ID '{rule.Id}' found in catalog.");

            if (rule.SourceReferences.Count == 0)
                throw new InvalidDataException($"Rule '{rule.Id}' must declare at least one source reference.");

            if (string.IsNullOrWhiteSpace(rule.VerificationMethod))
                throw new InvalidDataException($"Rule '{rule.Id}' must define a verification method.");

            if (rule.LiveValidatedBuilds.Any(build => build < rule.WindowsCompatibility.MinBuild ||
                build > rule.WindowsCompatibility.MaxBuild))
                throw new InvalidDataException($"Rule '{rule.Id}' declares a live build outside its compatibility range.");

            if (rule.TargetSpec?.AllowedFileExtensions.Any(extension =>
                extension.Length < 2 || extension[0] != '.' || !extension.Skip(1).All(char.IsAsciiLetterOrDigit)) == true)
                throw new InvalidDataException($"Rule '{rule.Id}' has an invalid allowed file extension.");
        }
    }
}

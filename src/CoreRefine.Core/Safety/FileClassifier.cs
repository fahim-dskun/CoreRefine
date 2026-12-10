using CoreRefine.Core.Models;

namespace CoreRefine.Core.Safety;

public static class FileClassifier
{
    /// <summary>
    /// True when files of this classification count toward routine cleanup and are selected by default.
    /// Every other classification is optional and is never auto-selected.
    /// </summary>
    public static bool IsSelectedByDefault(FileClassification classification) =>
        classification is FileClassification.VerifiedDisposable or FileClassification.RegenerableCache;

    public static ClassifiedFileItem Classify(
        string ruleId,
        string fullPath,
        long sizeBytes,
        DateTimeOffset lastModifiedUtc,
        FileClassification ruleDefaultClassification,
        string associatedApp,
        string detectionReason,
        string consequence,
        bool recoverable,
        bool isLockedByRunningProcess,
        bool isHardLinked,
        bool isCloudPlaceholder)
    {
        if (ProtectedPaths.IsProtectedFilesystemPath(fullPath) ||
            ProtectedPaths.IsProtectedCredentialOrSaveArtifact(fullPath) ||
            isCloudPlaceholder ||
            isLockedByRunningProcess)
        {
            var reason = isCloudPlaceholder
                ? "Cloud placeholder file (OneDrive/Cloud Files). Skipped to prevent hydration or remote deletion."
                : isLockedByRunningProcess
                    ? $"Associated application '{associatedApp}' is currently running."
                    : "Protected system, credential, or user data path.";

            return new ClassifiedFileItem
            {
                RuleId = ruleId,
                FullPath = fullPath,
                SizeBytes = sizeBytes,
                LastModifiedUtc = lastModifiedUtc,
                Classification = FileClassification.ProtectedOrActive,
                DetectionReason = reason,
                AssociatedApp = associatedApp,
                Consequence = "Protected from automatic modification.",
                Recoverable = false,
                IsSelectedByDefault = false,
                IsLockedByRunningProcess = isLockedByRunningProcess,
                IsHardLinked = isHardLinked,
                IsCloudPlaceholder = isCloudPlaceholder
            };
        }

        if (isHardLinked)
        {
            return new ClassifiedFileItem
            {
                RuleId = ruleId,
                FullPath = fullPath,
                SizeBytes = sizeBytes,
                LastModifiedUtc = lastModifiedUtc,
                Classification = FileClassification.PotentiallyValuable,
                DetectionReason = "Hard-linked file (multiple directory links share the same data stream).",
                AssociatedApp = associatedApp,
                Consequence = "Deleting one hard link does not reclaim physical disk space while other links remain.",
                Recoverable = recoverable,
                IsSelectedByDefault = false,
                IsLockedByRunningProcess = false,
                IsHardLinked = true,
                IsCloudPlaceholder = false
            };
        }

        // Potentially valuable, potential leftovers, and unknown files are NEVER auto-selected.
        bool autoSelect = IsSelectedByDefault(ruleDefaultClassification);

        return new ClassifiedFileItem
        {
            RuleId = ruleId,
            FullPath = fullPath,
            SizeBytes = sizeBytes,
            LastModifiedUtc = lastModifiedUtc,
            Classification = ruleDefaultClassification,
            DetectionReason = detectionReason,
            AssociatedApp = associatedApp,
            Consequence = consequence,
            Recoverable = recoverable,
            IsSelectedByDefault = autoSelect,
            IsLockedByRunningProcess = false,
            IsHardLinked = false,
            IsCloudPlaceholder = false
        };
    }
}

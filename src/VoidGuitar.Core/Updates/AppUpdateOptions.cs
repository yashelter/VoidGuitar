namespace VoidGuitar.Core.Updates;

public sealed record AppUpdateOptions(string Repository, string CurrentVersion, string AssetSuffix)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Repository) && !string.IsNullOrWhiteSpace(AssetSuffix);
}

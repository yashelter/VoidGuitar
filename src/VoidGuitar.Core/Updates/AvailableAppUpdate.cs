namespace VoidGuitar.Core.Updates;

public sealed record AvailableAppUpdate(string Tag, string AssetName, Uri DownloadUri, long Size, string? Digest);

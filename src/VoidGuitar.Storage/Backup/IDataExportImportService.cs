namespace VoidGuitar.Storage.Backup;

/// <summary>
/// Full profile backup export/import (JSON and ZIP) and local profile deletion service (Spec 15.4, 17.3).
/// </summary>
public interface IDataExportImportService
{
    Task<VoidGuitarBackupPackage> ExportBackupPackageAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<string> ExportBackupJsonAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<byte[]> ExportBackupZipAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<BackupImportResult> ImportBackupJsonAsync(
        string json,
        Guid? targetUserId = null,
        CancellationToken cancellationToken = default);

    Task<BackupImportResult> ImportBackupZipAsync(
        byte[] zipBytes,
        Guid? targetUserId = null,
        CancellationToken cancellationToken = default);

    Task DeleteUserProfileDataAsync(
        Guid userId,
        bool reseedLocalDefaults = true,
        CancellationToken cancellationToken = default);
}

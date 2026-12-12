using System.Security.Cryptography;
using VoidGuitar.Core.Entities;
using VoidGuitar.Storage.Sync;

namespace VoidGuitar.Storage;

internal static class TablatureFiles
{
    private const string ASSET_PREFIX = "_content/";
    private static readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoidGuitar", "tabs");

    public static async Task PackAsync(Song song, CancellationToken cancellationToken)
    {
        foreach (SongFile file in song.Files)
        {
            if (file.StoragePath.StartsWith(ASSET_PREFIX, StringComparison.Ordinal))
            {
                continue;
            }

            string path = file.StoragePath;
            file.StoragePath = string.Empty;
            if (File.Exists(path) && Path.GetDirectoryName(Path.GetFullPath(path)) == _directory)
            {
                if (new FileInfo(path).Length > SyncPushRequest.MAX_FILE_BYTES)
                {
                    throw new InvalidDataException("Tablature exceeds the transfer limit.");
                }
                file.Content = await File.ReadAllBytesAsync(path, cancellationToken);
                file.ContentHashSha256 = Convert.ToHexString(SHA256.HashData(file.Content));
            }
        }
    }

    public static async Task RestoreAsync(Song song, CancellationToken cancellationToken)
    {
        foreach (SongFile file in song.Files)
        {
            if (file.Content is null)
            {
                if (file.StoragePath?.StartsWith(ASSET_PREFIX, StringComparison.Ordinal) != true)
                {
                    file.StoragePath = string.Empty;
                }
                continue;
            }

            string extension = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
            if (extension is not (".gp" or ".gp3" or ".gp4" or ".gp5" or ".gpx" or ".xml" or ".musicxml" or ".mxl" or ".alphatex") ||
                file.Content.Length > SyncPushRequest.MAX_FILE_BYTES)
            {
                throw new InvalidDataException("Invalid tablature file.");
            }

            string hash = Convert.ToHexString(SHA256.HashData(file.Content));
            if (!string.IsNullOrWhiteSpace(file.ContentHashSha256) &&
                !string.Equals(hash, file.ContentHashSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Tablature checksum mismatch.");
            }

            Directory.CreateDirectory(_directory);
            file.StoragePath = Path.Combine(_directory, $"{hash}{extension}");
            file.FileSizeBytes = file.Content.Length;
            if (!File.Exists(file.StoragePath))
            {
                string temporaryPath = Path.Combine(_directory, Path.GetRandomFileName());
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, file.Content, cancellationToken);
                    File.Move(temporaryPath, file.StoragePath, overwrite: true);
                }
                finally
                {
                    File.Delete(temporaryPath);
                }
            }
            file.Content = null;
        }
    }
}

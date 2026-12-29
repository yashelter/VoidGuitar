namespace VoidGuitar.UI.Tablature;

public sealed class LocalTablatureStore
{
    private readonly string _directory;

    public LocalTablatureStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _directory = Path.GetFullPath(Path.Combine(dataDirectory, "tabs"));
    }

    public async Task<string> SaveAsync(Guid id, string extension, byte[] bytes, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty || !extension.StartsWith('.') || extension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            extension.Contains('/') || extension.Contains('\\'))
        {
            throw new ArgumentException("Invalid tablature file name.");
        }

        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, $"{id:N}{extension.ToLowerInvariant()}");
        string temporaryPath = Path.Combine(_directory, Path.GetRandomFileName());
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken);
            File.Move(temporaryPath, path);
        }
        finally
        {
            File.Delete(temporaryPath);
        }

        return path;
    }

    public bool IsManaged(string path, Guid id) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        Path.GetDirectoryName(Path.GetFullPath(path))?.Equals(_directory, StringComparison.OrdinalIgnoreCase) == true &&
        Path.GetFileNameWithoutExtension(path).Equals(id.ToString("N"), StringComparison.OrdinalIgnoreCase);

    public Task<byte[]> ReadAsync(string path, Guid id, CancellationToken cancellationToken = default)
    {
        if (!IsManaged(path, id))
        {
            throw new InvalidDataException("Invalid local tablature path.");
        }

        return File.ReadAllBytesAsync(path, cancellationToken);
    }

    public void Delete(string path, Guid id)
    {
        if (IsManaged(path, id))
        {
            File.Delete(path);
        }
    }
}

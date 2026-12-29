using VoidGuitar.Core.Tablature;
using VoidGuitar.UI.Tablature;

namespace VoidGuitar.UI.Tests;

public sealed class DesktopLibraryTests
{
    [Fact]
    public async Task Store_RoundTripsOnlyManagedFiles()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"voidguitar-test-{Guid.NewGuid():N}");
        LocalTablatureStore store = new(directory);
        Guid id = Guid.NewGuid();
        byte[] content = [1, 2, 3];
        string path = await store.SaveAsync(id, ".gp", content);
        try
        {
            Assert.True(store.IsManaged(path, id));
            Assert.False(store.IsManaged(path, Guid.NewGuid()));
            Assert.False(store.IsManaged("mem://tab.gp", id));
            Assert.Equal(content, await store.ReadAsync(path, id));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(path, Guid.NewGuid()));
        }
        finally
        {
            store.Delete(path, id);
            Directory.Delete(Path.Combine(directory, "tabs"));
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task Store_RejectsPathTraversal()
    {
        LocalTablatureStore store = new(Path.GetTempPath());
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(Guid.NewGuid(), "../other.gp", [1]));
    }

    [Fact]
    public void FileInfo_DistinguishesSoloAndEnsembleVersions()
    {
        TablatureMetadata metadata = new()
        {
            PrimaryTuningMidiNotes = [38, 45, 50, 55, 59, 64],
            Tracks = [new TablatureTrackInfo { ProgramNumber = 27 }, new TablatureTrackInfo { IsPercussion = true }]
        };
        DesktopLibraryFileInfo solo = DesktopLibraryFileInfo.FromMetadata(metadata, "standard");
        Assert.True(solo.IsSolo);
        Assert.Contains("Гитара", solo.Instruments);
        Assert.Contains("Ударные", solo.Instruments);
        Assert.Equal("drop-d", solo.TuningId);

        metadata.Tracks.Add(new TablatureTrackInfo { ProgramNumber = 33 });
        DesktopLibraryFileInfo ensemble = DesktopLibraryFileInfo.FromMetadata(metadata, "standard");
        Assert.False(ensemble.IsSolo);
        Assert.Contains("Бас", ensemble.Instruments);
    }
}

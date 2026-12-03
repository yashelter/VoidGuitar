using VoidGuitar.Core;
using VoidGuitar.Storage;

namespace VoidGuitar.Storage.Tests;

public class SmokeTests
{
    [Fact]
    public void StorageModule_ShouldReferenceCore()
    {
        Assert.Equal("VoidGuitar.Storage", StorageAssemblyMarker.ModuleName);
        Assert.Equal(CoreAssemblyMarker.ModuleName, StorageAssemblyMarker.CoreModule);
    }
}

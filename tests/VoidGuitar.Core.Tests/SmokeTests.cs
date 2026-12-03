using VoidGuitar.Core;

namespace VoidGuitar.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void CoreModule_ShouldBeAccessible()
    {
        Assert.Equal("VoidGuitar.Core", CoreAssemblyMarker.ModuleName);
    }
}

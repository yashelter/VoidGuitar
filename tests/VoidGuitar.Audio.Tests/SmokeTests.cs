using VoidGuitar.Audio;
using VoidGuitar.Core;

namespace VoidGuitar.Audio.Tests;

public class SmokeTests
{
    [Fact]
    public void AudioModule_ShouldReferenceCore()
    {
        Assert.Equal("VoidGuitar.Audio", AudioAssemblyMarker.ModuleName);
        Assert.Equal(CoreAssemblyMarker.ModuleName, AudioAssemblyMarker.CoreModule);
    }
}

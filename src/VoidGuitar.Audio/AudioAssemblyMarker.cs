using VoidGuitar.Core;

namespace VoidGuitar.Audio;

/// <summary>
/// Assembly marker for the VoidGuitar.Audio project.
/// </summary>
public static class AudioAssemblyMarker
{
    public const string ModuleName = "VoidGuitar.Audio";
    public static string CoreModule => CoreAssemblyMarker.ModuleName;
}

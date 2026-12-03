using VoidGuitar.Core;

namespace VoidGuitar.Storage;

/// <summary>
/// Assembly marker for the VoidGuitar.Storage project.
/// </summary>
public static class StorageAssemblyMarker
{
    public const string ModuleName = "VoidGuitar.Storage";
    public static string CoreModule => CoreAssemblyMarker.ModuleName;
}

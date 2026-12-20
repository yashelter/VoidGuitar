using VoidGuitar.Core.Training;

namespace VoidGuitar.Core.Entities;

public sealed record RepertoireEntry(
    string Goal,
    DateTimeOffset SelectedAt,
    RepertoireProgress Progress,
    Guid? SectionId = null,
    int PerformanceSeconds = 0,
    string Instrument = "");

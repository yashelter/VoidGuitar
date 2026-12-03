namespace VoidGuitar.Audio.Tests;

// Other DSP tests can drain shared array pools between warmup and allocation measurements.
[CollectionDefinition(nameof(DspZeroAllocationTestCollection), DisableParallelization = true)]
public sealed class DspZeroAllocationTestCollection
{
}

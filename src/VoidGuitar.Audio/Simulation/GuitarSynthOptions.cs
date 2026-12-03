namespace VoidGuitar.Audio;

/// <summary>
/// Configuration for <see cref="GuitarSignalSynthesizer"/>.
/// </summary>
public sealed record GuitarSynthOptions
{
    public static GuitarSynthOptions Default { get; } = new();

    public int SampleRate { get; init; } = 48000;

    /// <summary>
    /// Relative amplitudes of harmonics 1..6.
    /// </summary>
    public float[] HarmonicWeights { get; init; } = [1.0f, 0.55f, 0.35f, 0.22f, 0.12f, 0.06f];

    public double AttackMs { get; init; } = 8.0;
    public double DecayMs { get; init; } = 140.0;
    public double SustainLevel { get; init; } = 0.62;
    public double ReleaseMs { get; init; } = 45.0;

    /// <summary>
    /// Natural exponential string damping factor during sustain (1/seconds).
    /// </summary>
    public double StringDampingRate { get; init; } = 1.25;

    /// <summary>
    /// Extra damping multiplier applied per higher harmonic index.
    /// </summary>
    public double HarmonicDampingSlope { get; init; } = 0.30;

    /// <summary>
    /// Delay between consecutive strings when strumming a chord (milliseconds).
    /// </summary>
    public double StrumStaggerMs { get; init; } = 18.0;

    /// <summary>
    /// Optional additive noise floor amplitude (linear RMS/peak scale, 0 = clean).
    /// </summary>
    public float NoiseLevel { get; init; } = 0f;

    /// <summary>
    /// When true, additive noise uses Gaussian distribution (Box-Muller); otherwise uniform white noise.
    /// </summary>
    public bool UseGaussianNoise { get; init; } = true;

    /// <summary>
    /// Deterministic PRNG seed for noise generation.
    /// </summary>
    public int Seed { get; init; } = 42;
}

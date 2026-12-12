namespace VoidGuitar.Core.Entities;

public sealed record TransitionSample(string FromChordId, string ToChordId, int Milliseconds);

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VoidGuitar.Core.Music;

namespace VoidGuitar.Storage.Serialization;

/// <summary>
/// Shared JSON serialization settings and EF Core value converters for SQLite persistence.
/// </summary>
public static class StorageJsonOptions
{
    public static JsonSerializerOptions Default { get; } = CreateDefault();

    private static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, Default);

    public static T DeserializeOrDefault<T>(string? json, Func<T> fallbackFactory)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallbackFactory();
        }

        return JsonSerializer.Deserialize<T>(json, Default) ?? fallbackFactory();
    }
}

/// <summary>
/// EF Core value converter storing complex objects and nested collections as JSON strings in SQLite.
/// </summary>
public sealed class JsonValueConverter<T> : ValueConverter<T, string> where T : class, new()
{
    public JsonValueConverter()
        : base(
            value => StorageJsonOptions.Serialize(value),
            json => StorageJsonOptions.DeserializeOrDefault(json, () => new T()))
    {
    }
}

/// <summary>
/// Deep value comparer for mutable JSON-serialized collections and objects.
/// </summary>
public sealed class JsonValueComparer<T> : ValueComparer<T> where T : class, new()
{
    public JsonValueComparer()
        : base(
            (left, right) => AreEqual(left, right),
            value => ComputeHashCode(value),
            value => CreateSnapshot(value))
    {
    }

    private static bool AreEqual(T? left, T? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return string.Equals(
            StorageJsonOptions.Serialize(left),
            StorageJsonOptions.Serialize(right),
            StringComparison.Ordinal);
    }

    private static int ComputeHashCode(T value) =>
        StringComparer.Ordinal.GetHashCode(StorageJsonOptions.Serialize(value));

    private static T CreateSnapshot(T value) =>
        StorageJsonOptions.DeserializeOrDefault(StorageJsonOptions.Serialize(value), () => new T());
}

/// <summary>
/// Stores <see cref="DateTimeOffset"/> as fixed-width UTC ISO-8601 text for accurate SQLite ordering and filtering.
/// </summary>
public sealed class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, string>
{
    public UtcDateTimeOffsetConverter()
        : base(
            value => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            text => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
    {
    }
}

/// <summary>
/// Stores nullable <see cref="DateTimeOffset"/> as fixed-width UTC ISO-8601 text in SQLite.
/// </summary>
public sealed class NullableUtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset?, string?>
{
    public NullableUtcDateTimeOffsetConverter()
        : base(
            value => value.HasValue
                ? value.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
                : null,
            text => string.IsNullOrWhiteSpace(text)
                ? null
                : DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
    {
    }
}

/// <summary>
/// Serialization helper for <see cref="Tuning"/> and custom tuning lists.
/// </summary>
public static class TuningJsonSerializer
{
    public static string SerializeTuning(Tuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        return StorageJsonOptions.Serialize(tuning);
    }

    public static Tuning? DeserializeTuning(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<Tuning>(json, StorageJsonOptions.Default);

    public static string SerializeTuningList(IReadOnlyList<Tuning> tunings) =>
        StorageJsonOptions.Serialize(tunings);

    public static List<Tuning> DeserializeTuningList(string? json) =>
        StorageJsonOptions.DeserializeOrDefault(json, () => new List<Tuning>());
}

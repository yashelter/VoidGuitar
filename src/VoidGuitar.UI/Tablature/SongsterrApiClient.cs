using System.Net;
using System.Text.Json;
using VoidGuitar.Core.Tablature;

namespace VoidGuitar.UI.Tablature;

/// <summary>
/// Exception thrown when Songsterr API or CloudFront tab retrieval fails with a user-facing message.
/// </summary>
public sealed class SongsterrApiException : Exception
{
    public HttpStatusCode? StatusCode { get; }

    public SongsterrApiException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}

public sealed record SongsterrEndpoints(
    string Search = "https://www.songsterr.com/api/songs?pattern=",
    string Metadata = "https://www.songsterr.com/api/meta/",
    string Tracks = "https://dqsljvtekg760.cloudfront.net/");

/// <summary>
/// Typed HTTP client for Songsterr's public search, metadata, and CloudFront track JSON endpoints.
/// </summary>
public sealed class SongsterrApiClient : IDisposable
{
    private readonly SongsterrEndpoints _endpoints;
    private const int MaxRetries = 2;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public SongsterrApiClient(HttpClient? httpClient = null, SongsterrEndpoints? endpoints = null)
    {
        _endpoints = endpoints ?? new SongsterrEndpoints();
        if (httpClient is null)
        {
            var handler = new HttpClientHandler();
            if (!OperatingSystem.IsBrowser())
            {
                handler.AutomaticDecompression = DecompressionMethods.All;
            }
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }

        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("VoidGuitar/1.0 (+https://github.com/yashelter/VoidGuitar)");
        }
    }

    public async Task<IReadOnlyList<SongsterrSearchItem>> SearchAsync(
        string query,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var url = $"{_endpoints.Search}{Uri.EscapeDataString(query.Trim())}";
        using var doc = await GetJsonDocumentAsync(url, "Не удалось выполнить поиск на Songsterr.", notFoundMessage: null, ct);

        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var results = new List<SongsterrSearchItem>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var songId = GetInt64(item, "songId");
            if (songId <= 0)
            {
                continue;
            }

            results.Add(new SongsterrSearchItem
            {
                SongId = songId,
                Title = GetString(item, "title"),
                Artist = GetString(item, "artist"),
                HasChords = GetBool(item, "hasChords"),
                HasPlayer = GetBool(item, "hasPlayer"),
                DefaultTrack = GetInt32(item, "defaultTrack"),
                PopularTrack = GetInt32(item, "popularTrack"),
                Tracks = ParseTracks(item)
            });
        }

        return results;
    }

    public async Task<SongsterrSongMeta> GetSongMetadataAsync(
        long songId,
        CancellationToken ct = default)
    {
        if (songId <= 0)
        {
            throw new SongsterrApiException("Некорректный идентификатор композиции Songsterr.");
        }

        var url = $"{_endpoints.Metadata}{songId}";
        using var doc = await GetJsonDocumentAsync(
            url,
            $"Не удалось загрузить метаданные композиции #{songId} с Songsterr.",
            $"Композиция с ID {songId} не найдена на Songsterr (404).",
            ct);

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new SongsterrApiException("Songsterr вернул некорректный формат метаданных.");
        }

        var parsedSongId = GetInt64(root, "songId");
        var revisionId = GetInt64(root, "revisionId");
        var image = GetString(root, "image");

        if (revisionId <= 0 || string.IsNullOrWhiteSpace(image))
        {
            throw new SongsterrApiException("Для этой композиции отсутствуют данные активной ревизии или табулатуры.");
        }

        return new SongsterrSongMeta
        {
            SongId = parsedSongId > 0 ? parsedSongId : songId,
            RevisionId = revisionId,
            Title = GetString(root, "title"),
            Artist = GetString(root, "artist"),
            Image = image,
            DefaultTrack = GetInt32(root, "defaultTrack"),
            PopularTrack = GetInt32(root, "popularTrack"),
            Tracks = ParseTracks(root)
        };
    }

    public async Task<SongsterrTrackData> GetTrackDataAsync(
        long songId,
        long revisionId,
        string image,
        int trackIndex,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);

        var url = $"{_endpoints.Tracks}{songId}/{revisionId}/{Uri.EscapeDataString(image)}/{trackIndex}.json";
        using var doc = await GetJsonDocumentAsync(
            url,
            $"Не удалось загрузить дорожку #{trackIndex + 1} с сервера Songsterr.",
            $"Дорожка #{trackIndex + 1} не найдена или недоступна (404).",
            ct);

        return ParseTrackData(doc.RootElement);
    }

    public static SongsterrTrackData ParseTrackData(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new SongsterrApiException("Songsterr вернул пустые или неподдерживаемые данные дорожки.");
        }

        var tempoAutomations = new List<SongsterrTempoAutomation>();
        if (root.TryGetProperty("automations", out var automationsEl)
            && automationsEl.ValueKind == JsonValueKind.Object
            && automationsEl.TryGetProperty("tempo", out var tempoEl)
            && tempoEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tempoEl.EnumerateArray())
            {
                var bpm = GetDouble(item, "bpm");
                if (bpm > 0)
                {
                    tempoAutomations.Add(new SongsterrTempoAutomation
                    {
                        Measure = GetInt32(item, "measure"),
                        Position = GetDouble(item, "position"),
                        Bpm = bpm
                    });
                }
            }
        }

        var measures = new List<SongsterrMeasureData>();
        if (root.TryGetProperty("measures", out var measuresEl) && measuresEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var mEl in measuresEl.EnumerateArray())
            {
                measures.Add(ParseMeasure(mEl));
            }
        }

        return new SongsterrTrackData
        {
            Name = GetString(root, "name"),
            InstrumentId = GetInt32(root, "instrumentId"),
            Instrument = GetString(root, "instrument"),
            Strings = GetInt32(root, "strings"),
            Capo = GetInt32(root, "capo"),
            Frets = GetInt32(root, "frets"),
            Tuning = GetIntArray(root, "tuning"),
            Volume = GetNullableDouble(root, "volume"),
            Balance = GetNullableDouble(root, "balance"),
            TempoAutomations = tempoAutomations,
            Measures = measures
        };
    }

    private async Task<JsonDocument> GetJsonDocumentAsync(
        string url,
        string networkErrorMessage,
        string? notFoundMessage,
        CancellationToken ct)
    {
        Exception? lastException = null;

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new SongsterrApiException(
                        notFoundMessage ?? "Запрошенный ресурс не найден на Songsterr (404).",
                        HttpStatusCode.NotFound);
                }

                if ((int)response.StatusCode >= 500 && attempt < MaxRetries)
                {
                    await DelayBackoffAsync(attempt, ct);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new SongsterrApiException(
                        $"{networkErrorMessage} (HTTP {(int)response.StatusCode}).",
                        response.StatusCode);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            }
            catch (SongsterrApiException)
            {
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (JsonException ex)
            {
                throw new SongsterrApiException(
                    "Songsterr вернул некорректные или неподдерживаемые JSON-данные.",
                    null,
                    ex);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                lastException = ex;
                if (attempt < MaxRetries)
                {
                    await DelayBackoffAsync(attempt, ct);
                }
            }
        }

        throw new SongsterrApiException(
            $"{networkErrorMessage} Проверьте подключение к интернету и повторите попытку.",
            null,
            lastException);
    }

    private static Task DelayBackoffAsync(int attempt, CancellationToken ct)
    {
        var delayMs = 500 * (int)Math.Pow(2, attempt);
        return Task.Delay(delayMs, ct);
    }

    private static List<SongsterrTrackMeta> ParseTracks(JsonElement parent)
    {
        var tracks = new List<SongsterrTrackMeta>();
        if (!parent.TryGetProperty("tracks", out var tracksEl) || tracksEl.ValueKind != JsonValueKind.Array)
        {
            return tracks;
        }

        var idx = 0;
        foreach (var t in tracksEl.EnumerateArray())
        {
            tracks.Add(new SongsterrTrackMeta
            {
                Index = idx++,
                Name = GetString(t, "name"),
                Instrument = GetString(t, "instrument"),
                InstrumentId = GetInt32(t, "instrumentId"),
                Tuning = GetIntArray(t, "tuning"),
                Difficulty = GetInt32(t, "difficulty"),
                IsVocalTrack = GetBool(t, "isVocalTrack"),
                IsEmpty = GetBool(t, "isEmpty")
            });
        }

        return tracks;
    }

    private static SongsterrMeasureData ParseMeasure(JsonElement mEl)
    {
        var signature = GetIntArray(mEl, "signature");
        string? markerText = null;
        if (mEl.TryGetProperty("marker", out var markerEl))
        {
            markerText = markerEl.ValueKind == JsonValueKind.Object
                ? GetString(markerEl, "text")
                : markerEl.ValueKind == JsonValueKind.String ? markerEl.GetString() : null;
        }

        var repeatCount = 0;
        if (mEl.TryGetProperty("repeat", out var repeatEl))
        {
            repeatCount = repeatEl.ValueKind switch
            {
                JsonValueKind.Number when repeatEl.TryGetInt32(out var r) => r,
                JsonValueKind.True => 2,
                _ => 0
            };
        }

        var voices = new List<SongsterrVoiceData>();
        if (mEl.TryGetProperty("voices", out var voicesEl) && voicesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var vEl in voicesEl.EnumerateArray())
            {
                voices.Add(ParseVoice(vEl));
            }
        }

        return new SongsterrMeasureData
        {
            SignatureNumerator = signature.Count >= 2 && signature[0] > 0 ? signature[0] : null,
            SignatureDenominator = signature.Count >= 2 && signature[1] > 0 ? signature[1] : null,
            MarkerText = string.IsNullOrWhiteSpace(markerText) ? null : markerText.Trim(),
            AlternateEndings = GetIntArray(mEl, "alternateEndings"),
            RepeatStart = GetBool(mEl, "repeatStart"),
            RepeatCount = repeatCount,
            DoubleBarline = GetBool(mEl, "doubleBarline"),
            IsRest = GetBool(mEl, "rest"),
            Voices = voices
        };
    }

    private static SongsterrVoiceData ParseVoice(JsonElement vEl)
    {
        var beats = new List<SongsterrBeatData>();
        if (vEl.TryGetProperty("beats", out var beatsEl) && beatsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var bEl in beatsEl.EnumerateArray())
            {
                beats.Add(ParseBeat(bEl));
            }
        }

        return new SongsterrVoiceData { Beats = beats };
    }

    private static SongsterrBeatData ParseBeat(JsonElement bEl)
    {
        var duration = GetIntArray(bEl, "duration");
        string? chordText = null;
        if (bEl.TryGetProperty("chord", out var chordEl))
        {
            chordText = chordEl.ValueKind == JsonValueKind.Object
                ? GetString(chordEl, "text")
                : chordEl.ValueKind == JsonValueKind.String ? chordEl.GetString() : null;
        }

        string? text = null;
        if (bEl.TryGetProperty("text", out var textEl))
        {
            text = textEl.ValueKind == JsonValueKind.Object
                ? GetString(textEl, "text")
                : textEl.ValueKind == JsonValueKind.String ? textEl.GetString() : null;
        }

        string? brushStroke = null;
        if (bEl.TryGetProperty("brushStroke", out var brushEl))
        {
            brushStroke = brushEl.ValueKind switch
            {
                JsonValueKind.String => brushEl.GetString(),
                JsonValueKind.True => "down",
                _ => null
            };
        }

        var notes = new List<SongsterrNoteData>();
        if (bEl.TryGetProperty("notes", out var notesEl) && notesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var nEl in notesEl.EnumerateArray())
            {
                notes.Add(ParseNote(nEl));
            }
        }

        return new SongsterrBeatData
        {
            Type = GetInt32(bEl, "type"),
            DurationNum = duration.Count >= 2 ? duration[0] : 0,
            DurationDen = duration.Count >= 2 ? duration[1] : 0,
            Dots = GetInt32(bEl, "dots"),
            Tuplet = GetInt32(bEl, "tuplet"),
            IsRest = GetBool(bEl, "rest"),
            LetRing = GetBool(bEl, "letRing"),
            PalmMute = GetBool(bEl, "palmMute"),
            ChordText = string.IsNullOrWhiteSpace(chordText) ? null : chordText.Trim(),
            Text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            BrushStroke = brushStroke,
            Notes = notes
        };
    }

    private static SongsterrNoteData ParseNote(JsonElement nEl)
    {
        string? slide = null;
        if (nEl.TryGetProperty("slide", out var slideEl))
        {
            slide = slideEl.ValueKind switch
            {
                JsonValueKind.String => slideEl.GetString(),
                JsonValueKind.True => "shift",
                _ => null
            };
        }

        var accentuated = 0;
        if (nEl.TryGetProperty("accentuated", out var accEl))
        {
            accentuated = accEl.ValueKind switch
            {
                JsonValueKind.Number when accEl.TryGetInt32(out var a) => a,
                JsonValueKind.True => 1,
                _ => 0
            };
        }

        string? harmonic = null;
        if (nEl.TryGetProperty("harmonic", out var harmEl))
        {
            harmonic = harmEl.ValueKind switch
            {
                JsonValueKind.String => harmEl.GetString(),
                JsonValueKind.True => "natural",
                _ => null
            };
        }

        return new SongsterrNoteData
        {
            Vibrato = GetBool(nEl, "vibrato") || GetInt32(nEl, "vibrato") > 0,
            Bend = ReadBend(nEl),
            Fret = GetInt32(nEl, "fret"),
            String = GetInt32(nEl, "string"),
            Tie = GetBool(nEl, "tie"),
            Hp = GetBool(nEl, "hp"),
            Slide = slide,
            Ghost = GetBool(nEl, "ghost"),
            Dead = GetBool(nEl, "dead"),
            PalmMute = GetBool(nEl, "palmMute"),
            Staccato = GetBool(nEl, "staccato"),
            Accentuated = accentuated,
            Harmonic = harmonic,
            HarmonicFret = GetDouble(nEl, "harmonicFret"),
            IsRest = GetBool(nEl, "rest")
        };
    }

    private static IReadOnlyList<(int Offset, int Value)> ReadBend(JsonElement note)
    {
        if (!note.TryGetProperty("bend", out JsonElement bend))
        {
            return [];
        }

        if (bend.ValueKind == JsonValueKind.Object && bend.TryGetProperty("points", out JsonElement points))
        {
            bend = points;
        }

        if (bend.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<(int Offset, int Value)> result = [];
        foreach (JsonElement point in bend.EnumerateArray())
        {
            if (point.ValueKind == JsonValueKind.Object)
            {
                result.Add((GetInt32(point, "position"), GetInt32(point, "value")));
            }
            else if (point.ValueKind == JsonValueKind.Array && point.GetArrayLength() >= 2 &&
                     point[0].ValueKind == JsonValueKind.Number && point[1].ValueKind == JsonValueKind.Number &&
                     point[0].TryGetInt32(out int offset) && point[1].TryGetInt32(out int value))
            {
                result.Add((offset, value));
            }
        }

        return result;
    }

    private static string GetString(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    private static int GetInt32(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var i)
            ? i
            : 0;

    private static long GetInt64(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out var l)
            ? l
            : 0;

    private static double GetDouble(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var d)
            ? d
            : 0;

    private static double? GetNullableDouble(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var d)
            ? d
            : null;

    private static bool GetBool(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.True;

    private static List<int> GetIntArray(JsonElement el, string prop)
    {
        var list = new List<int>();
        if (!el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var i))
            {
                list.Add(i);
            }
        }

        return list;
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}

public sealed class SongsterrTrackData
{
    public string Name { get; init; } = string.Empty;
    public int InstrumentId { get; init; }
    public string Instrument { get; init; } = string.Empty;
    public int Strings { get; init; }
    public int Capo { get; init; }
    public int Frets { get; init; }
    public IReadOnlyList<int> Tuning { get; init; } = [];
    public double? Volume { get; init; }
    public double? Balance { get; init; }
    public IReadOnlyList<SongsterrTempoAutomation> TempoAutomations { get; init; } = [];
    public IReadOnlyList<SongsterrMeasureData> Measures { get; init; } = [];
}

public sealed class SongsterrTempoAutomation
{
    public int Measure { get; init; }
    public double Position { get; init; }
    public double Bpm { get; init; }
}

public sealed class SongsterrMeasureData
{
    public int? SignatureNumerator { get; init; }
    public int? SignatureDenominator { get; init; }
    public string? MarkerText { get; init; }
    public IReadOnlyList<int> AlternateEndings { get; init; } = [];
    public bool RepeatStart { get; init; }
    public int RepeatCount { get; init; }
    public bool DoubleBarline { get; init; }
    public bool IsRest { get; init; }
    public IReadOnlyList<SongsterrVoiceData> Voices { get; init; } = [];
}

public sealed class SongsterrVoiceData
{
    public IReadOnlyList<SongsterrBeatData> Beats { get; init; } = [];
}

public sealed class SongsterrBeatData
{
    public int Type { get; init; }
    public int DurationNum { get; init; }
    public int DurationDen { get; init; }
    public int Dots { get; init; }
    public int Tuplet { get; init; }
    public bool IsRest { get; init; }
    public bool LetRing { get; init; }
    public bool PalmMute { get; init; }
    public string? ChordText { get; init; }
    public string? Text { get; init; }
    public string? BrushStroke { get; init; }
    public IReadOnlyList<SongsterrNoteData> Notes { get; init; } = [];
}

public sealed class SongsterrNoteData
{
    public bool Vibrato { get; init; }
    public IReadOnlyList<(int Offset, int Value)> Bend { get; init; } = [];
    public int Fret { get; init; }
    public int String { get; init; }
    public bool Tie { get; init; }
    public bool Hp { get; init; }
    public string? Slide { get; init; }
    public bool Ghost { get; init; }
    public bool Dead { get; init; }
    public bool PalmMute { get; init; }
    public bool Staccato { get; init; }
    public int Accentuated { get; init; }
    public string? Harmonic { get; init; }
    public double HarmonicFret { get; init; }
    public bool IsRest { get; init; }
}

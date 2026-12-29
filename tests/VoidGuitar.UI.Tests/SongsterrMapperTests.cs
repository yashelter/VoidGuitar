using System.Net;
using System.Text;
using System.Text.Json;
using AlphaTab.Core.EcmaScript;
using AlphaTab.Importer;
using VoidGuitar.Core.Tablature;
using VoidGuitar.UI.Tablature;

namespace VoidGuitar.UI.Tests;

public sealed class SongsterrMapperTests
{
    [Theory]
    [InlineData("455118", true, 455118)]
    [InlineData(" 439171 ", true, 439171)]
    [InlineData("https://www.songsterr.com/a/wsa/metallica-nothing-else-matters-tab-s455118", true, 455118)]
    [InlineData("https://www.songsterr.com/a/wsa/some-song-tab-s439171t3", true, 439171)]
    [InlineData("s455118t7", true, 455118)]
    [InlineData("https://www.songsterr.com/a/wsa/foo-s12345?part=2#t=1", true, 12345)]
    [InlineData("", false, 0)]
    [InlineData("   ", false, 0)]
    [InlineData("not-a-song", false, 0)]
    [InlineData("https://example.com/123", false, 0)]
    [InlineData("-455118", false, 0)]
    public void TryExtractSongId_ParsesSupportedFormats(string input, bool expectedSuccess, long expectedId)
    {
        var service = CreateImportService();

        var ok = service.TryExtractSongId(input, out var songId);

        Assert.Equal(expectedSuccess, ok);
        Assert.Equal(expectedId, songId);
    }

    [Fact]
    public async Task MapAndExportToGp7_RoundTripsThroughAlphaTabParserService()
    {
        var meta = new SongsterrSongMeta
        {
            SongId = 439171,
            RevisionId = 10077139,
            Title = "Void Riff",
            Artist = "Test Band",
            Image = "v0-3-2-sample",
            DefaultTrack = 0,
            Tracks =
            [
                new SongsterrTrackMeta
                {
                    Index = 0,
                    Name = "Lead Guitar",
                    InstrumentId = 25,
                    Instrument = "Acoustic Guitar (steel)",
                    Tuning = [64, 59, 55, 50, 45, 40]
                },
                new SongsterrTrackMeta
                {
                    Index = 1,
                    Name = "Electric Bass",
                    InstrumentId = 33,
                    Instrument = "Electric Bass (finger)",
                    // Intentionally ascending to verify mapper normalizes to high-to-low for AlphaTab
                    Tuning = [28, 33, 38, 43]
                }
            ]
        };

        const string guitarJson = """
        {
          "name": "Lead Guitar",
          "instrumentId": 25,
          "instrument": "Acoustic Guitar (steel)",
          "strings": 6,
          "frets": 24,
          "tuning": [64, 59, 55, 50, 45, 40],
          "volume": 14,
          "balance": 8,
          "automations": {
            "tempo": [
              { "measure": 0, "position": 0, "bpm": 132, "type": 0 },
              { "measure": 1, "position": 0, "bpm": 96, "type": 0 }
            ]
          },
          "measures": [
            {
              "signature": [4, 4],
              "marker": { "text": "Intro" },
              "repeatStart": true,
              "voices": [
                {
                  "beats": [
                    {
                      "type": 4,
                      "duration": [1, 4],
                      "dots": 1,
                      "chord": { "text": "Am" },
                      "text": { "text": "Let ring" },
                      "letRing": true,
                      "brushStroke": "down",
                      "notes": [
                        { "fret": 0, "string": 4, "hp": true, "palmMute": true },
                        { "fret": 2, "string": 3, "accentuated": 1 },
                        { "fret": 1, "string": 1, "harmonic": "natural", "harmonicFret": 12 }
                      ]
                    },
                    {
                      "type": 8,
                      "duration": [1, 8],
                      "tuplet": 3,
                      "palmMute": true,
                      "notes": [
                        { "fret": 2, "string": 4, "tie": true, "slide": "legato" }
                      ]
                    },
                    {
                      "type": 8,
                      "duration": [1, 8],
                      "tuplet": 3,
                      "rest": true,
                      "notes": []
                    },
                    {
                      "type": 8,
                      "duration": [1, 8],
                      "tuplet": 3,
                      "notes": [
                        { "fret": 0, "string": 0, "ghost": true, "staccato": true }
                      ]
                    }
                  ]
                }
              ]
            },
            {
              "signature": [3, 4],
              "marker": { "text": "Verse" },
              "repeat": 2,
              "voices": [
                {
                  "beats": [
                    {
                      "type": 2,
                      "duration": [1, 2],
                      "chord": { "text": "C" },
                      "notes": [
                        { "fret": 3, "string": 4 },
                        { "fret": 2, "string": 3, "dead": true }
                      ]
                    },
                    {
                      "type": 4,
                      "duration": [1, 4],
                      "rest": true,
                      "notes": []
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

        const string bassJson = """
        {
          "volume": 1,
          "balance": 0,
          "name": "Electric Bass",
          "instrumentId": 33,
          "instrument": "Electric Bass (finger)",
          "strings": 4,
          "frets": 20,
          "tuning": [28, 33, 38, 43],
          "measures": [
            {
              "signature": [4, 4],
              "voices": [
                {
                  "beats": [
                    {
                      "type": 1,
                      "duration": [1, 1],
                      "notes": [
                        { "fret": 0, "string": 2 }
                      ]
                    }
                  ]
                }
              ]
            },
            {
              "signature": [3, 4],
              "voices": [
                {
                  "beats": [
                    {
                      "type": 2,
                      "duration": [1, 2],
                      "dots": 1,
                      "notes": [
                        { "fret": 3, "string": 2 }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;

        using var guitarDoc = JsonDocument.Parse(guitarJson);
        using var bassDoc = JsonDocument.Parse(bassJson);

        var guitarData = SongsterrApiClient.ParseTrackData(guitarDoc.RootElement);
        var bassData = SongsterrApiClient.ParseTrackData(bassDoc.RootElement);

        var mapper = new SongsterrToAlphaTabScoreMapper();
        var score = mapper.MapToScore(meta,
        [
            (meta.Tracks[0], guitarData),
            (meta.Tracks[1], bassData)
        ]);

        Assert.Equal(14, score.Tracks[0].PlaybackInfo.Volume);
        Assert.Equal(8, score.Tracks[0].PlaybackInfo.Balance);
        Assert.Equal(15, score.Tracks[1].PlaybackInfo.Volume);
        Assert.True(guitarData.Measures[0].Voices[0].Beats[0].Notes[0].PalmMute);
        Assert.True(score.Tracks[0].Staves[0].Bars[0].Voices[0].Beats[1].Notes[0].IsPalmMute);
        Assert.Equal(8, score.Tracks[1].PlaybackInfo.Balance);
        var gpBytes = mapper.ExportToGpBytes(score);

        Assert.NotEmpty(gpBytes);
        AlphaTab.Model.Score imported = ScoreLoader.LoadScoreFromBytes(new Uint8Array(gpBytes), new AlphaTab.Settings());
        Assert.True(imported.Tracks[0].Staves[0].Bars[0].Voices[0].Beats[0].Notes.Any(note => note.IsPalmMute));

        var parser = new AlphaTabParserService();
        var parsed = await parser.ParseAsync(gpBytes, "test.gp");

        Assert.Equal("Void Riff", parsed.Title);
        Assert.Equal("Test Band", parsed.Artist);
        Assert.Equal(132, parsed.InitialTempoBpm);
        Assert.Equal("4/4", parsed.TimeSignature);
        Assert.Equal(2, parsed.TotalBars);
        Assert.Equal(2, parsed.Tracks.Count);

        Assert.Equal([40, 45, 50, 55, 59, 64], parsed.Tracks[0].TuningMidiNotes);
        Assert.Equal([28, 33, 38, 43], parsed.Tracks[1].TuningMidiNotes);
        Assert.Contains("Am", parsed.DetectedChords);
        Assert.Contains("C", parsed.DetectedChords);
        Assert.Contains(parsed.TempoChanges, t => t.BarIndex == 0 && t.TempoBpm == 132);
        Assert.Contains(parsed.TempoChanges, t => t.BarIndex == 1 && t.TempoBpm == 96);
    }

    [Fact]
    public async Task ImportSongAsync_SkipsEmptyAndVocalTracks_ReturnsValidGpResult()
    {
        const string metaJson = """
        {
          "songId": 455118,
          "revisionId": 999111,
          "title": "Sample Song",
          "artist": "Sample Artist",
          "image": "v0-1-abc",
          "defaultTrack": 1,
          "popularTrack": 1,
          "tracks": [
            { "name": "Vocals", "instrumentId": 52, "instrument": "Voice", "isVocalTrack": true, "isEmpty": false, "tuning": [] },
            { "name": "Rhythm", "instrumentId": 27, "instrument": "Clean Guitar", "isVocalTrack": false, "isEmpty": false, "tuning": [64, 59, 55, 50, 45, 40] },
            { "name": "Empty Track", "instrumentId": 25, "instrument": "Guitar", "isVocalTrack": false, "isEmpty": true, "tuning": [64, 59, 55, 50, 45, 40] }
          ]
        }
        """;

        const string track1Json = """
        {
          "name": "Rhythm",
          "instrumentId": 27,
          "instrument": "Clean Guitar",
          "strings": 6,
          "tuning": [64, 59, 55, 50, 45, 40],
          "automations": { "tempo": [ { "measure": 0, "position": 0, "bpm": 110 } ] },
          "measures": [
            {
              "signature": [4, 4],
              "voices": [
                {
                  "beats": [
                    { "type": 1, "duration": [1, 1], "chord": { "text": "Em" }, "notes": [ { "fret": 0, "string": 5 } ] }
                  ]
                }
              ]
            }
          ]
        }
        """;

        var handler = new StubHttpMessageHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/api/meta/455118", StringComparison.Ordinal))
            {
                return JsonResponse(metaJson);
            }

            if (url.EndsWith("/455118/999111/v0-1-abc/1.json", StringComparison.Ordinal))
            {
                return JsonResponse(track1Json);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var service = CreateImportService(handler);
        var result = await service.ImportSongAsync(455118);

        Assert.Equal(455118, result.SongId);
        Assert.Equal("Sample Song", result.Title);
        Assert.Equal("Sample Artist", result.Artist);
        Assert.Equal("Sample Artist - Sample Song.gp", result.FileName);
        Assert.NotEmpty(result.GpBytes);
        Assert.Single(result.IncludedTracks);
        Assert.Equal("Rhythm", result.IncludedTracks[0].Name);
        Assert.Equal(110, result.Metadata.InitialTempoBpm);
        Assert.Contains("Em", result.Metadata.DetectedChords);
    }

    [Fact]
    public async Task GetSongMetadataAsync_ReturnsFriendlyRussianErrorOn404()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var service = CreateImportService(handler);

        var ex = await Assert.ThrowsAsync<SongsterrApiException>(() => service.GetSongMetadataAsync(99999999));

        Assert.Contains("404", ex.Message);
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
    }

    private static SongsterrImportService CreateImportService(HttpMessageHandler? handler = null)
    {
        var httpClient = handler is null ? new HttpClient() : new HttpClient(handler);
        var apiClient = new SongsterrApiClient(httpClient);
        return new SongsterrImportService(apiClient, new AlphaTabParserService());
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}

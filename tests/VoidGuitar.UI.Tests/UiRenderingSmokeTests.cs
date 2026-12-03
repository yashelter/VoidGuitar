using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Catalogs;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Music;
using VoidGuitar.Core.Training;
using VoidGuitar.Storage;
using VoidGuitar.UI.Components;
using VoidGuitar.UI.Components.Svg;
using VoidGuitar.UI.Layout;
using VoidGuitar.UI.Pages;

namespace VoidGuitar.UI.Tests;

public sealed class UiRenderingSmokeTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"voidguitar-ui-smoke-{Guid.NewGuid():N}.db");

    private BunitContext _ctx = default!;

    public async Task InitializeAsync()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        _ctx.Services.AddVoidGuitarStorage(_dbPath);
        _ctx.Services.AddVoidGuitarUi();
        _ctx.Services.AddSingleton(_ => new SimulatedAudioInputService(new SimulatedAudioInputOptions
        {
            DefaultSampleRate = 48000,
            FrameSize = 1024,
            RealTimePacing = false,
            IdleNoiseAmplitude = 0.0002f
        }));
        _ctx.Services.AddSingleton<IAudioInputService>(sp => sp.GetRequiredService<SimulatedAudioInputService>());
        _ctx.Services.AddSingleton<IAudioOutputService, StubAudioOutputService>();

        await using var scope = _ctx.Services.CreateAsyncScope();
        var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
        await initializer.EnsureInitializedAsync();
    }

    public async Task DisposeAsync()
    {
        await _ctx.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch (IOException)
            {
                // Ignore transient file lock on Windows temp cleanup.
            }
        }
    }

    [Fact]
    public void Shared_Components_And_MainLayout_Render_Valid_Markup()
    {
        var chord = DefaultChordCatalog.FindBySymbol("G") ?? DefaultChordCatalog.All[0];
        var shape = chord.Shapes[0];

        var chordDiagram = _ctx.Render<ChordDiagramSvg>(p => p
            .Add(x => x.Chord, chord)
            .Add(x => x.Shape, shape)
            .Add(x => x.ShowTitle, true));
        Assert.Contains("<svg", chordDiagram.Markup, StringComparison.OrdinalIgnoreCase);

        var fretboard = _ctx.Render<InteractiveFretboardSvg>(p => p
            .Add(x => x.StartFret, 0)
            .Add(x => x.EndFret, 5)
            .Add(x => x.SelectedPosition, new FretboardPosition(1, 3)));
        Assert.Contains("<svg", fretboard.Markup, StringComparison.OrdinalIgnoreCase);

        var staff = _ctx.Render<MusicalStaffSvg>(p => p
            .Add(x => x.SingleNote, new StaffNoteItem(60, RhythmDurationKind.Quarter))
            .Add(x => x.ShowNoteLabels, true));
        Assert.Contains("<svg", staff.Markup, StringComparison.OrdinalIgnoreCase);

        var actionBar = _ctx.Render<PracticeActionBar>();
        Assert.False(string.IsNullOrWhiteSpace(actionBar.Markup));
        Assert.Contains("Пауза", actionBar.Markup, StringComparison.Ordinal);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var charts = _ctx.Render<AnalyticsChartsSvg>(p => p
            .Add(x => x.Charts, new AnalyticsChartsData
            {
                AudioVerifiedTransitionSpeedOverTime = [new ChartSeriesPoint(today, 950, 5)],
                ManualTransitionSpeedOverTime = [new ChartSeriesPoint(today, 1100, 3)],
                AudioVerifiedSuccessRateOverTime = [new ChartSeriesPoint(today, 85, 5)],
                ManualSuccessRateOverTime = [new ChartSeriesPoint(today, 80, 3)],
                WorkingBpmOverTime = [new ChartSeriesPoint(today, 60, 2)],
                DailyPracticeMinutes = [new ChartSeriesPoint(today, 20, 1)],
                NewChordsLearnedOverTime = [new ChartSeriesPoint(today, 2, 1)],
                SkillRadar = new SkillRadarMetrics(70, 80, 65, 60, 75)
            }));
        Assert.Contains("<svg", charts.Markup, StringComparison.OrdinalIgnoreCase);

        var metronome = _ctx.Render<GlobalMetronomeDrawer>();
        Assert.False(string.IsNullOrWhiteSpace(metronome.Markup));

        var tuner = _ctx.Render<TunerModal>();
        Assert.False(string.IsNullOrWhiteSpace(tuner.Markup));

        var layout = _ctx.Render<MainLayout>(p => p
            .Add(x => x.Body, builder => builder.AddContent(0, "Smoke Body")));
        Assert.Contains("VoidGuitar", layout.Markup, StringComparison.Ordinal);
        Assert.Contains("Smoke Body", layout.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void All_Pages_Render_Without_Exceptions()
    {
        RenderPageAndAssertNonEmpty<HomePage>();
        RenderPageAndAssertNonEmpty<ChordsPage>();
        RenderPageAndAssertNonEmpty<TheoryPage>();
        RenderPageAndAssertNonEmpty<TransitionsPage>();
        RenderPageAndAssertNonEmpty<SongsPage>();
        RenderPageAndAssertNonEmpty<ExercisesPage>();
        RenderPageAndAssertNonEmpty<StatsPage>();
        RenderPageAndAssertNonEmpty<SettingsPage>();
        RenderPageAndAssertNonEmpty<PrototypePage>();
    }

    private void RenderPageAndAssertNonEmpty<TPage>() where TPage : Microsoft.AspNetCore.Components.IComponent
    {
        var cut = _ctx.Render<TPage>();
        cut.WaitForAssertion(() =>
        {
            Assert.False(string.IsNullOrWhiteSpace(cut.Markup));
            Assert.DoesNotContain("Unhandled exception", cut.Markup, StringComparison.OrdinalIgnoreCase);
        }, timeout: TimeSpan.FromSeconds(5));
    }

    private sealed class StubAudioOutputService : IAudioOutputService
    {
        public bool IsRunning { get; private set; }
        public int SampleRate { get; private set; } = 48000;
        public long SamplePosition => 0;

        public Task StartAsync(int sampleRate = 48000, CancellationToken cancellationToken = default)
        {
            SampleRate = sampleRate;
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            IsRunning = false;
            return Task.CompletedTask;
        }

        public void SetOutputSource(IAudioOutputSource? source)
        {
        }

        public ValueTask DisposeAsync()
        {
            IsRunning = false;
            return ValueTask.CompletedTask;
        }
    }
}

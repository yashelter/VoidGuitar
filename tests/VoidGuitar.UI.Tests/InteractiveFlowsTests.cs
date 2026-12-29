using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using VoidGuitar.Audio;
using VoidGuitar.Audio.Abstractions;
using VoidGuitar.Core.Entities;
using VoidGuitar.Core.Enums;
using VoidGuitar.Core.Tablature;
using VoidGuitar.Storage;
using VoidGuitar.Storage.Repositories;
using VoidGuitar.UI.Audio;
using VoidGuitar.UI.Components;
using VoidGuitar.UI.Layout;
using VoidGuitar.UI.Pages;
using VoidGuitar.UI.Tablature;

namespace VoidGuitar.UI.Tests;

public sealed class InteractiveFlowsTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"voidguitar-ui-flows-{Guid.NewGuid():N}.db");

    private BunitContext _ctx = default!;

    [Fact]
    public async Task ConcertRunsWithoutHintsAndRequiresConsentForEachTakeAsync()
    {
        ISongRepository songs = _ctx.Services.GetRequiredService<ISongRepository>();
        Song song = await songs.UpsertSongAsync(new Song
        {
            UserId = StorageDefaults.DefaultLocalUserId,
            Title = "Pacific Rim",
            Repertoire = new RepertoireEntry("Pacific Rim", DateTimeOffset.UtcNow, new())
        });
        SimulatedAudioInputService input = _ctx.Services.GetRequiredService<SimulatedAudioInputService>();
        IRenderedComponent<ConcertPage> page = _ctx.Render<ConcertPage>(parameters => parameters.Add(item => item.SongId, song.Id));
        page.WaitForElement(".vg-btn-primary").Click();
        Assert.Empty(page.FindAll("input"));
        Assert.Equal(AudioInputStatus.Stopped, input.Status);
        page.Find(".vg-btn-primary").Click();
        input.SimulateStatus(AudioInputStatus.PermissionDenied);
        page.Find("input").Change(true);
        page.Find(".vg-btn-primary").Click();
        page.WaitForAssertion(() => Assert.Contains("Запись недоступна", page.Find("section").TextContent));
        input.SimulateStatus(AudioInputStatus.Stopped);
        page.Find("input").Change(true);
        page.Find(".vg-btn-primary").Click();
        page.WaitForAssertion(() => Assert.Equal(AudioInputStatus.Running, input.Status));
        input.EnqueueSamples(new float[1024]);
        Assert.True(input.PumpNextFrame());
        page.Find(".vg-btn-primary").Click();
        page.WaitForElement(".vg-btn-row");
        Assert.False(page.Find("input").HasAttribute("checked"));
        page.Find(".vg-btn-row button:last-child").Click();
        page.Find(".vg-btn-danger").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".vg-btn-row")));
    }

    [Fact]
    public async Task RepertoireMigratesLegacyMarkAndRemovesItAfterSaveAsync()
    {
        Guid user = StorageDefaults.DefaultLocalUserId;
        string key = $"voidguitar.repertoire.v1.{user}.Pacific Rim";
        _ctx.JSInterop.Setup<string>("localStorage.getItem", key).SetResult("""{"Completed":4}""");
        IRenderedComponent<RepertoirePanel> panel = _ctx.Render<RepertoirePanel>(parameters => parameters
            .Add(component => component.UserId, user).Add(component => component.Songs, Array.Empty<Song>()));
        panel.WaitForAssertion(() => Assert.Contains("4/7", panel.Find("article").TextContent));
        ISongRepository songs = _ctx.Services.GetRequiredService<ISongRepository>();
        Song saved = Assert.Single(await songs.GetSongsAsync(user), item => item.Repertoire?.Goal == "Pacific Rim");
        Assert.Equal(4, saved.Repertoire!.Progress.Completed);
        Assert.Single(_ctx.JSInterop.Invocations["localStorage.removeItem"]);
    }

    [Fact]
    public void RepertoireQueueFiltersSoloAndDifficulty()
    {
        Song[] library =
        [
            new() { Id = Guid.NewGuid(), Title = "City Ruins fingerstyle", Difficulty = 4 },
            new() { Id = Guid.NewGuid(), Title = "Rhythm Guitar", Difficulty = 2 }
        ];
        IRenderedComponent<RepertoireQueue> panel = _ctx.Render<RepertoireQueue>(parameters => parameters
            .Add(component => component.UserId, StorageDefaults.DefaultLocalUserId)
            .Add(component => component.Songs, library));
        Assert.Equal(2, panel.FindAll("article").Count);
        panel.Find("input[type=checkbox]").Change(true);
        Assert.Contains("City Ruins", Assert.Single(panel.FindAll("article")).TextContent);
        panel.Find("input[type=range]").Change("3");
        Assert.Empty(panel.FindAll("article"));
    }

    [Fact]
    public async Task RepertoireKeepsEachVersionIndependentAsync()
    {
        Guid userId = StorageDefaults.DefaultLocalUserId;
        ISongRepository songs = _ctx.Services.GetRequiredService<ISongRepository>();
        Song lead = await songs.UpsertSongAsync(new Song { UserId = userId, Title = "Pacific Rim (lead)" });
        Song other = await songs.UpsertSongAsync(new Song { UserId = userId, Title = "Pacific Rim (solo)" });
        IReadOnlyList<Song> library = await songs.GetSongsAsync(userId);
        IRenderedComponent<RepertoirePanel> panel = _ctx.Render<RepertoirePanel>(parameters => parameters
            .Add(component => component.UserId, userId).Add(component => component.Songs, library));
        panel.WaitForElement("article select").Change(lead.Id.ToString());
        panel.WaitForElement($"a[href='/songs?songId={lead.Id}']");
        panel.Find("article button").Click();
        panel.WaitForAssertion(() => Assert.Contains("1/7", panel.Find("article").TextContent));
        panel.Find("article select").Change(other.Id.ToString());
        panel.WaitForAssertion(() => Assert.Contains("0/7", panel.Find("article").TextContent));
        panel.Find("article select").Change(lead.Id.ToString());
        panel.WaitForAssertion(() => Assert.Contains("1/7", panel.Find("article").TextContent));
        Assert.Contains("0/7", panel.FindAll("article")[1].TextContent);
    }

    [Fact]
    public void PracticePage_AllModulesAvailableWithoutHistory()
    {
        IRenderedComponent<PracticePage> page = _ctx.Render<PracticePage>();
        Assert.Equal(new[] { "transitions", "chords", "exercises", "theory" },
            page.FindAll(".vg-practice-hub a").Select(link => link.GetAttribute("href")));
    }

    [Fact]
    public void TransitionsPage_BackFromVerificationPreservesPair()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/transitions?from=C&to=G");
        IRenderedComponent<TransitionsPage> page = _ctx.Render<TransitionsPage>();
        page.WaitForElement(".vg-compact-bar .vg-btn-compact").Click();
        page.Find(".vg-dialog .vg-btn-primary").Click();
        Assert.NotEmpty(page.FindAll(".vg-verification-row"));
        page.Find(".vg-dialog .vg-btn-ghost").Click();
        Assert.Equal("C", page.Find(".vg-pair-config-grid select").GetAttribute("value"));
        Assert.Equal("G", page.FindAll(".vg-pair-config-grid select").Last().GetAttribute("value"));
    }

    [Fact]
    public void SongForm_ChangingImportMethodPreservesTitle()
    {
        IRenderedComponent<SongsPage> page = _ctx.Render<SongsPage>();
        page.WaitForElement(".vg-songs-top-actions .vg-btn-primary").Click();
        page.Find(".vg-form-grid input").Change("Этюд");
        page.Find(".vg-song-method button:last-child").Click();
        Assert.False(page.Find(".vg-import-dropzone").HasAttribute("hidden"));
        page.Find(".vg-song-method button:first-child").Click();
        Assert.True(page.Find(".vg-import-dropzone").HasAttribute("hidden"));
        Assert.Equal("Этюд", page.Find(".vg-form-grid input").GetAttribute("value"));
    }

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
    public void ChordsPage_DeepLink_SelectsRequestedChord()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/chords?chordId=Am");

        var cut = _ctx.Render<ChordsPage>();

        cut.WaitForAssertion(() =>
        {
            var hero = cut.Find("h2.vg-hero-token");
            Assert.Equal("Am", hero.TextContent.Trim());
            Assert.Contains("Ля минор", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void TransitionsPage_DeepLink_ActivatesSpecificPairFromTo()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/transitions?from=C&to=G");

        var cut = _ctx.Render<TransitionsPage>();
        Assert.Empty(cut.FindAll(".vg-overlay-backdrop"));
        cut.Find(".vg-compact-bar .vg-btn-compact").Click();

        cut.WaitForAssertion(() =>
        {
            var activeModeTab = cut.Find("button[role='tab'].is-selected");
            Assert.Contains("Пара A / B", activeModeTab.TextContent, StringComparison.Ordinal);

            var selects = cut.FindAll("select.vg-input");
            Assert.True(selects.Count >= 3);
            Assert.Equal("C", selects[0].GetAttribute("value"));
            Assert.Equal(PairDirectionMode.ForwardOnly.ToString(), selects[1].GetAttribute("value"));
            Assert.Equal("G", selects[2].GetAttribute("value"));
        }, timeout: TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SongsPage_QuerySongId_UpdatesSelectedSong()
    {
        var song1 = new Song
        {
            Id = Guid.NewGuid(),
            UserId = StorageDefaults.DefaultLocalUserId,
            Title = "Deep Link Song Alpha",
            Artist = "Artist Alpha",
            Status = SongLearningStatus.Learning,
            ChordSymbols = ["Am", "C"]
        };
        var song2 = new Song
        {
            Id = Guid.NewGuid(),
            UserId = StorageDefaults.DefaultLocalUserId,
            Title = "Deep Link Song Beta",
            Artist = "Artist Beta",
            Status = SongLearningStatus.Learning,
            ChordSymbols = ["G", "D"]
        };

        await using (var scope = _ctx.Services.CreateAsyncScope())
        {
            var songRepo = scope.ServiceProvider.GetRequiredService<ISongRepository>();
            await songRepo.UpsertSongAsync(song1);
            await songRepo.UpsertSongAsync(song2);
        }

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/songs?songId={song1.Id}");

        var cut = _ctx.Render<SongsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Deep Link Song Alpha", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Artist Alpha", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        nav.NavigateTo($"/songs?songId={song2.Id}");

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Deep Link Song Beta", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Artist Beta", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task DeviceSettings_CalibrationAndManualMode_AreAppliedByAudioBridgeAndTuner()
    {
        await using (var scope = _ctx.Services.CreateAsyncScope())
        {
            var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
            await settingsRepo.SaveDeviceSettingsAsync(new DeviceSettings
            {
                UserId = StorageDefaults.DefaultLocalUserId,
                NoiseFloorDb = -42,
                ConfidenceThreshold = 0.85,
                UseHeadphoneMode = true,
                InputMode = AudioSourceMode.ManualOnly
            });
        }

        var bridge = _ctx.Services.GetRequiredService<TrainingAudioSessionBridge>();
        var tuner = _ctx.Services.GetRequiredService<TunerUiController>();

        var manualSession = await bridge.StartSessionAsync(AudioAnalysisMode.ChordVerification);
        Assert.Null(manualSession);
        Assert.True(bridge.IsManualOnlyMode);
        Assert.False(bridge.IsLiveRunning);

        await tuner.StartListeningAsync();
        Assert.False(tuner.IsListening);
        Assert.Contains("Режим без микрофона", tuner.CurrentSnapshot.SourceSummary, StringComparison.Ordinal);

        await using (var scope = _ctx.Services.CreateAsyncScope())
        {
            var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
            await settingsRepo.SaveDeviceSettingsAsync(new DeviceSettings
            {
                UserId = StorageDefaults.DefaultLocalUserId,
                NoiseFloorDb = -42,
                ConfidenceThreshold = 0.85,
                UseHeadphoneMode = true,
                InputMode = AudioSourceMode.Microphone
            });
        }

        var liveSession = await bridge.StartSessionAsync(AudioAnalysisMode.ChordVerification);
        Assert.NotNull(liveSession);
        Assert.False(bridge.IsManualOnlyMode);
        Assert.True(bridge.IsLiveRunning);
        Assert.False(liveSession.BlankingWindow.Enabled);
        await bridge.StopSessionAsync();

        await tuner.StartListeningAsync();
        Assert.True(tuner.IsListening);
        await tuner.StopListeningAsync();
    }

    [Fact]
    public async Task TunerTemporarilyOwnsInputAndReturnsItToTrainingAsync()
    {
        TrainingAudioSessionBridge bridge = _ctx.Services.GetRequiredService<TrainingAudioSessionBridge>();
        TunerUiController tuner = _ctx.Services.GetRequiredService<TunerUiController>();
        LiveAudioAnalysisSession? training = await bridge.StartSessionAsync(AudioAnalysisMode.ChordVerification);
        Assert.True(bridge.IsLiveRunning);
        await tuner.StartListeningAsync();
        Assert.True(tuner.IsListening);
        Assert.False(bridge.IsLiveRunning);
        await tuner.StopListeningAsync();
        Assert.True(bridge.IsLiveRunning);
        Assert.Same(training, await bridge.StartSessionAsync(AudioAnalysisMode.ChordVerification));
        await bridge.StopSessionAsync();
        Assert.False(bridge.IsLiveRunning);
    }

    [Fact]
    public async Task TunerModal_SaveCustomTuning_PersistsAndReloadsInPresets()
    {
        var cut = _ctx.Render<TunerModal>();

        cut.FindAll("button").First(b => b.TextContent.Contains("+ Свой строй", StringComparison.Ordinal)).Click();

        var input = cut.Find("input[placeholder*='Drop C']");
        input.Change("Drop C Custom");

        cut.FindAll("button").First(b => b.TextContent.Contains("Сохранить строй", StringComparison.Ordinal)).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Drop C Custom", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        await using var scope = _ctx.Services.CreateAsyncScope();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        var saved = await settingsRepo.GetCustomTuningsAsync(StorageDefaults.DefaultLocalUserId);
        Assert.Contains(saved, t => string.Equals(t.Name, "Drop C Custom", StringComparison.Ordinal));

        var reloadedTuner = new TunerUiController(_ctx.Services);
        await reloadedTuner.LoadCustomTuningsAsync();
        Assert.Contains(reloadedTuner.Presets, p => p.IsCustom && string.Equals(p.ShortLabel, "Drop C Custom", StringComparison.Ordinal));
    }

    [Fact]
    public void TunerModal_AutoAndManualModes_HeadstockPegLockAndTunedCheckmarksWork()
    {
        var controller = _ctx.Services.GetRequiredService<TunerUiController>();

        // 1. Default is Auto string-matching mode (not Chromatic, no locked string)
        Assert.False(controller.IsChromaticMode);
        Assert.Null(controller.LockedStringNumber);

        var cut = _ctx.Render<TunerModal>();
        Assert.Contains("Сыграйте любую струну", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Настроено 0/6", cut.Markup, StringComparison.Ordinal);

        // 2. Auto mode matches closest string: 110 Hz -> 5A, detuned 76 Hz (-139c) -> 6E
        controller.RunSimulatedTestTone(stringNumber: 5, centsOffset: 0f);
        Assert.Equal(5, controller.CurrentSnapshot.TargetStringNumber);
        Assert.True(controller.CurrentSnapshot.IsInTune);
        Assert.Contains(5, controller.TunedStrings);

        // 76 Hz is ~ -139 cents from E2 (82.41 Hz) -> still matches 6E
        var simInput = _ctx.Services.GetRequiredService<SimulatedAudioInputService>();
        var synth = new GuitarSignalSynthesizer();
        var detuned6E = synth.SynthesizeNote(76.0, 0.2, 0.85, new GuitarSynthOptions { SampleRate = 48000 });
        var pitch76 = new YinPitchDetector().Detect(detuned6E.AsSpan(1200, 4096), 48000);
        Assert.True(pitch76.HasPitch);
        var reading76 = new GuitarTunerEngine(GuitarTunerTuning.Standard).ProcessPitch(pitch76);
        Assert.Equal(6, reading76.TargetStringNumber);

        // 3. Click headstock peg 6E -> switches to Manual mode locked to string 6
        var peg6 = cut.Find("button.vg-tuner-peg[data-string='6']");
        peg6.Click();

        Assert.False(controller.IsChromaticMode);
        Assert.Equal(6, controller.LockedStringNumber);

        // Playing 110 Hz (5A) while locked to 6E keeps target on 6E
        controller.RunSimulatedTestTone(stringNumber: 5, centsOffset: 0f);
        Assert.Equal(6, controller.CurrentSnapshot.TargetStringNumber);

        // 4. Open "Детали / Тест" and run "Тест 0 ¢" on locked 6E -> marks 6E tuned (✓)
        cut.FindAll("button").First(b => b.TextContent.Contains("Детали / Тест", StringComparison.Ordinal)).Click();
        cut.FindAll("button").First(b => b.TextContent.Contains("Тест 0", StringComparison.Ordinal)).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains(6, controller.TunedStrings);
            Assert.Contains("Настроено 2/6", cut.Markup, StringComparison.Ordinal);
            var updatedPeg6 = cut.Find("button.vg-tuner-peg[data-string='6']");
            Assert.Contains("is-tuned", updatedPeg6.ClassName, StringComparison.Ordinal);
            Assert.NotNull(updatedPeg6.QuerySelector(".vg-tuner-peg-check svg"));
        }, timeout: TimeSpan.FromSeconds(5));

        // 5. Reset tuned checkmarks
        cut.FindAll("button").First(b => b.TextContent.Contains("Сбросить", StringComparison.Ordinal)).Click();
        Assert.Empty(controller.TunedStrings);
        Assert.Contains("Настроено 0/6", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransitionsPage_ManualConfirmation_PersistsAttemptInPracticeRepository()
    {
        var cut = _ctx.Render<TransitionsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Сыграл чисто", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        var confirmButton = cut.Find("button.vg-manual-ok");
        confirmButton.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Успешно: 1 / 1", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        await using var scope = _ctx.Services.CreateAsyncScope();
        var practiceRepo = scope.ServiceProvider.GetRequiredService<IPracticeRepository>();
        var attempts = await practiceRepo.GetAttemptsAsync(StorageDefaults.DefaultLocalUserId);
        Assert.NotEmpty(attempts);
        Assert.Contains(attempts, a => a.ModuleType == PracticeModuleType.Transitions && a.Outcome == AttemptOutcome.Correct);
    }

    [Fact]
    public async Task SettingsPage_ExportJsonBackup_InvokesDownloadBase64FileInterop()
    {
        var moduleInterop = _ctx.JSInterop.SetupModule("./_content/VoidGuitar.UI/js/voidguitar-ui.js");
        moduleInterop.SetupVoid("downloadBase64File", _ => true).SetVoidResult();

        var cut = _ctx.Render<SettingsPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Сформировать JSON-бэкап", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        var exportBtn = cut.FindAll("button")
            .First(b => b.TextContent.Contains("Сформировать JSON-бэкап", StringComparison.Ordinal));
        await exportBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("JSON готов", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Резервная копия JSON сформирована.", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        var invocation = moduleInterop.VerifyInvoke("downloadBase64File");
        Assert.Equal(3, invocation.Arguments.Count);
        Assert.EndsWith(".json", invocation.Arguments[0]?.ToString(), StringComparison.Ordinal);
        Assert.Equal("application/json", invocation.Arguments[1]?.ToString());
        Assert.False(string.IsNullOrWhiteSpace(invocation.Arguments[2]?.ToString()));
    }

    [Fact]
    public async Task SettingsPage_AsioTab_SelectsAsioDeviceFromManualOnlyAndOpensControlPanel()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"voidguitar-ui-asio-{Guid.NewGuid():N}.db");
        try
        {
            await using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;

            var stubInput = new StubAsioAudioInputService();
            var stubAsioControl = new StubAsioControlService();

            ctx.Services.AddVoidGuitarStorage(dbPath);
            ctx.Services.AddVoidGuitarUi();
            ctx.Services.AddSingleton<IAudioInputService>(stubInput);
            ctx.Services.AddSingleton<IAsioControlService>(stubAsioControl);
            ctx.Services.AddSingleton<IAudioOutputService, StubAudioOutputService>();

            await using (var scope = ctx.Services.CreateAsyncScope())
            {
                var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
                await initializer.EnsureInitializedAsync();

                var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
                await settingsRepo.SaveDeviceSettingsAsync(new DeviceSettings
                {
                    UserId = StorageDefaults.DefaultLocalUserId,
                    InputMode = AudioSourceMode.ManualOnly,
                    PreferredInputDeviceId = "asio::Focusrite USB ASIO::ch::0"
                });
            }

            var cut = ctx.Render<SettingsPage>();

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("ASIO драйвер и вход электрогитары", cut.Markup, StringComparison.Ordinal);
                Assert.Contains("ASIO: Focusrite USB ASIO — Вход 1 (Гитарный)", cut.Markup, StringComparison.Ordinal);
            }, timeout: TimeSpan.FromSeconds(5));

            var asioTabBtn = cut.FindAll("button")
                .First(b => b.TextContent.Contains("ASIO (Аудиоинтерфейс)", StringComparison.Ordinal));
            await asioTabBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            Assert.Contains("asio::Focusrite USB ASIO::ch::0", stubInput.SelectedDeviceIds);

            await using (var scope = ctx.Services.CreateAsyncScope())
            {
                var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
                var saved = await settingsRepo.GetDeviceSettingsAsync(StorageDefaults.DefaultLocalUserId);
                Assert.Equal(AudioSourceMode.AudioInterface, saved.InputMode);
                Assert.Equal("asio::Focusrite USB ASIO::ch::0", saved.PreferredInputDeviceId);
            }

            var controlPanelBtn = cut.FindAll("button")
                .First(b => b.TextContent.Contains("Открыть панель драйвера ASIO", StringComparison.Ordinal));
            await controlPanelBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            Assert.Equal("asio::Focusrite USB ASIO::ch::0", stubAsioControl.LastShownTarget);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(dbPath))
            {
                try
                {
                    File.Delete(dbPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    [Fact]
    public void MainLayout_ShowsFourDestinationsAndGlobalTuner()
    {
        IRenderedComponent<MainLayout> layout = _ctx.Render<MainLayout>(parameters => parameters
            .Add(p => p.Body, builder => { builder.OpenComponent<HomePage>(0); builder.CloseComponent(); }));
        Assert.Contains("VoidGuitar", layout.Find("header.vg-topbar").TextContent, StringComparison.Ordinal);
        Assert.Equal(new[] { "", "practice", "songs", "stats" },
            layout.FindAll(".vg-bottom-nav a").Select(link => link.GetAttribute("href")));
        layout.WaitForElement(".vg-day");
        layout.Find("button.vg-tool-btn-tuner").Click();
        layout.WaitForElement(".vg-tuner-headstock-svg");
    }

    [Fact]
    public void HomePage_PreviewsDurationBeforeSaving()
    {
        IRenderedComponent<HomePage> page = _ctx.Render<HomePage>();
        string original = page.WaitForElement(".vg-day b").TextContent;
        page.Find(".vg-compact-bar .vg-btn-ghost").Click();
        page.Find(".vg-mins-input").Change("17");
        page.Find(".vg-workout-shell .vg-btn-primary").Click();
        Assert.Contains("17 мин", page.Find("h3").TextContent);
        page.Find(".vg-compact-bar .vg-btn").Click();
        page.FindAll(".vg-workout-shell > .vg-btn").Last().Click();
        Assert.Equal(original, page.Find(".vg-day b").TextContent);
        page.Find(".vg-compact-bar .vg-btn-ghost").Click();
        page.Find(".vg-mins-input").Change("17");
        page.Find(".vg-workout-shell .vg-btn-primary").Click();
        page.Find(".vg-workout-shell .vg-btn-primary").Click();
        Assert.Equal("17 мин", page.Find(".vg-day b").TextContent);
    }

    [Fact]
    public async Task TheoryPage_Roadmap_ShowsNineLessons_OpensLessonSlidesAndGoesToCheck()
    {
        var cut = _ctx.Render<TheoryPage>();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal("Уроки", cut.Find(".vg-theory-topbar [role=tab]").TextContent.Trim());
            Assert.Contains("Тренажёр по темам", cut.Markup, StringComparison.Ordinal);
            Assert.Equal(9, cut.FindAll(".vg-roadmap-item").Count);
            Assert.Contains("Урок 1", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Урок 9", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Начать урок", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        await cut.Find(".vg-roadmap-item .vg-roadmap-cta")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Слайд 1 из", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Потрогай и послушай", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("← К карте уроков", cut.Markup, StringComparison.Ordinal);
            Assert.NotEmpty(cut.FindAll("[data-slide=next]"));
        }, timeout: TimeSpan.FromSeconds(5));

        while (cut.FindAll("[data-slide=next]").Count != 0)
        {
            await cut.Find("[data-slide=next]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        }

        Assert.Contains("Перейти к проверке урока →", cut.Markup, StringComparison.Ordinal);
        await cut.Find(".vg-theory-cta-btn")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Покрыто", cut.Markup, StringComparison.Ordinal);
            Assert.NotEmpty(cut.FindAll(".vg-theory-question-card"));
        }, timeout: TimeSpan.FromSeconds(5));

        await cut.Find(".vg-back-to-map")
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(9, cut.FindAll(".vg-roadmap-item").Count);
        }, timeout: TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TheoryPage_TopicsTab_MultiTopicSelectionStartsDrillWithoutLectures()
    {
        var cut = _ctx.Render<TheoryPage>();
        var click = new Microsoft.AspNetCore.Components.Web.MouseEventArgs();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".vg-roadmap-item")), timeout: TimeSpan.FromSeconds(5));

        await cut.FindAll("button.vg-tab-compact")
            .First(b => b.TextContent.Contains("Тренажёр по темам", StringComparison.Ordinal))
            .ClickAsync(click);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(9, cut.FindAll(".vg-topic-card").Count);
            Assert.Contains("Выбрать все", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Начать отработку", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));

        await cut.FindAll(".vg-topic-card")[0].ClickAsync(click);
        await cut.FindAll(".vg-topic-card")[1].ClickAsync(click);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(2, cut.FindAll(".vg-topic-card.is-selected").Count);
        }, timeout: TimeSpan.FromSeconds(5));

        await cut.Find(".vg-theory-cta-btn").ClickAsync(click);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Верно: 0 / 0", cut.Markup, StringComparison.Ordinal);
            Assert.Contains("Выбрать темы", cut.Markup, StringComparison.Ordinal);
            Assert.NotEmpty(cut.FindAll(".vg-theory-question-card"));
            Assert.DoesNotContain("Слайд 1 из", cut.Markup, StringComparison.Ordinal);
        }, timeout: TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SongsPage_SongsterrTab_SearchAndImportSavesOfflineGpSongAsync(bool desktop)
    {
        string directory = Directory.CreateTempSubdirectory("vg-import-").FullName;
        string dbPath = Path.Combine(directory, "test.db");
        try
        {
            await using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;

            ctx.Services.AddVoidGuitarStorage(dbPath);
            ctx.Services.AddVoidGuitarUi();
            ctx.Services.AddSingleton<IAudioInputService>(_ => new SimulatedAudioInputService(new SimulatedAudioInputOptions
            {
                DefaultSampleRate = 48000,
                FrameSize = 1024,
                RealTimePacing = false,
                IdleNoiseAmplitude = 0.0002f
            }));
            ctx.Services.AddSingleton<IAudioOutputService, StubAudioOutputService>();
            ctx.Services.AddSingleton<ISongsterrImportService, StubSongsterrImportService>();
            ctx.Services.AddSingleton(new LocalTablatureStore(directory));
            if (desktop)
            {
                ctx.JSInterop.SetupModule("./_content/VoidGuitar.UI/js/library-previews.js")
                    .Setup<Dictionary<string, DesktopPlayerPreview>>("readPreviews", _ => true)
                    .SetResult(new());
                ctx.JSInterop.SetupModule("./_content/VoidGuitar.UI/js/player-desktop.js").Mode = JSRuntimeMode.Loose;
            }

            await using (var scope = ctx.Services.CreateAsyncScope())
            {
                var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
                await initializer.EnsureInitializedAsync();
            }

            IRenderedComponent<SongsPage> cut = ctx.Render<SongsPage>(parameters =>
                parameters.AddCascadingValue("IsDesktopWeb", desktop));

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Songsterr", cut.Markup, StringComparison.Ordinal);
            }, timeout: TimeSpan.FromSeconds(5));

            var songsterrTabBtn = cut.FindAll("button[role='tab']")
                .First(b => b.TextContent.Contains("Songsterr", StringComparison.Ordinal));
            await songsterrTabBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            var searchInput = cut.Find(desktop ? ".vs-search input" : "input[placeholder*='songsterr.com']");
            searchInput.Input("Test Songsterr Riff");

            var searchBtn = cut.FindAll("button")
                .First(b => b.TextContent.Trim() == "Найти");
            await searchBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("Test Songsterr Riff", cut.Markup, StringComparison.Ordinal);
                Assert.Contains("Test Artist", cut.Markup, StringComparison.Ordinal);
            }, timeout: TimeSpan.FromSeconds(5));

            await cut.Find(desktop ? "button.vs-result" : "button.vg-song-card-select").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            string importLabel = desktop ? "В библиотеку" : "Импортировать офлайн (.gp)";
            cut.WaitForAssertion(() =>
            {
                Assert.Contains(importLabel, cut.Markup, StringComparison.Ordinal);
            }, timeout: TimeSpan.FromSeconds(5));

            var importBtn = cut.FindAll("button")
                .First(b => b.TextContent.Contains(importLabel, StringComparison.Ordinal));
            await importBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            cut.WaitForAssertion(() =>
            {
                Assert.Contains("импортирована с Songsterr (.gp)", cut.Markup, StringComparison.Ordinal);
            }, timeout: TimeSpan.FromSeconds(5));

            await using var verifyScope = ctx.Services.CreateAsyncScope();
            var songRepo = verifyScope.ServiceProvider.GetRequiredService<ISongRepository>();
            var songs = await songRepo.GetSongsAsync(StorageDefaults.DefaultLocalUserId);
            var imported = Assert.Single(songs, s => s.Title == "Test Songsterr Riff");
            var songFile = Assert.Single(imported.Files);
            Assert.Equal(".gp", songFile.FileExtension);
            Assert.True(songFile.FileSizeBytes > 0);
            Assert.True(File.Exists(songFile.StoragePath));
            if (desktop)
            {
                await cut.FindAll("button[role='tab']").First(b => b.TextContent.Contains("Songsterr", StringComparison.Ordinal))
                    .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                await cut.FindAll("button").First(b => b.TextContent.Contains(importLabel, StringComparison.Ordinal))
                    .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                Song reloaded = Assert.Single(await songRepo.GetSongsAsync(StorageDefaults.DefaultLocalUserId));
                Assert.Equal(2, reloaded.Files.Count);
                Assert.Contains(reloaded.Files, file => file.Id == songFile.Id);
                Assert.All(reloaded.Files, file => Assert.True(File.Exists(file.StoragePath)));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class StubSongsterrImportService : ISongsterrImportService
    {
        private static readonly SongsterrTrackMeta GuitarTrack = new()
        {
            Index = 0,
            Name = "Lead Guitar",
            Instrument = "Electric Guitar (clean)",
            InstrumentId = 27,
            Tuning = [64, 59, 55, 50, 45, 40],
            Difficulty = 2
        };

        private static readonly SongsterrSongMeta Meta = new()
        {
            SongId = 12345,
            RevisionId = 1,
            Title = "Test Songsterr Riff",
            Artist = "Test Artist",
            DefaultTrack = 0,
            PopularTrack = 0,
            Tracks = [GuitarTrack]
        };

        public bool TryExtractSongId(string inputUrlOrId, out long songId)
        {
            songId = 0;
            return false;
        }

        public Task<IReadOnlyList<SongsterrSearchItem>> SearchAsync(string query, CancellationToken ct = default)
        {
            IReadOnlyList<SongsterrSearchItem> results =
            [
                new SongsterrSearchItem
                {
                    SongId = Meta.SongId,
                    Title = Meta.Title,
                    Artist = Meta.Artist,
                    HasChords = true,
                    HasPlayer = true,
                    DefaultTrack = 0,
                    PopularTrack = 0,
                    Tracks = [GuitarTrack]
                }
            ];
            return Task.FromResult(results);
        }

        public Task<SongsterrSongMeta> GetSongMetadataAsync(long songId, CancellationToken ct = default) =>
            Task.FromResult(Meta);

        public Task<SongsterrImportResult> ImportSongAsync(
            long songId,
            IReadOnlyList<int>? selectedTrackIndices = null,
            CancellationToken ct = default)
        {
            var trackData = new SongsterrTrackData
            {
                Name = GuitarTrack.Name,
                Instrument = GuitarTrack.Instrument,
                InstrumentId = GuitarTrack.InstrumentId,
                Strings = 6,
                Frets = 24,
                Tuning = GuitarTrack.Tuning,
                TempoAutomations = [new SongsterrTempoAutomation { Measure = 0, Position = 0, Bpm = 120 }],
                Measures =
                [
                    new SongsterrMeasureData
                    {
                        SignatureNumerator = 4,
                        SignatureDenominator = 4,
                        Voices =
                        [
                            new SongsterrVoiceData
                            {
                                Beats =
                                [
                                    new SongsterrBeatData
                                    {
                                        Type = 1,
                                        DurationNum = 1,
                                        DurationDen = 1,
                                        ChordText = "Am",
                                        Notes = [new SongsterrNoteData { String = 4, Fret = 0 }]
                                    }
                                ]
                            }
                        ]
                    }
                ]
            };

            var mapper = new SongsterrToAlphaTabScoreMapper();
            var score = mapper.MapToScore(Meta, [(GuitarTrack, trackData)]);
            var gpBytes = mapper.ExportToGpBytes(score);

            return Task.FromResult(new SongsterrImportResult
            {
                SongId = Meta.SongId,
                Title = Meta.Title,
                Artist = Meta.Artist,
                SourceUrl = Meta.SourceUrl,
                GpBytes = gpBytes,
                FileName = "test-songsterr-riff.gp",
                Metadata = new TablatureMetadata
                {
                    Title = Meta.Title,
                    Artist = Meta.Artist,
                    InitialTempoBpm = 120,
                    TimeSignatureNumerator = 4,
                    TimeSignatureDenominator = 4,
                    TotalBars = 1,
                    PrimaryTuningMidiNotes = [.. GuitarTrack.Tuning],
                    DetectedChords = ["Am"],
                    Tracks = [new TablatureTrackInfo { Index = 0, Name = GuitarTrack.Name, StringCount = 6, TuningMidiNotes = [.. GuitarTrack.Tuning] }]
                },
                IncludedTracks = [GuitarTrack]
            });
        }
    }

    private sealed class StubAsioAudioInputService : IAudioInputService
    {
        private static readonly IReadOnlyList<AudioDeviceInfo> Devices =
        [
            new("wasapi::default", "Built-in Mic", AudioDeviceKind.Microphone, 48000, 1, true),
            new("asio::Focusrite USB ASIO::ch::0", "ASIO: Focusrite USB ASIO — Вход 1 (Гитарный)", AudioDeviceKind.Asio, 48000, 1, false),
            new("asio::Focusrite USB ASIO::mix", "ASIO: Focusrite USB ASIO — Моно микс", AudioDeviceKind.Asio, 48000, 2, false)
        ];

        public List<string> SelectedDeviceIds { get; } = [];
        public AudioDeviceInfo? SelectedDevice { get; private set; } = Devices[0];
        public AudioInputStatus Status { get; private set; } = AudioInputStatus.Stopped;
        public SignalLevelMetrics CurrentLevel => new(-60f, -55f, false);
        public int SampleRate => 48000;

        public event Action<AudioFrame>? AudioFrameReceived;
        public event Action<AudioInputStatus>? StatusChanged;

        public Task<IReadOnlyList<AudioDeviceInfo>> GetInputDevicesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Devices);

        public Task<bool> SelectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            SelectedDeviceIds.Add(deviceId);
            SelectedDevice = Devices.FirstOrDefault(d => d.Id == deviceId) ?? SelectedDevice;
            return Task.FromResult(true);
        }

        public Task StartAsync(int preferredSampleRate = 48000, CancellationToken cancellationToken = default)
        {
            Status = AudioInputStatus.Running;
            StatusChanged?.Invoke(Status);
            _ = AudioFrameReceived;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Status = AudioInputStatus.Stopped;
            StatusChanged?.Invoke(Status);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubAsioControlService : IAsioControlService
    {
        public bool IsAsioSupported => true;
        public string? LastShownTarget { get; private set; }

        public IReadOnlyList<string> GetDriverNames() => ["Focusrite USB ASIO"];

        public Task<bool> ShowControlPanelAsync(string? driverNameOrDeviceId = null, CancellationToken cancellationToken = default)
        {
            LastShownTarget = driverNameOrDeviceId;
            return Task.FromResult(true);
        }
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

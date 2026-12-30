import * as at from '../lib/alphatab/alphaTab.min.mjs';
import { buildSettings } from './alphatab-interop.js';
import { percent, bpm, practiceSpeed, locate, rangeFor, hasNotes, playableRange, resumeTick } from './player-tempo.mjs';
import { createPlayerLearning } from './player-learning.js';
import { createPlayerSound } from './player-sound.js';

if (!document.querySelector('link[href$="/player-desktop.css"]')) {
    const css = document.createElement('link');
    css.rel = 'stylesheet';
    css.href = new URL('./player-desktop.css', import.meta.url);
    document.head.append(css);
}

const PLAY_ICON = '<svg width="14" height="14" viewBox="0 0 16 16" fill="currentColor" aria-hidden="true"><path d="M3.5 2.5v11l9.5-5.5L3.5 2.5z"/></svg>';
const PAUSE_ICON = '<svg width="14" height="14" viewBox="0 0 16 16" fill="currentColor" aria-hidden="true"><rect x="3" y="2.5" width="3.8" height="11" rx="1"/><rect x="9.2" y="2.5" width="3.8" height="11" rx="1"/></svg>';
const setPlayButton = (btn, isPlaying) => {
    btn.innerHTML = (isPlaying ? PAUSE_ICON : PLAY_ICON) + '<span>' + (isPlaying ? 'Пауза' : 'Играть') + '</span>';
};

const paths = {
 learn:'M12 6Q7 3 2 5v14q5-2 10 1 5-3 10-1V5q-5-2-10 1v14',
 x:'M5 5l14 14M19 5L5 19',
 mix:'M5 3v6m0 4v8M12 3v11m0 4v3M19 3v3m0 4v11M2 9h6m1 6h6m1-8h6',
 target:'M21 12a9 9 0 1 1-9-9m4 9a4 4 0 1 1-4-4m0 4 9-9m-4 0v4h4',
 full:'M3 9V3h6m6 0h6v6m0 6v6h-6m-6 0H3v-6',
 prev:'M5 5v14M19 5 9 12l10 7Z',next:'M19 5v14M5 5l10 7-10 7Z',
 loop:'M3 12V9q0-3 3-3h14m-4-4 4 4-4 4m5 2v3q0 3-3 3H4m4-4-4 4 4 4',
 metro:'M4 20 9 4h5l5 16ZM11 16l9-11M8 16h7',
 volume:'M3 9h4l5-4v14l-5-4H3ZM16 8q4 4 0 8m3-11q6 7 0 14',
 silent:'M3 9h4l5-4v14l-5-4H3ZM16 9l6 6m0-6-6 6',
}
function icon(name,size=18){
 return '<svg width="'+size+'" height="'+size+'" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="'+paths[name]+'"/></svg>'
}

const markup = `
<header>
    <select data-id="track" aria-label="Партия"></select>
    <button data-id="tuning" title="Строй и каподастр"></button>
    <div class="vp-zoom">
        <button data-id="minus" title="Уменьшить">−</button>
        <select data-id="zoom" aria-label="Масштаб">${[60,75,90,100,110,125,150,175,200].map(n => `<option value="${n}">${n}%</option>`).join('')}</select>
        <button data-id="plus" title="Увеличить">+</button>
    </div>
    <span class="vp-space"></span>
    <button data-id="tools" title="Практика">${icon('target')}<span>Практика</span></button>
    <button data-id="learn" title="Разучивание" aria-label="Разучивание">${icon('learn')}<span>Разучивание</span></button>
    <button data-id="mix" title="Дорожка и микшер">${icon('mix')}<span>Дорожка</span></button>
    <button data-id="full" title="На весь экран" aria-label="На весь экран">${icon('full')}</button>
</header>
<div class="vp-body">
    <div data-id="scroll" class="vp-paper"><div data-id="score"></div></div>
    <aside data-id="practice" class="vp-tools" hidden>
        <h3>Практика</h3>
        <button data-id="count">Отсчёт перед стартом</button>
        <button data-id="auto">Автоускорение</button>
        <label>Цель <input data-id="target" type="number" min="25" max="150">%</label>
        <button data-id="clean">Чисто · 0/3</button>
        <button data-id="hard">Сложно</button>
        <small>Три чистых повтора дают +5 уд/мин. «Сложно» снижает темп на 5 уд/мин.</small>
        <small>Выделите такты мышью для повтора. Пробел — пауза, ← и → — по тактам.</small>
    </aside>
    <aside data-id="mixPanel" hidden>
        <h3>Дорожка</h3>
        <div class="vp-options">
            <button data-pane="sound">Звук</button>
            <button data-pane="strings">Строй</button>
            <button data-pane="view">Вид</button>
        </div>
        <div data-id="sound"></div>
        <div data-id="strings" hidden></div>
        <div data-id="view" class="vp-tools" hidden>
            <button data-id="rhythm">Длительности</button>
            <button data-id="follow">Автопрокрутка</button>
        </div>
    </aside>
    <aside data-id="learnPanel" hidden></aside>
</div>
<footer>
    <span data-id="bar"></span>
    <span class="vp-bank">
        <span data-id="status" role="status">Загрузка…</span>
        <a data-id="credit" href="https://www.alphatab.net/" target="_blank" rel="noopener noreferrer"
           title="Табулатуры и воспроизведение — alphaTab">♪ alphaTab.net</a>
    </span>
    <button data-id="unmute" hidden>Включить звук партии</button>
    <button data-id="skip" hidden>Пропустить паузу</button>
    <button data-id="hints" hidden>Показать табы</button>
</footer>
<section class="vp-transport">
    <input data-id="seek" type="range" min="0" max="1" value="0" aria-label="Позиция в треке">
    <div class="vp-playback">
        <button data-id="back" title="Предыдущий такт (←)">${icon('prev')}</button>
        <button data-id="play" disabled title="Пробел">${PLAY_ICON}<span>Играть</span></button>
        <button data-id="next" title="Следующий такт (→)">${icon('next')}</button>
        <span data-id="time"></span>
    </div>
    <div class="vp-repeat">
        <button data-id="loop" aria-label="Повтор" title="Включить повтор">${icon('loop')}</button>
        <button data-id="bounds" title="Изменить границы повтора" disabled>
            <span data-id="loopInfo">Такты</span>
            <svg width="14" height="14" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 6l5 5 5-5" fill="none" stroke="currentColor" stroke-width="1.7"/></svg>
        </button>
        <button data-id="practiceRhythm" hidden title="Тренировать ритм выделенных тактов">Ритм ↗</button>
    </div>
    <form data-id="rangeEditor" popover="auto" aria-label="Границы повтора">
        <strong>Повтор по тактам</strong>
        <p>Выделите фрагмент мышью на табах или укажите номера тактов.</p>
        <div>
            <label>Первый такт<input data-id="start" type="number" min="1" required></label>
            <label>Последний такт<input data-id="end" type="number" min="1" required></label>
        </div>
        <div>
            <button type="button" data-id="cancelRange">Отмена</button>
            <button type="submit">Повторять</button>
        </div>
    </form>
    <div class="vp-metro">
        <button data-id="click" title="Метроном" aria-label="Метроном">${icon('metro')}</button>
        <button data-id="metroMenu" title="Настройки метронома" aria-label="Настройки метронома">
            <svg width="12" height="12" viewBox="0 0 16 16" aria-hidden="true"><path d="M3 6l5 5 5-5" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>
        </button>
    </div>
    <div data-id="metroPopover" popover="auto" aria-label="Настройки метронома">
        <div class="vp-metro-head">
            <strong>Метроном</strong>
            <span data-id="metroVolText">80%</span>
        </div>
        <label class="vp-metro-vol">
            <span>Громкость</span>
            <input data-id="metroVol" type="range" min="0" max="150" step="5" value="80" aria-label="Громкость метронома">
        </label>
        <div class="vp-metro-sounds" role="radiogroup" aria-label="Звук метронома">
            <button type="button" data-metro-sound="wood">Дерево</button>
            <button type="button" data-metro-sound="click">Клик</button>
            <button type="button" data-metro-sound="stick">Палочки</button>
            <button type="button" data-metro-sound="soft">Мягкий</button>
            <button type="button" data-metro-sound="sf2">Классика</button>
        </div>
    </div>
    <div class="vp-speed">
        <div><strong>Скорость</strong>
            <label><input data-id="speed" type="number" min="25" max="150" aria-label="Скорость в процентах">%</label>
            <button data-id="bpm" title="Ввести темп"></button>
            <input data-id="tempo" type="number" step="any" hidden aria-label="Темп в ударах в минуту">
        </div>
        <input data-id="slider" type="range" min="25" max="150" aria-label="Скорость" title="Двойной щелчок — вернуть 100%">
        <div class="vp-presets">${[25,50,75,100,125,150].map(n => `<button style="left:${(n-25)*.8}%" data-speed="${n}" title="${n}%">${n}</button>`).join('')}</div>
    </div>
    <div class="vp-volume"><button data-id="mute" title="Общий звук">${icon('volume')}</button>
        <input data-id="volume" type="range" value="100" aria-label="Общая громкость">
    </div>
</section>`;

export async function mount(host, storageKey, stream, url, sections, songsterrImport) {
    try {
        const bytes = stream ? await stream.arrayBuffer() : await (await fetch(url)).arrayBuffer();
        if (host.isConnected) setup(host, storageKey, new Uint8Array(bytes), sections, songsterrImport);
    } catch (error) {
        console.error('Player initialization failed', error);
        host.textContent = 'Не удалось открыть партитуру. Проверьте файл и откройте его заново.';
    }
}

function setup(host, storageKey, bytes, sections, songsterrImport) {
    host.innerHTML = markup;
    const ui = Object.fromEntries([...host.querySelectorAll('[data-id]')].map(el => [el.dataset.id, el]));
    const key = 'vg:player:' + storageKey;
    const state = { speed:100, track:0, loop:false, start:1, end:4, tick:0, zoom:110, target:100,
        volume:100, follow:true, rhythm:true, metroVolume:80, metroSound:'wood' };
    try { Object.assign(state, JSON.parse(localStorage.getItem(key))); }
    catch { ui.status.textContent = 'Не удалось прочитать настройки.'; }

    const settings = buildSettings(ui.score, { scrollElement: ui.scroll, scale:state.zoom / 100, staveProfile:'Tab' });
    const scrollMode = settings.player.scrollMode || at.ScrollMode.Continuous;
    function applyView() {
        settings.notation.rhythmMode = state.rhythm ? at.TabRhythmMode.ShowWithBeams : at.TabRhythmMode.Hidden;
        settings.player.scrollMode = state.follow ? scrollMode : at.ScrollMode.Off;
    }
    applyView();
    for (const name of ['ScoreTitle','ScoreArtist','ScoreSubTitle','ScoreAlbum','ScoreMusic','ScoreWords',
        'ScoreWordsAndMusic','ScoreCopyright','GuitarTuning','TrackNames','ChordDiagrams']) {
        settings.notation.elements.set(at.NotationElement[name], false);
    }
    settings.display.padding = [24,22,24,44];
    // The final SVG clips rhythm stems before the outer page padding starts.
    settings.display.lastSystemPaddingBottom = 30;
    settings.display.creditInPlayer = ui.credit.isConnected;
    Object.assign(settings.display.resources, {
        staffLineColor:new at.model.Color(83,91,104),
        barSeparatorColor:new at.model.Color(108,118,131),
        barNumberColor:new at.model.Color(155,177,170),
        mainGlyphColor:new at.model.Color(232,237,245),
        secondaryGlyphColor:new at.model.Color(165,176,194)
    });
    settings.player.soundFont = null;
    settings.player.enableSeekToClick = false;
    settings.player.resetPlaybackRangeOnClick = false;
    settings.player.enablePlaybackRangeSelection = false;
    settings.player.scrollOffsetY = -40;
    const api = new at.AlphaTabApi(ui.score, settings);
    let restored = false, playing = false, tempo = 120, clean = 0, savedAt = 0;
    let dragStart = null, dragEnd = null, isDragging = false;
    const bars = () => api.tickCache?.masterBars || [];
    const total = () => api.score.masterBars.length;
    const pressed = (button, on) => button.setAttribute('aria-pressed', !!on);
    let activeSections = [];
    const save = () => {
        if (!restored) return;
        const index = state.bar - 1;
        state.phrase = activeSections.find(section => section.occurrences.some(range =>
            range.startBar <= index && index <= range.endBar))?.name;
        savedAt = Date.now();
        state.updated = new Date(savedAt).toISOString();
        try { localStorage.setItem(key, JSON.stringify(state)); }
        catch { ui.status.textContent = 'Браузер не разрешил сохранить занятие.'; }
    };

    const learning = createPlayerLearning(api, ui.learnPanel, {
        onStructureChanged: sections => { activeSections = sections; save(); },
        storageKey, onLoop: (a,b,kind) => {
            setLoop(true, a+1, b+1, true);
            ui.score.style.visibility = kind === 'memory' ? 'hidden' : '';
            ui.hints.hidden = kind !== 'memory';
        }
    });
    const sound = createPlayerSound(api, {
        host:ui.sound, tuningHost:ui.strings, storageKey, songsterrImport,
        onBankStatus: info => ui.status.textContent = info.message,
        onMixChanged: updateSound,
        onTrackChanged: index => select(index)
    });

    const audible = index => sound.audibleTracks().some(track => hasNotes(track, index));
    function updateSound() {
        ui.unmute.hidden = sound.audibleTracks().length > 0;
        ui.skip.hidden = !ui.unmute.hidden || audible(state.bar - 1);
        if (state.loop && ui.unmute.hidden && restored && api.playbackRange &&
            !playableRange(bars(), api.playbackRange, audible)) setLoop(true, state.start, state.end);
    }
    ui.unmute.onclick = () => {
        sound.playWithoutTrack(state.track, false);
        sound.setTrackMix(state.track, { mute:false, volume:1, solo:api.score.tracks.length > 1 });
        sound.refresh(state.track);
    };
    ui.skip.onclick = () => {
        api.tickPosition = resumeTick(bars(), api.tickPosition, api.playbackRange, audible);
    };

    function select(index) {
        const track = api.score.tracks[index] || api.score.tracks[0];
        ui.track.value = state.track = track.index;
        ui.track.title = ui.track.selectedOptions[0]?.textContent || 'Партия';
        if (api.tracks?.[0] !== track || api.tracks.length !== 1) api.renderTracks([track]);
        sound.refresh(track.index);
        learning.refresh(track.index, undefined, sections);
        activeSections = learning.getStructure();
        const staff = track.staves[0];
        const names = ['C','C♯','D','E♭','E','F','F♯','G','A♭','A','B♭','B'];
        ui.tuning.textContent = track.isPercussion ? 'Ударные' :
            (staff.tuning || []).slice().reverse().map(n => names[n%12]).join(' ') +
            (staff.capo ? ' · капо ' + staff.capo : '');
        save();
    }

    function showTempo() {
        const label = bpm(tempo, state.speed).toLocaleString('ru') + ' уд/мин';
        if (ui.bpm.textContent !== label) ui.bpm.textContent = label;
    }

    function speed(value) {
        state.speed = Math.min(150, Math.max(25, Number(value) || 100));
        ui.slider.value = ui.speed.value = percent(state.speed);
        api.playbackSpeed = state.speed / 100;
        for (const button of host.querySelectorAll('[data-speed]')) pressed(button, +button.dataset.speed === percent(state.speed));
        showTempo();
        resetClean();
        save();
    }

    function beatForTick(tick, preferEnd = false) {
        const track = api.score?.tracks?.[state.track] || api.score?.tracks?.[0];
        if (!track || !bars().length) return null;
        const barEntry = locate(bars(), tick);
        if (!barEntry) return null;
        const barIndex = barEntry.masterBar.index;
        const barStart = barEntry.start;
        let best = null;
        for (const staff of track.staves || []) {
            const bar = staff.bars?.[barIndex];
            if (!bar) continue;
            for (const voice of bar.voices || []) {
                for (const beat of voice.beats || []) {
                    const start = barStart + (beat.playbackStart || 0);
                    const end = start + Math.max(1, beat.playbackDuration || 1) - 1;
                    if (preferEnd) {
                        if (!best || (start <= tick && start >= best.start) || (best.start > tick && start < best.start)) {
                            best = { beat, start, end };
                        }
                    } else if (!best || Math.abs(start - tick) < Math.abs(best.start - tick)) {
                        best = { beat, start, end };
                    }
                }
            }
        }
        return best?.beat || null;
    }

    function syncLoopCaps() {
        const container = ui.score.querySelector('.at-cursors');
        if (!container) return;
        let startCap = container.querySelector('.vp-loop-cap.is-start');
        let endCap = container.querySelector('.vp-loop-cap.is-end');
        const rects = [...container.querySelectorAll('.at-selection > div')]
            .filter(el => el.style.display !== 'none' && el.getBoundingClientRect().width > 0);
        if (!rects.length) {
            if (startCap) startCap.hidden = true;
            if (endCap) endCap.hidden = true;
            return;
        }
        if (!startCap) {
            startCap = document.createElement('div');
            startCap.className = 'vp-loop-cap is-start';
            startCap.dataset.label = 'А';
            container.append(startCap);
        }
        if (!endCap) {
            endCap = document.createElement('div');
            endCap.className = 'vp-loop-cap is-end';
            endCap.dataset.label = 'Б';
            container.append(endCap);
        }
        const hostRect = container.getBoundingClientRect();
        const firstRect = rects[0].getBoundingClientRect();
        const lastRect = rects[rects.length - 1].getBoundingClientRect();
        startCap.hidden = false;
        startCap.style.left = Math.round(firstRect.left - hostRect.left) + 'px';
        startCap.style.top = Math.round(firstRect.top - hostRect.top) + 'px';
        startCap.style.height = Math.round(firstRect.height) + 'px';
        endCap.hidden = false;
        endCap.style.left = Math.round(lastRect.right - hostRect.left - 3) + 'px';
        endCap.style.top = Math.round(lastRect.top - hostRect.top) + 'px';
        endCap.style.height = Math.round(lastRect.height) + 'px';
    }

    function highlightRange(range) {
        if (!api.highlightPlaybackRange) return;
        if (!range) {
            api.clearPlaybackRangeHighlight?.();
            syncLoopCaps();
            return;
        }
        const firstBeat = beatForTick(range.startTick, false);
        const lastBeat = beatForTick(range.endTick, true);
        if (firstBeat && lastBeat) {
            api.highlightPlaybackRange(firstBeat, lastBeat);
            requestAnimationFrame(syncLoopCaps);
        }
    }

    function updateLoopInfo(first, last, fragment) {
        ui.loopInfo.textContent = first !== last ? `Такты ${first}–${last}`
            : fragment ? `Часть такта ${first}` : `Такт ${first}`;
    }

    function setLoop(enabled, first, last, jump = false, customRange = null) {
        if (!bars().length) return;
        ui.start.value = state.start = Math.max(1, Math.min(first || 1, total()));
        ui.end.value = state.end = Math.max(state.start, Math.min(last || state.start, total()));
        let range = enabled ? (customRange || rangeFor(bars(), state.start-1, state.end-1)) : null;
        if (range && sound.audibleTracks().length && !playableRange(bars(), range, audible)) {
            ui.status.textContent = 'В выделенных тактах нет ударов. Повтор выключен.';
            range = null;
        }
        api.isLooping = state.loop = !!range;
        api.playbackRange = range;
        if (range) {
            state.range = customRange ? { startTick: range.startTick, endTick: range.endTick } : null;
            highlightRange(range);
        } else {
            state.range = null;
            api.clearPlaybackRangeHighlight?.();
            syncLoopCaps();
        }
        updateLoopInfo(state.start, state.end, state.range);
        const rhythm = host.closest('.vp-frame')?.querySelector('.vl-rhythm');
        ui.practiceRhythm.hidden = !rhythm || !state.loop;
        if (rhythm) rhythm.title = state.loop
            ? 'Тренировать ритм · такты ' + state.start + '–' + state.end
            : 'Тренировать ритм текущего такта';
        ui.bounds.disabled = false;
        ui.loop.title = state.loop ? 'Выключить повтор' : 'Включить повтор';
        pressed(ui.loop, state.loop);
        if (range && jump) api.tickPosition = range.startTick;
        resetClean();
        save();
    }

    function beatTickInfo(beat) {
        if (!beat?.voice?.bar) return null;
        const barIndex = beat.voice.bar.index;
        const masterBar = api.score?.masterBars?.[barIndex];
        if (!masterBar) return null;
        const barStart = api.tickCache.getMasterBarStart(masterBar);
        const startTick = barStart + (beat.playbackStart || 0);
        const duration = Math.max(1, beat.playbackDuration || 480);
        return { beat, bar: barIndex + 1, startTick, endTick: startTick + duration - 1 };
    }

    function seekToTick(tick) {
        if (!bars().length) return;
        const maxTick = bars().at(-1)?.end - 1 || 0;
        tick = Math.max(0, Math.min(maxTick, tick));
        if (state.loop && api.playbackRange && (tick < api.playbackRange.startTick || tick > api.playbackRange.endTick)) {
            setLoop(false, state.start, state.end);
        }
        api.tickPosition = tick;
    }

    function seek(bar) {
        if (!bars().length) return;
        bar = Math.max(1, Math.min(total(), bar));
        seekToTick(api.tickCache.getMasterBarStart(api.score.masterBars[bar-1]));
    }

    async function toggle() {
        if (ui.play.disabled) return;
        if (playing) api.pause();
        else {
            try {
                const context = api.player?.output?.context;
                if (context && context.state !== 'running') await context.resume();
                if (api.play() === false) ui.status.textContent = 'Звук ещё загружается. Нажмите «Играть» снова.';
            } catch (error) {
                console.error('Audio start failed', error);
                ui.status.textContent = 'Браузер не запустил звук. Проверьте разрешение на звук для сайта.';
            }
        }
    }

    api.error.on(error => {
        console.error('AlphaTab playback failed', error);
        ui.status.textContent = 'Ошибка партитуры или звука. Проверьте файл и выбранный банк.';
    });
    api.scoreLoaded.on(score => {
        tempo = score.tempo || tempo;
        ui.start.max = ui.end.max = total();
        for (const track of score.tracks) ui.track.add(new Option(track.name || 'Партия ' + (track.index+1), track.index));
        select(state.track);
        sound.loadBank().then(() => {
            bankReady = true;
            if (api.isReadyForPlayback) restore();
        });
    });
    let bankReady = false;
    function masterVolume(value) {
        state.volume = Number(value);
        ui.volume.value = state.volume;
        if (state.volume) state.lastVolume = state.volume;
        api.masterVolume = state.volume / 100;
        ui.mute.innerHTML = icon(state.volume ? 'volume' : 'silent');
        save();
    }
    ui.volume.oninput = () => masterVolume(ui.volume.value);
    ui.mute.onclick = () => masterVolume(state.volume ? 0 : state.lastVolume || 100);
    ui.seek.oninput = () => seekToTick(+ui.seek.value);
    function clock(ms) {
        const seconds = Math.max(0, Math.floor(ms / 1000));
        return Math.floor(seconds/60) + ':' + String(seconds%60).padStart(2,'0');
    }
    function restore() {
        if (!bankReady || !bars().length || restored) return;
        const tick = state.tick;
        ui.seek.max = bars().at(-1).end - 1;
        masterVolume(state.volume);
        learning.refresh(state.track, undefined, sections);
        activeSections = learning.getStructure();
        speed(state.speed);
        setLoop(state.loop, state.start, state.end, false, state.range || null);
        restored = true;
        api.tickPosition = resumeTick(bars(), tick, api.playbackRange, audible);
        updateSound();
        ui.play.disabled = false;
    }
    api.postRenderFinished?.on(() => {
        if (state.loop && api.playbackRange) highlightRange(api.playbackRange);
        else syncLoopCaps();
    });
    api.playerReady.on(restore);
    api.playerStateChanged.on(event => {
        playing = event.state === 1;
        setPlayButton(ui.play, playing);
        if (!playing) save();
    });
    api.playerPositionChanged.on(event => {
        if (!restored) return;
        // The last output buffer can report a tick past B before the synth wraps.
        if (playing && state.loop && api.playbackRange && event.currentTick > api.playbackRange.endTick) return;
        state.tick = event.currentTick;
        if (!ui.seek.matches(':active')) ui.seek.value = state.tick;
        const time = clock(event.currentTime) + ' / ' + clock(event.endTime);
        if (ui.time.textContent !== time) ui.time.textContent = time;
        const bar = locate(bars(), event.currentTick);
        if (bar) {
            if (state.bar !== bar.masterBar.index + 1) {
                state.bar = bar.masterBar.index + 1;
                ui.skip.hidden = !ui.unmute.hidden || audible(state.bar - 1);
            }
            ui.bar.textContent = 'Такт ' + state.bar + ' / ' + total();
        }
        tempo = event.originalTempo || tempo;
        showTempo();
        learning.update(event.currentTick);
        if (!playing || Date.now() - savedAt > 1000) save();
    });
    api.beatMouseDown.on(beat => {
        const info = beatTickInfo(beat);
        if (!info) return;
        dragStart = info;
        dragEnd = info;
        isDragging = false;
    });
    api.beatMouseMove.on(beat => {
        if (!dragStart) return;
        const info = beatTickInfo(beat);
        if (!info) return;
        if (!isDragging && (info.startTick !== dragStart.startTick || info.bar !== dragStart.bar)) {
            isDragging = true;
        }
        if (isDragging) {
            dragEnd = info;
            const startInfo = dragStart.startTick <= dragEnd.startTick ? dragStart : dragEnd;
            const endInfo = dragStart.startTick <= dragEnd.startTick ? dragEnd : dragStart;
            const a = Math.min(dragStart.bar, dragEnd.bar);
            const b = Math.max(dragStart.bar, dragEnd.bar);
            api.highlightPlaybackRange?.(startInfo.beat, endInfo.beat);
            requestAnimationFrame(syncLoopCaps);
            updateLoopInfo(a, b, a === b);
        }
    });
    function finishDrag(beat) {
        if (!dragStart) return;
        const info = beatTickInfo(beat) || dragEnd || dragStart;
        if (isDragging) {
            const a = Math.min(dragStart.bar, info.bar);
            const b = Math.max(dragStart.bar, info.bar);
            if (a === b) {
                const startTick = Math.min(dragStart.startTick, info.startTick);
                const endTick = Math.max(dragStart.endTick, info.endTick);
                setLoop(true, a, b, true, { startTick, endTick });
            } else {
                setLoop(true, a, b, true);
            }
        } else {
            seekToTick(info.startTick);
        }
        dragStart = null;
        dragEnd = null;
        isDragging = false;
    }
    api.beatMouseUp.on(beat => finishDrag(beat));
    const onWindowMouseUp = () => { if (dragStart) finishDrag(null); };
    window.addEventListener('mouseup', onWindowMouseUp);

    ui.play.onclick = toggle;
    ui.hints.onclick = () => {
        ui.score.style.visibility = '';
        ui.hints.hidden = true;
    };
    ui.back.onclick = () => seek((state.bar || 1)-1);
    ui.next.onclick = () => seek((state.bar || 1)+1);
    ui.track.onchange = () => select(+ui.track.value);
    ui.slider.oninput = () => speed(ui.slider.value);
    ui.slider.ondblclick = () => speed(100);
    ui.speed.onchange = () => speed(ui.speed.value ? percent(ui.speed.value) : state.speed);
    ui.bpm.onclick = () => {
        ui.tempo.value = bpm(tempo, state.speed);
        ui.tempo.hidden = false;
        ui.bpm.hidden = true;
        ui.tempo.focus();
        ui.tempo.select();
    };
    ui.tempo.onblur = () => {
        if (ui.tempo.valueAsNumber > 0 && ui.tempo.valueAsNumber !== bpm(tempo, state.speed)) {
            speed(ui.tempo.valueAsNumber * 100 / tempo);
        }
        ui.tempo.hidden = true;
        ui.bpm.hidden = false;
    };
    ui.speed.onkeydown = ui.tempo.onkeydown = event => {
        if (event.key === 'Escape') event.target.value = '';
        if (event.key === 'Escape' || event.key === 'Enter') event.target.blur();
    };
    for (const button of host.querySelectorAll('[data-speed]')) button.onclick = () => speed(button.dataset.speed);
    ui.loop.onclick = () => setLoop(!state.loop, state.start, state.end, true);
    ui.practiceRhythm.onclick = () => host.closest('.vp-frame')?.querySelector('.vl-rhythm')?.click();
    ui.bounds.popoverTargetElement = ui.rangeEditor;
    ui.rangeEditor.onbeforetoggle = event => {
        if (event.newState === 'open') {
            ui.start.value = state.start;
            ui.end.value = state.end;
            ui.end.min = state.start;
        }
    };
    ui.start.oninput = () => ui.end.min = ui.start.value || 1;
    ui.cancelRange.onclick = () => ui.rangeEditor.hidePopover();
    ui.rangeEditor.onsubmit = event => {
        event.preventDefault();
        setLoop(true, +ui.start.value, +ui.end.value, true);
        ui.rangeEditor.hidePopover();
    };

    const METRO_SOUNDS = new Set(['wood', 'click', 'stick', 'soft', 'sf2']);
    if (!METRO_SOUNDS.has(state.metroSound)) state.metroSound = 'wood';
    state.metroVolume = Math.max(0, Math.min(150, Number.isFinite(+state.metroVolume) ? +state.metroVolume : 80));

    let previewCtx = null;
    let noiseBuffer = null;
    function getMetroContext() {
        const outCtx = api.player?.output?.context;
        if (outCtx && outCtx.state !== 'closed') return outCtx;
        const AudioCtx = window.AudioContext || window.webkitAudioContext;
        if (!AudioCtx) return null;
        if (!previewCtx || previewCtx.state === 'closed') previewCtx = new AudioCtx();
        return previewCtx;
    }

    function ensureNoiseBuffer(ctx) {
        if (noiseBuffer && noiseBuffer.sampleRate === ctx.sampleRate) return noiseBuffer;
        const len = Math.floor(ctx.sampleRate * 0.05);
        noiseBuffer = ctx.createBuffer(1, len, ctx.sampleRate);
        const data = noiseBuffer.getChannelData(0);
        let seed = 0x517cc1b7;
        for (let i = 0; i < len; i++) {
            seed = (seed * 1664525 + 1013904223) >>> 0;
            data[i] = (seed / 0x80000000) - 1;
        }
        return noiseBuffer;
    }

    function playMetroTick(soundId, accent = false, preview = false) {
        const vol = (state.metroVolume / 100) * (preview ? 1 : (state.volume / 100));
        if (vol <= 0.001) return;
        const ctx = getMetroContext();
        if (!ctx) return;
        if (ctx.state === 'suspended') ctx.resume().catch(() => {});

        const now = ctx.currentTime + 0.001;
        const gainAmt = Math.min(1.6, vol * (accent ? 0.95 : 0.65));

        if (soundId === 'soft') {
            const osc = ctx.createOscillator();
            const osc2 = ctx.createOscillator();
            const g = ctx.createGain();
            const f = accent ? 1046.5 : 783.99;
            osc.type = 'sine';
            osc.frequency.setValueAtTime(f, now);
            osc2.type = 'sine';
            osc2.frequency.setValueAtTime(f * 2, now);
            const g2 = ctx.createGain();
            g2.gain.setValueAtTime(0.18, now);
            g.gain.setValueAtTime(0.0001, now);
            g.gain.linearRampToValueAtTime(gainAmt * 0.55, now + 0.004);
            g.gain.exponentialRampToValueAtTime(0.0008, now + 0.075);
            osc.connect(g);
            osc2.connect(g2);
            g2.connect(g);
            g.connect(ctx.destination);
            osc.start(now);
            osc2.start(now);
            osc.stop(now + 0.08);
            osc2.stop(now + 0.08);
            return;
        }

        if (soundId === 'stick') {
            const src = ctx.createBufferSource();
            src.buffer = ensureNoiseBuffer(ctx);
            const bp = ctx.createBiquadFilter();
            bp.type = 'bandpass';
            bp.frequency.setValueAtTime(accent ? 2650 : 2100, now);
            bp.Q.setValueAtTime(3.2, now);
            const g = ctx.createGain();
            g.gain.setValueAtTime(gainAmt * 0.95, now);
            g.gain.exponentialRampToValueAtTime(0.001, now + 0.032);
            src.connect(bp);
            bp.connect(g);
            g.connect(ctx.destination);
            src.start(now);
            src.stop(now + 0.036);

            const body = ctx.createOscillator();
            const bg = ctx.createGain();
            body.type = 'triangle';
            body.frequency.setValueAtTime(accent ? 640 : 490, now);
            body.frequency.exponentialRampToValueAtTime(220, now + 0.022);
            bg.gain.setValueAtTime(gainAmt * 0.42, now);
            bg.gain.exponentialRampToValueAtTime(0.001, now + 0.026);
            body.connect(bg);
            bg.connect(ctx.destination);
            body.start(now);
            body.stop(now + 0.03);
            return;
        }

        if (soundId === 'click') {
            const osc = ctx.createOscillator();
            const g = ctx.createGain();
            osc.type = 'triangle';
            osc.frequency.setValueAtTime(accent ? 1760 : 1240, now);
            osc.frequency.exponentialRampToValueAtTime(accent ? 620 : 440, now + 0.022);
            g.gain.setValueAtTime(gainAmt * 0.72, now);
            g.gain.exponentialRampToValueAtTime(0.001, now + 0.028);
            osc.connect(g);
            g.connect(ctx.destination);
            osc.start(now);
            osc.stop(now + 0.032);
            return;
        }

        // Default 'wood' (warm studio woodblock)
        const baseF = accent ? 932.33 : 739.99;
        const osc1 = ctx.createOscillator();
        const osc2 = ctx.createOscillator();
        const g = ctx.createGain();
        const g2 = ctx.createGain();
        osc1.type = 'sine';
        osc1.frequency.setValueAtTime(baseF * 1.12, now);
        osc1.frequency.exponentialRampToValueAtTime(baseF, now + 0.012);
        osc2.type = 'sine';
        osc2.frequency.setValueAtTime(baseF * 1.56, now);
        g2.gain.setValueAtTime(0.32, now);
        g2.gain.exponentialRampToValueAtTime(0.01, now + 0.022);
        g.gain.setValueAtTime(0.0001, now);
        g.gain.linearRampToValueAtTime(gainAmt * 0.75, now + 0.002);
        g.gain.exponentialRampToValueAtTime(0.001, now + 0.048);
        osc1.connect(g);
        osc2.connect(g2);
        g2.connect(g);
        g.connect(ctx.destination);
        osc1.start(now);
        osc2.start(now);
        osc1.stop(now + 0.052);
        osc2.stop(now + 0.052);
    }

    api.midiEventsPlayedFilter = [at.midi.MidiEventType.AlphaTabMetronome];
    api.midiEventsPlayed?.on(e => {
        if (!state.click || state.metroSound === 'sf2') return;
        for (const ev of e.events || []) {
            if (ev.isMetronome || ev.type === at.midi.MidiEventType.AlphaTabMetronome) {
                playMetroTick(state.metroSound, ev.metronomeNumerator === 0, false);
            }
        }
    });

    function resetClean() {
        clean = 0;
        ui.clean.textContent = 'Чисто · 0/3';
    }
    function updateClick() {
        pressed(ui.click, state.click);
        pressed(ui.count, state.count);
        ui.metroVol.value = state.metroVolume;
        ui.metroVolText.textContent = Math.round(state.metroVolume) + '%';
        for (const btn of ui.metroPopover.querySelectorAll('[data-metro-sound]')) {
            pressed(btn, btn.dataset.metroSound === state.metroSound);
        }
        const normVol = state.metroVolume / 100;
        const useSf2Click = state.metroSound === 'sf2';
        api.metronomeVolume = (state.click && useSf2Click) ? normVol : 0;
        api.countInVolume = state.count ? Math.max(0.15, normVol) : 0;
        sound.setClickActive(Boolean((state.click && useSf2Click) || state.count));
        save();
    }
    function practice() {
        pressed(ui.auto, state.auto);
        ui.target.value = state.target;
        ui.target.disabled = ui.clean.disabled = ui.hard.disabled = !state.auto;
        resetClean();
        save();
    }
    for (const id of ['click','count']) ui[id].onclick = () => {
        state[id] = !state[id];
        updateClick();
    };
    ui.metroMenu.popoverTargetElement = ui.metroPopover;
    ui.metroPopover.onbeforetoggle = event => {
        if (event.newState === 'open' && !CSS.supports('position-anchor', '--metro')) {
            const rect = ui.click.parentElement.getBoundingClientRect();
            const width = 248;
            const left = Math.max(8, Math.min(window.innerWidth - width - 8, rect.left + rect.width / 2 - width / 2));
            ui.metroPopover.style.inset = 'auto';
            ui.metroPopover.style.left = Math.round(left) + 'px';
            ui.metroPopover.style.top = Math.max(8, Math.round(rect.top - 156)) + 'px';
        }
    };
    ui.metroVol.oninput = () => {
        state.metroVolume = Math.max(0, Math.min(150, +ui.metroVol.value || 0));
        updateClick();
    };
    for (const btn of ui.metroPopover.querySelectorAll('[data-metro-sound]')) {
        btn.onclick = () => {
            state.metroSound = btn.dataset.metroSound;
            updateClick();
            playMetroTick(state.metroSound === 'sf2' ? 'click' : state.metroSound, true, true);
        };
    }
    ui.auto.onclick = () => {
        state.auto = !state.auto;
        practice();
    };
    ui.target.onchange = () => { state.target = percent(ui.target.value); practice(); };
    ui.clean.onclick = () => {
        if (++clean === 3) speed(practiceSpeed(tempo, state.speed, 5, state.target));
        else ui.clean.textContent = 'Чисто · ' + clean + '/3';
    };
    ui.hard.onclick = () => speed(practiceSpeed(tempo, state.speed, -5, state.target));
    const tabs = ui.mixPanel.querySelectorAll('[data-pane]');
    for (const tab of tabs) tab.onclick = () => {
        for (const other of tabs) {
            pressed(other, other === tab);
            ui[other.dataset.pane].hidden = other !== tab;
        }
        ui.mixPanel.scrollTop = 0;
    };
    tabs[0].click();
    ui.tuning.onclick = () => {
        if (ui.mixPanel.hidden) ui.mix.click();
        tabs[1].click();
        ui.strings.querySelector('select')?.focus();
    };
    const panels = { mix:ui.mixPanel, learn:ui.learnPanel, tools:ui.practice };
    for (const [name, panel] of Object.entries(panels)) {
        ui[name].onclick = () => {
            const open = panel.hidden;
            if (!open || name !== 'learn') learning.stopWait();
            for (const [id, other] of Object.entries(panels)) {
                other.hidden = !open || other !== panel;
                pressed(ui[id], !other.hidden);
            }
            if (!ui.learnPanel.hidden) learning.update(state.tick);
        };
        const close = document.createElement('button');
        close.className = 'vp-close';
        close.title = 'Закрыть панель';
        close.innerHTML = icon('x');
        close.onclick = () => ui[name].click();
        panel.before(close);
    }
    for (const id of ['rhythm','follow']) {
        pressed(ui[id],state[id]);
        ui[id].onclick = () => {
            state[id] = !state[id];
            pressed(ui[id],state[id]);
            applyView();
            api.updateSettings();
            api.render();
            save();
        };
    }
    for (const [button, step] of [[ui.minus,-1],[ui.plus,1]]) {
        button.onclick = () => {
            const index = ui.zoom.selectedIndex + step;
            if (!ui.zoom.options[index]) return;
            ui.zoom.selectedIndex = index;
            ui.zoom.onchange();
        };
    }
    ui.zoom.value = state.zoom;
    ui.zoom.onchange = () => {
        state.zoom = +ui.zoom.value;
        api.settings.display.scale = state.zoom / 100;
        api.updateSettings();
        api.render();
        save();
    };
    const frame = host.closest('.vp-frame');
    const menu = frame?.querySelector('#vp-versions');
    if (menu) {
        menu.onclick = event => { if (event.target.closest('button,a')) menu.hidePopover(); };
        menu.onchange = () => menu.hidePopover();
    }
    ui.full.onclick = async () => {
        if (document.fullscreenElement) await document.exitFullscreen();
        else await (host.closest('.vg-playing') || host).requestFullscreen();
    };
    function keyboard(event) {
        if (document.querySelector('dialog[open],.vg-overlay-backdrop,:popover-open')) return;
        if (event.altKey || event.ctrlKey || event.metaKey || event.target.closest('input,textarea,select,[contenteditable=true]')) return;
        if (event.code === 'Space') toggle();
        else if (event.key === 'ArrowLeft') ui.back.click();
        else if (event.key === 'ArrowRight') ui.next.click();
        else return;
        event.preventDefault();
    }
    document.addEventListener('keydown', keyboard);
    window.addEventListener('pagehide', save);
    const observer = new MutationObserver(() => {
        if (host.isConnected) return;
        observer.disconnect();
        save();
        document.removeEventListener('keydown', keyboard);
        window.removeEventListener('pagehide', save);
        window.removeEventListener('mouseup', onWindowMouseUp);
        learning.dispose();
        sound.dispose();
        if (previewCtx && previewCtx.state !== 'closed') previewCtx.close().catch(() => {});
        api.destroy();
    });
    observer.observe(document.body, { childList:true, subtree:true });
    updateClick();
    practice();
    api.load(bytes);
}

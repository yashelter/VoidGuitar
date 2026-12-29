import * as alphaTab from '../lib/alphatab/alphaTab.min.mjs';
import { locate, percent, rangeFor } from './player-tempo.mjs';

const players = new Map();
let nextInstanceId = 1;

function resolveOutputMode(preferScriptProcessor) {
    if (preferScriptProcessor) {
        return alphaTab.PlayerOutputMode.WebAudioScriptProcessor;
    }

    const supportsWorklet = typeof window !== 'undefined'
        && typeof window.AudioWorkletNode !== 'undefined'
        && (window.isSecureContext || window.location?.protocol === 'https:' || window.location?.hostname === '0.0.0.0');

    return supportsWorklet
        ? alphaTab.PlayerOutputMode.WebAudioAudioWorklets
        : alphaTab.PlayerOutputMode.WebAudioScriptProcessor;
}

function findBarIndexForTick(score, tick) {
    const bars = score?.masterBars;
    if (!bars || bars.length === 0) {
        return 0;
    }

    for (let i = bars.length - 1; i >= 0; i--) {
        if (tick >= bars[i].start) {
            return i;
        }
    }

    return 0;
}

export function buildSettings(container, options) {
    const settings = new alphaTab.Settings();
    settings.core.fontDirectory = options?.fontDirectory || '_content/VoidGuitar.UI/lib/alphatab/font/';
    settings.core.useWorkers = options?.useWorkers ?? true;
    settings.core.engine = 'svg';

    settings.display.scale = options?.scale ?? 1.0;
    settings.display.staveProfile = parseStaveProfile(options?.staveProfile);

    settings.player.enablePlayer = true;
    settings.player.playerMode = alphaTab.PlayerMode.EnabledSynthesizer;
    settings.player.soundFont = options?.soundFont || '_content/VoidGuitar.UI/lib/alphatab/soundfont/sonivox.sf2';
    settings.player.outputMode = resolveOutputMode(Boolean(options?.preferScriptProcessor));
    settings.player.enableCursor = true;
    settings.player.enableAnimatedBeatCursor = true;
    settings.player.enableElementHighlighting = true;
    settings.player.enableSeekToClick = true;

    if (options?.scrollElement) {
        settings.player.scrollElement = options.scrollElement;
    }

    return settings;
}

function parseStaveProfile(profile) {
    switch ((profile || 'ScoreTab').toLowerCase()) {
        case 'tab':
            return alphaTab.StaveProfile.Tab;
        case 'score':
            return alphaTab.StaveProfile.Score;
        case 'tabmixed':
            return alphaTab.StaveProfile.TabMixed;
        case 'scoretab':
        default:
            return alphaTab.StaveProfile.ScoreTab;
    }
}

export function createPlayer(containerElement, dotNetRef, options) {
    if (!containerElement) {
        throw new Error('AlphaTab container element is missing.');
    }

    const instanceId = nextInstanceId++;
    const settings = buildSettings(containerElement, options);
    const api = new alphaTab.AlphaTabApi(containerElement, settings);

    const state = {
        api,
        dotNetRef,
        lastPosNotifyMs: 0,
        lastBarIndex: -1
    };

    api.scoreLoaded.on((score) => {
        if (!score || !dotNetRef) {
            return;
        }

        const tracks = (score.tracks || []).map((t, idx) => ({
            index: typeof t.index === 'number' ? t.index : idx,
            name: t.name || `Track ${idx + 1}`,
            isPercussion: Boolean(t.isPercussion),
            isMuted: Boolean(t.playbackInfo?.isMute),
            isSolo: Boolean(t.playbackInfo?.isSolo),
            melody: (t.staves?.[0]?.bars ?? []).map(bar =>
                (bar.voices?.[0]?.beats ?? []).flatMap(beat => {
                    const pitches = (beat.notes ?? []).filter(note => !note.isTieDestination)
                        .map(note => note.realValue).filter(Number.isFinite);
                    return pitches.length ? [Math.max(...pitches)] : [];
                }))
        }));

        dotNetRef.invokeMethodAsync('OnScoreLoaded', {
            title: score.title || '',
            artist: score.artist || '',
            tempo: Math.round(score.tempo || 120),
            barCount: score.masterBars ? score.masterBars.length : 0,
            tracks
        }).catch(() => {});
    });

    api.playerReady.on(() => {
        dotNetRef?.invokeMethodAsync('OnPlayerReadyChanged', true).catch(() => {});
    });

    api.playerStateChanged.on((args) => {
        const isPlaying = args?.state === alphaTab.synth?.PlayerState?.Playing || args?.state === 1;
        dotNetRef?.invokeMethodAsync('OnPlayerStateChanged', Boolean(isPlaying)).catch(() => {});
    });

    api.playerFinished.on(() => {
        dotNetRef?.invokeMethodAsync('OnPlayerStateChanged', false).catch(() => {});
    });

    api.playerPositionChanged.on((args) => {
        if (!args || !dotNetRef) {
            return;
        }

        const now = performance.now();
        const current = locate(api.tickCache?.masterBars || [], args.currentTick || 0);
        const barIndex = current?.masterBar.index ?? findBarIndexForTick(api.score, args.currentTick || 0);
        const bar = api.score?.masterBars?.[barIndex];
        if (bar && api.metronomeVolume > 0) {
            const ticksPerQuarter = 960;
            const beat = Math.floor((args.currentTick - (current?.start ?? bar.start)) / (ticksPerQuarter * 4 / bar.timeSignatureDenominator));
            if (barIndex !== state.lastBeatBar || beat !== state.lastBeat) {
                state.lastBeatBar = barIndex;
                state.lastBeat = beat;
                dotNetRef.invokeMethodAsync('OnMetronomeBeat').catch(() => {});
            }
        }
        if (barIndex !== state.lastBarIndex || (now - state.lastPosNotifyMs) >= 85) {
            state.lastPosNotifyMs = now;
            state.lastBarIndex = barIndex;
            dotNetRef.invokeMethodAsync('OnPositionChanged',
                Math.round(args.currentTime || 0),
                Math.round(args.endTime || 0),
                Math.round(args.currentTick || 0),
                Math.round(args.endTick || 0),
                barIndex,
                args.originalTempo || api.score?.tempo || 120
            ).catch(() => {});
        }
    });

    api.error.on((err) => {
        const msg = err?.message || (typeof err === 'string' ? err : 'Ошибка инициализации AlphaTab.');
        dotNetRef?.invokeMethodAsync('OnError', msg).catch(() => {});
    });

    players.set(instanceId, state);
    return instanceId;
}

export function loadScoreBytes(instanceId, bytes) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    const uint8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    entry.api.load(uint8);
}

export async function loadScoreUrl(instanceId, url) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    const response = await fetch(url);
    if (!response.ok) {
        throw new Error(`Не удалось загрузить файл табулатуры (${response.status}).`);
    }

    const buffer = await response.arrayBuffer();
    entry.api.load(new Uint8Array(buffer));
}

export function playPause(instanceId) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    try {
        entry.api.player?.output?.context?.resume?.();
    } catch { }
    entry.api.playPause();
}

export function play(instanceId) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    try {
        entry.api.player?.output?.context?.resume?.();
    } catch { }
    entry.api.play();
}

export function pause(instanceId) {
    const entry = players.get(instanceId);
    entry?.api.pause();
}

export function stop(instanceId) {
    const entry = players.get(instanceId);
    entry?.api.stop();
}

export function seekToMs(instanceId, timeMs) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    entry.api.timePosition = Math.max(0, timeMs);
}

export function setSpeed(instanceId, speed) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    entry.api.playbackSpeed = percent(speed * 100) / 100;
}

export function setMetronomeEnabled(instanceId, enabled) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    entry.api.metronomeVolume = enabled ? 1.0 : 0.0;
}

export function setCountInEnabled(instanceId, enabled) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    entry.api.countInVolume = enabled ? 1.0 : 0.0;
}

export function setLoopRangeBars(instanceId, enabled, startBarOneBased, endBarOneBased) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    const api = entry.api;
    if (!enabled || !api.score?.masterBars?.length) {
        api.isLooping = false;
        api.playbackRange = null;
        return;
    }

    const bars = api.score.masterBars;
    const startIdx = Math.max(0, Math.min(bars.length - 1, (startBarOneBased || 1) - 1));
    const endIdx = Math.max(startIdx, Math.min(bars.length - 1, (endBarOneBased || bars.length) - 1));
    const startTick = bars[startIdx].start;
    const endTick = bars[endIdx].start + bars[endIdx].calculateDuration();

    api.playbackRange = rangeFor(api.tickCache?.masterBars || [], startIdx, endIdx) ?? { startTick, endTick };
    api.isLooping = true;
}

export function selectTrack(instanceId, trackIndex) {
    const entry = players.get(instanceId);
    if (!entry || !entry.api.score?.tracks?.length) {
        return;
    }

    const tracks = entry.api.score.tracks;
    if (trackIndex < 0) {
        entry.api.renderTracks(tracks);
        return;
    }

    const match = tracks[trackIndex];
    if (match) {
        entry.api.renderTracks([match]);
    }
}

export function setTrackMute(instanceId, trackIndex, isMuted) {
    const entry = players.get(instanceId);
    const track = entry?.api.score?.tracks?.[trackIndex];
    if (track) {
        entry.api.changeTrackMute([track], Boolean(isMuted));
    }
}

export function setTrackSolo(instanceId, trackIndex, isSolo) {
    const entry = players.get(instanceId);
    const track = entry?.api.score?.tracks?.[trackIndex];
    if (track) {
        entry.api.changeTrackSolo([track], Boolean(isSolo));
    }
}

export function setStaveProfile(instanceId, profile) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    entry.api.settings.display.staveProfile = parseStaveProfile(profile);
    entry.api.updateSettings();
    entry.api.render();
}

export function destroyPlayer(instanceId) {
    const entry = players.get(instanceId);
    if (!entry) {
        return;
    }

    players.delete(instanceId);
    try {
        entry.api.destroy();
    } catch { }
}

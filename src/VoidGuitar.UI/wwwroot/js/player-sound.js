import { loadPickedMidi } from './player-picking.js';
import { connectAmp } from './player-amp.js';

const PALM_MODES = ['auto', 'written', 'tight'];

export const SOUND_PROFILES = [
    { id: 'original', label: 'Из партитуры', program: null },
    { id: 'rhythm', label: 'Ритм-гитара', program: 30 },
    { id: 'lead', label: 'Соло-гитара', program: 29 },
    { id: 'steel', label: 'Акустика, стальные струны', program: 25 },
    { id: 'nylon', label: 'Классика, нейлон', program: 24 },
    { id: 'clean', label: 'Чистая электрогитара', program: 27 },
    { id: 'bass', label: 'Бас-гитара', program: 33 },
    { id: 'drums', label: 'Ударные', program: null },
    { id: 'orchestra', label: 'Струнный ансамбль', program: 48 }
];

export const TUNINGS = [
    { id: 'standard', label: 'Стандартный', notes: [40, 45, 50, 55, 59, 64] },
    { id: 'eb', label: 'E♭ Standard', notes: [39, 44, 49, 54, 58, 63] },
    { id: 'd', label: 'D Standard', notes: [38, 43, 48, 53, 57, 62] },
    { id: 'drop-d', label: 'Drop D', notes: [38, 45, 50, 55, 59, 64] },
    { id: 'drop-c', label: 'Drop C', notes: [36, 43, 48, 53, 57, 62] },
    { id: 'drop-b', label: 'Drop B', notes: [35, 42, 47, 52, 56, 61] },
    { id: 'b7', label: 'B Standard, 7 струн', notes: [35, 40, 45, 50, 55, 59, 64] }
];

const BASE_BANK = new URL('../lib/alphatab/soundfont/sonivox.sf2', import.meta.url).href;
const STUDIO_BANK = new URL('../lib/alphatab/soundfont/studio.sf2', import.meta.url).href;
const NOTES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
const MAX_VOLUME = 1.5;
const STUDIO_GAIN = { 24: 1.25, 25: 0.56, 26: 1.2, 27: 1.2, 28: 0.4, 29: 0.3, 30: 0.3, 31: 0.4, 32: 1, 33: 1, 34: 1, 35: 1, 48: 1, 49: 1 };
// Calibrated against MuseScore_General.sf2 so every preset sits near RMS ~0.12.
const GENERAL_GAIN = { 24: 2.5, 25: 4.5, 26: 3.5, 27: 0.56, 28: 2.0, 29: 6.0, 30: 5.0, 31: 3.5, 32: 0.95, 33: 0.95, 34: 0.95, 35: 0.95, 48: 4.5, 49: 4.5 };
// Calibrated against Guitars-Universal-V1.5.sf2 (bank 0 programs 24..28) + GuitarFx.
const GUITARS_GAIN = { 24: 1.05, 25: 1.18, 26: 0.68, 27: 1.48, 28: 1.12 };

export function formatTuning(notes) {
    return notes.map(note => NOTES[note % 12] + (Math.floor(note / 12) - 1)).join(' ');
}

export function parseTuning(text) {
    const names = text.trim().split(/[\s,]+/);
    if (names.length < 1 || names.length > 12) {
        return null;
    }

    const notes = [];
    for (const name of names) {
        const match = /^([a-g])([#b♯♭]?)(-?\d+)$/i.exec(name);
        if (!match) {
            return null;
        }

        const pitch = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 }[match[1].toUpperCase()];
        const accidental = match[2] === '#' || match[2] === '♯' ? 1 : (match[2] ? -1 : 0);
        const note = (Number(match[3]) + 1) * 12 + pitch + accidental;
        if (note < 0 || note > 127) {
            return null;
        }

        notes.push(note);
    }

    return notes;
}

function sameNotes(first, second) {
    return first.length === second.length && first.every((note, index) => note === second[index]);
}

function clamp(value, min, max) {
    return Math.max(min, Math.min(max, value));
}

function ensureStyles() {
    if (typeof document === 'undefined' || document.querySelector('link[data-player-sound]')) {
        return;
    }

    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = new URL('./player-sound.css', import.meta.url).href;
    link.dataset.playerSound = '';
    document.head.append(link);
}

export function createPlayerSound(api, { host = null, tuningHost = host, storageKey = null, onBankStatus, onTrackChanged, onMixChanged, songsterrImport = false } = {}) {
    let score = null;
    let selected = 0;
    let originals = [];
    let mixes = [];
    let bank = 'studio';
    const electricUrl = globalThis.document?.querySelector('meta[name="vg-electric-bank"]')?.content;
    const generalUrl = globalThis.document?.querySelector('meta[name="vg-general-bank"]')?.content;
    const guitarsUrl = globalThis.document?.querySelector('meta[name="vg-guitars-bank"]')?.content;
    const live = electricUrl?.endsWith('/electric-live.sf2');
    let disconnectAmp = null, clickActive = false, generalLoaded = false, guitarsLoaded = false;
    const di = live || electricUrl?.endsWith('/electric-di.sf2');
    const electricName = di ? 'Geoff’s Guitar DI' : 'Dark Star Metal';
    function liveTrackIndex() {
        if (!disconnectAmp || clickActive || bank !== 'electric' || !score?.tracks?.length) return -1;
        const active = audibleTracks();
        if (active.length !== 1) return -1;
        const idx = active[0].index;
        return mixes[idx]?.liveAmp && usesAmp(idx, bank) ? idx : -1;
    }
    function liveMix() {
        const idx = liveTrackIndex();
        return idx >= 0 ? mixes[idx] : null;
    }
    function guitarFxMode() {
        if (bank === 'original' || clickActive || !score?.tracks?.length || liveMix()) return null;
        const active = audibleTracks();
        if (active.length !== 1 || active[0].isPercussion) return null;
        const prog = active[0].playbackInfo.program;
        if (prog === 25) return 'steel';
        if (prog === 26 || prog === 27) return 'clean';
        if (prog === 24) return 'nylon';
        return null;
    }

    function showAmp() {
        const generalSuffix = generalLoaded ? ' + General GM' : '';
        const message = liveMix() ? `Электрогитара · усилитель 4×12${generalSuffix}`
            : electricName + (clickActive ? ' · с метрономом или отсчётом' : ` · готовый звук${generalSuffix}`);
        onBankStatus?.({ bank, message });
    }

    let updateStage;
    function setClickActive(value) {
        if (value === clickActive) return;
        const previousLive = liveTrackIndex();
        clickActive = value;
        if (!disconnectAmp || bank !== 'electric') return;
        // Only a live DI track must switch banks to keep the click out of the amp.
        const nextLive = liveTrackIndex();
        if (previousLive !== nextLive) {
            applyScoreSettings(previousLive < 0 ? nextLive : previousLive);
            rebuild({ render:false });
        }
        showAmp();
        updateStage?.();
    }
    const picking = di || electricUrl?.endsWith('/electric-pick.sf2');
    function usesAmp(index, mode) {
        if (trackAt(index).isPercussion || mode === 'original') return false;
        const profile = mixes[index].profile;
        return ['rhythm','lead'].includes(profile) ||
            (mode === 'electric' && profile === 'original' && [29,30].includes(originals[index].program));
    }
    let request = 0;
    let disposed = false;
    let pendingRestore = null;
    let bankQueue = Promise.resolve();
    let practice = null;

    function readSaved() {
        try {
            return storageKey ? JSON.parse(localStorage.getItem(storageKey) || 'null') : null;
        } catch {
            return null;
        }
    }

    function save() {
        try {
            if (storageKey) {
                const savedMixes = mixes.map((mix, index) => ({
                    ...mix,
                    ...(practice?.previous[index] || {})
                }));
                localStorage.setItem(storageKey, JSON.stringify({ bank, mixes: savedMixes, mixVersion: 3 }));
            }
        } catch {
            return;
        }
    }

    function trackAt(index) {
        return api.score?.tracks?.[index];
    }

    function initialize() {
        if (!api.score || score === api.score) {
            return;
        }

        score = api.score;
        practice = null;
        // Older GP exports stored normalized volume and pan in AlphaTab's 0..16 fields.
        const legacy = score.tracks.map(({ playbackInfo: info }) => {
            if (!songsterrImport || info.volume > 1 || info.balance !== 0) return false;
            info.volume = 15;
            info.balance = 8;
            return true;
        });
        originals = score.tracks.map(track => ({
            program: track.playbackInfo.program,
            bank: track.playbackInfo.bank,
            volume: track.playbackInfo.volume,
            automations: track.staves.flatMap(staff => staff.bars.flatMap(bar =>
                bar.voices.flatMap(voice => voice.beats.flatMap(beat =>
                    (beat.automations || []).filter(automation => [2, 3, 5].includes(automation.type))
                        .map(automation => ({ automation, value: automation.value })))))),
            staves: track.staves.map(staff => ({
                notes: [...staff.tuning].reverse(),
                capo: staff.capo
            }))
        }));
        const saved = readSaved();
        mixes = score.tracks.map((track, index) => {
            const info = track.playbackInfo;
            const previous = saved?.mixes?.[index];
            const migrate = legacy[index] && !saved?.mixVersion;
            return {
                volume: Number.isFinite(previous?.volume) && !(migrate && previous.volume <= 1/16)
                    ? clamp(previous.volume, 0, MAX_VOLUME) : 1,
                pan: Number.isFinite(previous?.pan) && !(migrate && !previous.customPan)
                    ? clamp(previous.pan, -1, 1) : clamp(info.balance / 8 - 1, -1, 1),
                profile: SOUND_PROFILES.some(profile => profile.id === previous?.profile) ? previous.profile : 'original',
                mute: typeof previous?.mute === 'boolean' ? previous.mute : Boolean(info.isMute),
                solo: typeof previous?.solo === 'boolean' ? previous.solo : Boolean(info.isSolo),
                customPan: Boolean(previous?.customPan),
                liveAmp: previous?.liveAmp !== false,
                palm: PALM_MODES.includes(previous?.palm) ? previous.palm : 'auto',
                tuning: previous?.tuning ?? null,
                capo: previous?.capo ?? null,
                physicalTuning: previous?.physicalTuning ?? null,
                physicalCapo: previous?.physicalCapo ?? null,
                drive: Number.isInteger(previous?.drive) ? clamp(previous.drive, 0, 2) : (previous?.profile === 'lead' ? 1 : 2),
                cabinet: Number.isInteger(previous?.cabinet) ? clamp(previous.cabinet, 0, 2) : 1
            };
        });
        if (!audibleTracks().length && mixes.length) {
            mixes.forEach(mix => { mix.solo = false; });
            mixes[0].mute = false;
            if (!mixes[0].volume) mixes[0].volume = 1;
        }
        for (let index = 0; index < mixes.length; index++) {
            applyScoreSettings(index);
        }
        applyLiveMix();
    }

    function audibleTracks() {
        const solo = mixes.some(mix => mix.solo);
        return score.tracks.filter((track, i) => !mixes[i].mute && mixes[i].volume > 0 &&
            (!solo || mixes[i].solo));
    }

    function applyScoreSettings(index) {
        const track = trackAt(index);
        const mix = mixes[index];
        const original = originals[index];
        if (!track || !mix || !original) {
            return;
        }

        const info = track.playbackInfo;
        const profile = SOUND_PROFILES.find(item => item.id === mix.profile);
        const amp = usesAmp(index, bank);
        const isLive = liveTrackIndex() === index;
        info.program = amp ? 30 : (track.isPercussion ? original.program : (profile?.program ?? original.program));
        info.bank = isLive ? 30 : amp ? (bank === 'electric' ? 21 : 1) + mix.drive * 3 + mix.cabinet
            : (!track.isPercussion && profile?.program != null ? 0 : original.bank);
        info.volume = original.volume;
        info.balance = isLive ? 8 : Math.round((mix.pan + 1) * 8);
        info.isMute = mix.mute;
        info.isSolo = mix.solo;
        if (track.isPercussion) {
            return;
        }

        for (const { automation, value } of original.automations) {
            if (automation.type === 2) {
                automation.value = amp ? 30 : (profile?.program ?? value);
            } else if (automation.type === 5) {
                automation.value = amp || profile?.program != null ? info.bank : value;
            } else if (automation.type === 3) {
                automation.value = mix.customPan ? Math.round((mix.pan + 1) * 8) : value;
            }
        }
        track.staves.forEach((staff, staffIndex) => {
            const authored = original.staves[staffIndex];
            if (!authored?.notes.length) {
                return;
            }

            const notes = Array.isArray(mix.tuning) && mix.tuning.length === authored.notes.length
                && mix.tuning.every(note => Number.isInteger(note) && note >= 0 && note <= 127)
                ? mix.tuning : authored.notes;
            staff.stringTuning.tunings = [...notes].reverse();
            staff.stringTuning.name = sameNotes(notes, authored.notes) ? 'Original' : 'Custom';
            staff.capo = Number.isInteger(mix.capo) ? clamp(mix.capo, 0, 24) : authored.capo;
        });
    }

    function applyLiveMix() {
        mixes.forEach((mix, index) => {
            const track = trackAt(index);
            if (track) {
                api.changeTrackVolume([track], effectiveVolume(index));
                api.changeTrackMute([track], mix.mute);
                api.changeTrackSolo([track], mix.solo);
            }
        });
    }

    function effectiveVolume(index) {
        const track = trackAt(index);
        const mix = mixes[index];
        if (liveTrackIndex() === index) return 1;
        if (bank === 'electric' && usesAmp(index, bank)) return mix.volume * 2.2;
        if (guitarsLoaded && !track.isPercussion && bank !== 'original' && track.playbackInfo.program in GUITARS_GAIN) {
            return mix.volume * GUITARS_GAIN[track.playbackInfo.program];
        }
        if (generalLoaded && bank !== 'original') {
            const gain = track.isPercussion ? 1.2 : (GENERAL_GAIN[track.playbackInfo.program] ?? 1.5);
            return mix.volume * gain;
        }
        const gain = bank !== 'original' && !track.isPercussion
            ? (mix.profile === 'lead' ? 0.48 : (STUDIO_GAIN[track.playbackInfo.program] ?? 1)) : 1;
        return mix.volume * gain;
    }

    function rebuild(position = {}) {
        if (!api.score || disposed) {
            return Promise.resolve();
        }

        const tick = position.tick ?? api.tickPosition;
        const playing = position.playing ?? (api.playerState === 1);
        const range = api.playbackRange;
        const looping = api.isLooping;
        if (pendingRestore) {
            pendingRestore();
            pendingRestore = null;
        }
        if (playing) {
            api.pause();
        }

        return new Promise(resolve => {
            let unsubscribe;
            let offFailed;
            let timer;
            let armed = false;
            const finish = restorePosition => {
                clearTimeout(timer);
                unsubscribe?.();
                offFailed?.();
                pendingRestore = null;
                if (restorePosition && !disposed) {
                    if (range) {
                        api.playbackRange = range;
                    }
                    api.isLooping = looping;
                    api.tickPosition = tick;
                    applyLiveMix();
                    if (playing) {
                        api.play();
                    }
                }
                resolve();
            };
            unsubscribe = api.midiLoaded?.on(() => {
                if (armed) {
                    finish(true);
                }
            });
            offFailed = api.player?.midiLoadFailed?.on(() => finish(false));
            pendingRestore = () => finish(false);
            timer = setTimeout(() => finish(false), 20000);
            armed = true;
            const liveIndex = liveTrackIndex();
            const picked = [];
            for (const track of score.tracks) {
                if (picking && bank === 'electric' && usesAmp(track.index, bank)) {
                    picked.push({ track, mode: mixes[track.index].palm, di, live: track.index === liveIndex });
                } else if (!track.isPercussion && track.playbackInfo.program >= 24 && track.playbackInfo.program <= 28) {
                    picked.push({ track, soften: true });
                }
            }
            loadPickedMidi(api, picked);
            if (position.render !== false) api.render();
        });
    }

    function installBank(bytes, append) {
        return new Promise((resolve, reject) => {
            let offLoaded;
            let offFailed;
            let timeout;
            const finish = error => {
                clearTimeout(timeout);
                offLoaded?.();
                offFailed?.();
                if (error) {
                    reject(error);
                } else {
                    resolve();
                }
            };
            offLoaded = api.soundFontLoaded.on(() => finish(null));
            offFailed = api.player?.soundFontLoadFailed?.on(() => finish(new Error('Ошибка загрузки банка.')));
            timeout = setTimeout(() => finish(new Error('Загрузка банка заняла слишком много времени.')), 20000);
            if (!api.loadSoundFont(bytes, append)) {
                finish(new Error('Звуковой движок недоступен.'));
            }
        });
    }

    async function loadBank(id) {
        if (!id) {
            const saved = readSaved();
            id = electricUrl && mixes.some((_, index) => usesAmp(index,'electric')) &&
                saved?.mixVersion !== 3 && saved?.bank !== 'original'
                ? 'electric' : saved?.bank;
        }
        const desired = id === 'original' ? 'original' : id === 'electric' && electricUrl ? 'electric' : 'studio';
        const current = ++request;
        onBankStatus?.({ bank: desired, message: 'Загрузка звукового банка…' });
        try {
            const baseResponse = await fetch(BASE_BANK);
            if (!baseResponse.ok) {
                throw new Error('Не удалось загрузить резервный банк.');
            }
            const base = await baseResponse.arrayBuffer();
            let general = null;
            let guitars = null;
            let studio = null;
            if (desired !== 'original') {
                if (generalUrl) {
                    try {
                        const response = await fetch(generalUrl);
                        if (response.ok) {
                            general = await response.arrayBuffer();
                        }
                    } catch {
                        general = null;
                    }
                }
                if (guitarsUrl) {
                    try {
                        const response = await fetch(guitarsUrl);
                        if (response.ok) {
                            guitars = await response.arrayBuffer();
                        }
                    } catch {
                        guitars = null;
                    }
                }
                if (!general) {
                    try {
                        const response = await fetch(STUDIO_BANK);
                        if (!response.ok) {
                            throw new Error('Банк недоступен.');
                        }
                        studio = await response.arrayBuffer();
                    } catch {
                        studio = null;
                    }
                }
            }
            if (disposed || current !== request) {
                return;
            }

            bankQueue = bankQueue.catch(() => {}).then(async () => {
                if (disposed || current !== request) {
                    return;
                }
                const tick = api.tickPosition;
                const playing = api.playerState === 1;
                generalLoaded = false;
                guitarsLoaded = false;
                if (general && current === request && !disposed) {
                    try {
                        await installBank(general, false);
                        generalLoaded = true;
                    } catch {
                        general = null;
                        generalLoaded = false;
                    }
                }
                if (!generalLoaded) {
                    await installBank(base, false);
                    if (studio && current === request && !disposed) {
                        try {
                            await installBank(studio, true);
                        } catch {
                            studio = null;
                        }
                    }
                }
                if (guitars && current === request && !disposed) {
                    try {
                        await installBank(guitars, true);
                        guitarsLoaded = true;
                    } catch {
                        guitars = null;
                        guitarsLoaded = false;
                    }
                }
                if (disposed || current !== request) {
                    return;
                }
                const hasEnhanced = generalLoaded || guitarsLoaded || Boolean(studio);
                bank = hasEnhanced ? 'studio' : 'original';
                if (hasEnhanced && !disconnectAmp && !disposed) {
                    try {
                        disconnectAmp = await connectAmp(api.player?.output, liveMix, guitarFxMode);
                        if (disposed) disconnectAmp?.();
                    } catch (error) {
                        console.warn('Guitar FX bus unavailable', error);
                    }
                }
                if (desired === 'electric' && hasEnhanced) {
                    try {
                        const response = await fetch(electricUrl);
                        if (!response.ok) throw new Error('Electric bank unavailable');
                        await installBank(await response.arrayBuffer(), true);
                        bank = 'electric';
                    } catch (error) {
                        console.warn('Electric bank failed to load', error);
                    }
                    if (disposed || current !== request) return;
                }
                mixes.forEach((mix, index) => applyScoreSettings(index));
                const generalSuffix = generalLoaded ? ' + General GM' : '';
                const message = liveMix() ? `Электрогитара · усилитель 4×12${generalSuffix}` : bank === 'electric' ? `${electricName} · электрогитара${generalSuffix}`
                    : desired === 'electric' && hasEnhanced ? electricName + ' недоступен. Включён ' + (generalLoaded ? 'банк General GM.' : 'студийный банк.')
                    : desired !== 'original' && !hasEnhanced
                    ? 'Студийный банк недоступен. Используется резервный sonivox.'
                    : (generalLoaded ? 'Банк General GM (акустика и ансамбль)' : bank === 'studio' ? 'Студийный банк' : 'Резервный банк sonivox');
                onBankStatus?.({ bank, message });
                if (api.score) {
                    await rebuild({ tick, playing });
                } else {
                    api.tickPosition = tick;
                }
                save();
                draw();
            });
            await bankQueue;
        } catch (error) {
            if (!disposed && current === request) {
                onBankStatus?.({ bank, message: error.message || 'Не удалось загрузить звуковой банк.' });
            }
        }
    }

    function setTrackMix(index, changes) {
        initialize();
        const mix = mixes[index];
        const track = trackAt(index);
        if (!mix || !track) {
            return;
        }
        const previousPan = mix.pan;
        const previousProfile = mix.profile;
        const previousLive = liveTrackIndex();
        if (Number.isFinite(changes.volume)) {
            mix.volume = clamp(changes.volume, 0, MAX_VOLUME);
        }
        if (Number.isFinite(changes.pan)) {
            mix.pan = clamp(changes.pan, -1, 1);
            mix.customPan = true;
        }
        if (typeof changes.mute === 'boolean') {
            mix.mute = changes.mute;
        }
        if (typeof changes.solo === 'boolean') {
            mix.solo = changes.solo;
        }
        const previousDrive = mix.drive;
        const previousCabinet = mix.cabinet;
        const previousPalm = mix.palm;
        const previousAmp = mix.liveAmp;
        if (typeof changes.liveAmp === 'boolean') mix.liveAmp = changes.liveAmp;
        if (PALM_MODES.includes(changes.palm)) mix.palm = changes.palm;
        if (SOUND_PROFILES.some(profile => profile.id === changes.profile)
            && (!track.isPercussion || changes.profile === 'original' || changes.profile === 'drums')) {
            mix.profile = changes.profile;
            if (previousProfile !== mix.profile) {
                mix.drive = mix.profile === 'lead' ? 1 : 2;
                mix.cabinet = 1;
            }
        }
        if (Number.isInteger(changes.drive)) {
            mix.drive = clamp(changes.drive, 0, 2);
        }
        if (Number.isInteger(changes.cabinet)) {
            mix.cabinet = clamp(changes.cabinet, 0, 2);
        }
        const nextLive = liveTrackIndex();
        const liveChanged = nextLive !== previousLive;
        if (liveChanged) {
            mixes.forEach((_, trackIndex) => applyScoreSettings(trackIndex));
            applyLiveMix();
        } else {
            applyScoreSettings(index);
            api.changeTrackVolume([track], effectiveVolume(index));
            api.changeTrackMute([track], mix.mute);
            api.changeTrackSolo([track], mix.solo);
        }
        if (liveChanged || previousAmp !== mix.liveAmp || (disconnectAmp && previousProfile !== mix.profile)) {
            showAmp();
            draw();
        }
        const needsRebuild = liveChanged || previousAmp !== mix.liveAmp || previousProfile !== mix.profile ||
            previousPalm !== mix.palm || (!liveMix() && (previousPan !== mix.pan ||
                previousDrive !== mix.drive || previousCabinet !== mix.cabinet));
        const completed = needsRebuild ? rebuild() : Promise.resolve();
        save();
        onMixChanged?.();
        return completed;
    }

    function playWithoutTrack(index, enabled) {
        initialize();
        if (!trackAt(index) || (enabled && mixes.length === 1)) {
            return;
        }
        const previousLive = liveTrackIndex();
        if (practice) {
            practice.previous.forEach((previous, trackIndex) => {
                Object.assign(mixes[trackIndex], previous);
                applyScoreSettings(trackIndex);
            });
            practice = null;
        }
        if (enabled) {
            practice = {
                index,
                previous: mixes.map(mix => ({ mute: mix.mute, solo: mix.solo }))
            };
            mixes.forEach((mix, trackIndex) => {
                mix.mute = trackIndex === index;
                mix.solo = false;
                applyScoreSettings(trackIndex);
            });
        }
        const liveChanged = liveTrackIndex() !== previousLive;
        if (liveChanged) {
            mixes.forEach((_, trackIndex) => applyScoreSettings(trackIndex));
        }
        applyLiveMix();
        if (liveChanged) {
            showAmp();
            rebuild();
        }
        save();
        draw();
        onMixChanged?.();
    }

    function getTrackTuning(index) {
        initialize();
        const track = trackAt(index);
        const original = originals[index]?.staves[0];
        if (!track || track.isPercussion || !original?.notes.length) {
            return null;
        }
        const staff = track.staves[0];
        return {
            notes: [...staff.tuning].reverse(),
            capo: staff.capo,
            originalNotes: [...original.notes],
            originalCapo: original.capo,
            physicalNotes: [...(mixes[index].physicalTuning || staff.tuning.slice().reverse())],
            physicalCapo: mixes[index].physicalCapo ?? staff.capo
        };
    }

    function setTuning(index, tuning, { preserveFingering = true, capo } = {}) {
        initialize();
        const original = originals[index]?.staves[0];
        const mix = mixes[index];
        if (!original?.notes.length || !mix || trackAt(index)?.isPercussion) {
            return false;
        }
        const notes = tuning === 'original' ? original.notes
            : (Array.isArray(tuning) ? tuning : TUNINGS.find(item => item.id === tuning)?.notes);
        if (!notes || notes.length !== original.notes.length
            || !notes.every(note => Number.isInteger(note) && note >= 0 && note <= 127)
            || (capo !== undefined && (!Number.isInteger(capo) || capo < 0 || capo > 24))) {
            return false;
        }
        if (!preserveFingering) {
            mix.physicalTuning = [...notes];
            mix.physicalCapo = capo ?? mix.capo ?? original.capo;
            save();
            onTrackChanged?.(index);
            return true;
        }
        mix.physicalTuning = null;
        mix.physicalCapo = null;
        mix.tuning = sameNotes(notes, original.notes) ? null : [...notes];
        mix.capo = capo ?? (tuning === 'original' ? original.capo : mix.capo);
        applyScoreSettings(index);
        rebuild();
        save();
        onTrackChanged?.(index);
        return true;
    }

    function element(tag, text, parent) {
        const node = document.createElement(tag);
        if (text !== null) {
            node.textContent = text;
        }
        parent?.append(node);
        return node;
    }

    function field(parent, title, tag) {
        const label = element('label', null, parent);
        element('span', title, label);
        return element(tag, null, label);
    }

    function option(select, value, label) {
        const node = element('option', label, select);
        node.value = value;
    }

    function choices(title, labels, values, current, key) {
        const group = element('div',null,host);
        element('span',title,group);
        const options = element('div',null,group);
        options.className = 'vp-options';
        labels.forEach((label, index) => {
            const button = element('button',label,options);
            button.setAttribute('aria-pressed',values[index] === current);
            button.onclick = () => {
                for (const item of options.children) item.setAttribute('aria-pressed',item === button);
                setTrackMix(selected, { [key]:values[index] });
            };
        });
    }

    function control(parent, title, key, min, max, step, format) {
        const label = element('label', null, parent);
        const caption = element('span', title, label);
        const dial = element('span', null, label);
        const input = element('input', null, dial);
        const output = element('output', null, caption);
        Object.assign(input, { type:'range', min, max, step, value:mixes[selected][key] });
        input.setAttribute('aria-label', title);
        function display() {
            dial.style.setProperty('--angle', 280 * (input.valueAsNumber - min) / (max - min) + 'deg');
            output.textContent = format(input.valueAsNumber);
            input.setAttribute('aria-valuetext', output.textContent);
        }
        display();
        input.oninput = display;
        input.addEventListener(key === 'volume' ? 'input' : 'change', () => setTrackMix(selected, { [key]:input.valueAsNumber }));
    }

    function draw() {
        if (!host || disposed) {
            return;
        }
        ensureStyles();
        updateStage = null;
        host.replaceChildren();
        host.classList.add('player-sound');
        tuningHost.replaceChildren();
        tuningHost.classList.add('player-sound');
        if (!score?.tracks?.length) {
            return;
        }
        const track = trackAt(selected);
        const mix = mixes[selected];
        if (!track || !mix) {
            return;
        }
        const bankSelect = field(host, 'Звуковой банк', 'select');
        if (electricUrl) option(bankSelect, 'electric', electricName);
        option(bankSelect, 'studio', generalUrl ? 'General GM (акустика и ансамбль)' : 'Студийный');
        option(bankSelect, 'original', 'Исходный sonivox');
        bankSelect.value = bank;
        bankSelect.addEventListener('change', () => void loadBank(bankSelect.value));
        const trackSelect = field(host, 'Дорожка', 'select');
        score.tracks.forEach((item, index) => option(trackSelect, String(index), item.name || `Дорожка ${index + 1}`));
        trackSelect.value = String(selected);
        trackSelect.addEventListener('change', () => {
            selected = Number(trackSelect.value);
            onTrackChanged?.(selected);
            draw();
        });
        const profileSelect = field(host, 'Тембр', 'select');
        SOUND_PROFILES.filter(profile => track.isPercussion
            ? ['original', 'drums'].includes(profile.id) : profile.id !== 'drums')
            .forEach(profile => option(profileSelect, profile.id, profile.label));
        profileSelect.value = mix.profile;
        profileSelect.addEventListener('change', () => setTrackMix(selected, { profile: profileSelect.value }));
        profileSelect.addEventListener('change', draw);
        let controls = host;
        if (usesAmp(selected, bank)) {
            if (bank === 'electric' && disconnectAmp) {
                const stage = field(host, 'Усилитель', 'select');
                option(stage, 'live', 'Общий усилитель 4×12');
                option(stage, 'rendered', 'Готовый звук по струнам');
                stage.addEventListener('change', () => setTrackMix(selected, {liveAmp:stage.value === 'live'}));
                const hint = element('small', '', host);
                updateStage = () => {
                    const active = audibleTracks();
                    const multiTrack = active.length !== 1 || active[0].index !== selected;
                    stage.disabled = clickActive || multiTrack;
                    stage.value = liveTrackIndex() === selected ? 'live' : 'rendered';
                    hint.hidden = !stage.disabled;
                    hint.textContent = clickActive ? 'Для общего усилителя выключите метроном и отсчёт.'
                        : 'Включите Соло на этой дорожке для общего усилителя 4×12.';
                };
                updateStage();
            }
            const amp = element('div', null, host);
            element('div', 'Void 4×12', amp).className = 'vp-amp';
            controls = element('div', null, amp);
            controls.className = 'vp-dials';
            control(controls, 'Перегруз', 'drive', 0, 2, 1, n => ['Лёгкий','Средний','Высокий'][n]);
            choices('Кабинет', ['Тёплый','Стандарт','Яркий'], [0,1,2], mix.cabinet, 'cabinet');
            if (bank === 'electric' && picking) {
                choices('Глушение ладонью', ['Авто','По табам','Плотное'], ['auto','written','tight'], mix.palm, 'palm');
            }
        }

        element('h3', 'Микшер', host);
        control(controls, 'Громкость', 'volume', 0, MAX_VOLUME, .01, n => Math.round(n*100) + '%');
        control(controls, 'Панорама', 'pan', -1, 1, .05, n => n ? Math.round(n*100) : 'Центр');
        const mute = field(host, 'Без звука', 'input');
        mute.type = 'checkbox';
        mute.checked = mix.mute;
        mute.addEventListener('change', () => setTrackMix(selected, { mute: mute.checked }));
        const solo = field(host, 'Соло', 'input');
        solo.type = 'checkbox';
        solo.checked = mix.solo;
        solo.addEventListener('change', () => setTrackMix(selected, { solo: solo.checked }));
        const without = element('button', practice ? 'Вернуть микс' : 'Играть без моей партии', host);
        without.type = 'button';
        without.hidden = mixes.length === 1;
        without.addEventListener('click', () => playWithoutTrack(selected, !practice));

        const tuning = getTrackTuning(selected);
        if (!tuning) {
            element('small', 'Для этой партии строй недоступен.', tuningHost);
            return;
        }
        const tuningSelect = field(tuningHost, 'Строй', 'select');
        option(tuningSelect, 'original', 'Из партитуры');
        TUNINGS.filter(item => item.notes.length === tuning.notes.length)
            .forEach(item => option(tuningSelect, item.id, item.label));
        option(tuningSelect, 'custom', 'Пользовательский');
        tuningSelect.value = sameNotes(tuning.physicalNotes, tuning.originalNotes) ? 'original'
            : (TUNINGS.find(item => sameNotes(item.notes, tuning.physicalNotes))?.id || 'custom');
        const custom = field(tuningHost, 'Струны от низкой к высокой', 'input');
        custom.type = 'text';
        custom.value = formatTuning(tuning.physicalNotes);
        const capo = field(tuningHost, 'Каподастр', 'input');
        capo.type = 'number';
        capo.min = '0';
        capo.max = '24';
        capo.value = String(tuning.physicalCapo);
        const preserve = field(tuningHost, 'Сохранить аппликатуру при смене строя', 'input');
        preserve.type = 'checkbox';
        preserve.checked = true;
        const apply = element('button', 'Применить строй', tuningHost);
        apply.type = 'button';
        const error = element('span', '', tuningHost);
        error.setAttribute('role', 'status');
        tuningSelect.addEventListener('change', () => {
            const preset = TUNINGS.find(item => item.id === tuningSelect.value);
            if (preset || tuningSelect.value === 'original') {
                custom.value = formatTuning(preset?.notes || tuning.originalNotes);
            }
        });
        custom.addEventListener('input', () => { tuningSelect.value = 'custom'; });
        apply.addEventListener('click', () => {
            const notes = parseTuning(custom.value);
            if (!notes || !setTuning(selected, notes, {
                capo: Number(capo.value), preserveFingering: preserve.checked
            })) {
                error.textContent = 'Проверьте высоты, число струн и номер лада.';
                return;
            }
            draw();
        });
    }

    function refresh(index = selected) {
        initialize();
        selected = clamp(index, 0, Math.max(0, (api.score?.tracks?.length || 1) - 1));
        draw();
    }

    function dispose() {
        disposed = true;
        disconnectAmp?.();
        request++;
        pendingRestore?.();
        host?.replaceChildren();
    }

    const offPlayerReady = api.playerReady?.on(() => applyLiveMix());
    const disposePlayer = dispose;
    return {
        refresh, loadBank, setTrackMix, setTuning, getTrackTuning, playWithoutTrack, audibleTracks, setClickActive,
        dispose() {
            offPlayerReady?.();
            disposePlayer();
        }
    };
}

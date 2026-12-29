import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import * as alphaTab from '../src/VoidGuitar.UI/wwwroot/lib/alphatab/alphaTab.min.mjs';
import { createPlayerSound, TUNINGS, formatTuning, parseTuning } from '../src/VoidGuitar.UI/wwwroot/js/player-sound.js';

const root = new URL('../src/VoidGuitar.UI/wwwroot/', import.meta.url);
const fixture = new URL('samples/chromatic-warmup-etude.musicxml', root);

function score() {
    return alphaTab.importer.ScoreLoader.loadScoreFromBytes(fs.readFileSync(fixture));
}

function midiNotes(score) {
    const file = new alphaTab.midi.MidiFile();
    const handler = new alphaTab.midi.AlphaSynthMidiFileHandler(file);
    new alphaTab.midi.MidiFileGenerator(score, new alphaTab.Settings(), handler).generate();
    return file.events.filter(event => event.type === 144).map(event => event.noteKey);
}

function fakeApi(score) {
    const calls = [];
    return {
        score, calls, tickPosition: 0, playerState: 0, isLooping: false,
        midiLoaded: { on: callback => { calls.push(['subscribe', callback]); return () => {}; } },
        loadMidiForScore() { calls.filter(call => call[0] === 'subscribe').at(-1)?.[1](); },
        render() {}, pause() {}, play() {},
        changeTrackVolume(tracks, value) { calls.push(['volume', value]); },
        changeTrackMute(tracks, value) { calls.push(['mute', value]); },
        changeTrackSolo(tracks, value) { calls.push(['solo', value]); }
    };
}

test('all named tunings round-trip through note notation', () => {
    for (const tuning of TUNINGS) {
        assert.deepEqual(parseTuning(formatTuning(tuning.notes)), tuning.notes);
    }
    assert.deepEqual(parseTuning('E♭2 A#2'), [39, 46]);
    assert.equal(parseTuning('E2 nonsense'), null);
});

test('each tuning and capo change actual AlphaTab MIDI pitches once', () => {
    for (const tuning of TUNINGS) {
        const loaded = score();
        const staff = loaded.tracks[0].staves[0];
        if (tuning.notes.length === 7) {
            staff.stringTuning.tunings.push(35);
        }
        const api = fakeApi(loaded);
        const sound = createPlayerSound(api);
        sound.refresh();
        assert.equal(sound.setTuning(0, tuning.id, { capo: 2 }), true);
        assert.equal(midiNotes(loaded)[0], tuning.notes[0] + 1 + 2, tuning.id);
        assert.equal(staff.bars[0].voices[0].beats[0].notes[0].realValue, tuning.notes[0] + 3);
        assert.equal(sound.setTuning(0, 'original'), true);
        assert.equal(midiNotes(loaded)[0], tuning.notes.length === 7 ? 36 : 41);
        sound.dispose();
    }
});

test('tracks retain independent tunings and percussion is never transposed', () => {
    const loaded = score();
    const second = score().tracks[0];
    second.index = 1;
    loaded.tracks.push(second);
    const drums = score().tracks[0];
    drums.index = 2;
    drums.staves[0].isPercussion = true;
    loaded.tracks.push(drums);
    const sound = createPlayerSound(fakeApi(loaded));
    sound.refresh();
    assert.equal(sound.setTuning(0, 'drop-d', { capo: 2 }), true);
    assert.equal(sound.setTuning(1, 'drop-c'), true);
    assert.equal(loaded.tracks[0].staves[0].bars[0].voices[0].beats[0].notes[0].realValue, 41);
    assert.equal(loaded.tracks[1].staves[0].bars[0].voices[0].beats[0].notes[0].realValue, 37);
    assert.equal(sound.setTuning(2, 'drop-d'), false);
    assert.equal(sound.getTrackTuning(2), null);
});

test('legacy Songsterr distortion mix recovers without overwriting subsequent user edits', t => {
    let saved = { mixes:[{ volume:1/16, pan:-1, customPan:false }] };
    const originalStorage = Object.getOwnPropertyDescriptor(globalThis,'localStorage');
    Object.defineProperty(globalThis,'localStorage',{configurable:true,value:{
        getItem:() => JSON.stringify(saved),
        setItem:(_,json) => { saved = JSON.parse(json); }
    }});
    t.after(() => {
        if (originalStorage) Object.defineProperty(globalThis,'localStorage',originalStorage);
        else delete globalThis.localStorage;
    });
    const open = () => {
        const api = fakeApi(score());
        const info = api.score.tracks[0].playbackInfo;
        Object.assign(info,{volume:1,balance:0,program:30});
        const sound = createPlayerSound(api,{storageKey:'legacy',songsterrImport:true});
        sound.refresh();
        return {api,info,sound};
    };
    const first = open();
    assert.equal(first.info.volume,15);
    assert.equal(first.info.balance,8);
    assert.ok(first.api.calls.some(([name,gain]) => name === 'volume' && gain > 0.1));
    first.sound.setTrackMix(0,{volume:0.05,pan:-1});
    first.sound.dispose();
    const next = open();
    assert.equal(next.info.balance,0);
    assert.ok(next.api.calls.some(([name,gain]) => name === 'volume' && gain < 0.05));
    next.sound.dispose();
});

test('a silent saved mix recovers without muting the sole track in backing mode', () => {
    const loaded = score();
    loaded.tracks[0].playbackInfo.isMute = true;
    const sound = createPlayerSound(fakeApi(loaded));
    sound.refresh();
    sound.playWithoutTrack(0, true);
    assert.equal(sound.audibleTracks().length, 1);
    sound.setTrackMix(0, { volume:0 });
    assert.equal(sound.audibleTracks().length, 0);
    sound.dispose();
});

test('practice mute restores the previous solo and mute state', () => {
    const loaded = score();
    const second = score().tracks[0];
    second.index = 1;
    second.playbackInfo.isSolo = true;
    loaded.tracks.push(second);
    const sound = createPlayerSound(fakeApi(loaded));
    sound.refresh();
    sound.playWithoutTrack(0, true);
    assert.equal(loaded.tracks[0].playbackInfo.isMute, true);
    assert.equal(second.playbackInfo.isSolo, false);
    sound.playWithoutTrack(0, false);
    assert.equal(loaded.tracks[0].playbackInfo.isMute, false);
    assert.equal(second.playbackInfo.isSolo, true);
});

test('amp and cabinet affect only the selected guitar and emit a MIDI bank change', async () => {
    const loaded = score();
    const second = score().tracks[0];
    second.index = 1;
    loaded.tracks.push(second);
    const sound = createPlayerSound(fakeApi(loaded));
    sound.refresh();
    const secondProgram = second.playbackInfo.program;
    await sound.setTrackMix(0, { profile: 'rhythm', drive: 0, cabinet: 2 });
    assert.equal(loaded.tracks[0].playbackInfo.program, 30);
    assert.equal(loaded.tracks[0].playbackInfo.bank, 3);
    assert.equal(second.playbackInfo.program, secondProgram);
    assert.equal(second.playbackInfo.bank, 0);
    const file = new alphaTab.midi.MidiFile();
    new alphaTab.midi.MidiFileGenerator(loaded, new alphaTab.Settings(),
        new alphaTab.midi.AlphaSynthMidiFileHandler(file)).generate();
    assert.ok(file.events.some(event => event.track === 0 && event.controller === 32 && event.value === 3));
    await sound.setTrackMix(0, { profile: 'original' });
    assert.equal(loaded.tracks[0].playbackInfo.bank, 0);
});

test('local metal bank selects distortion automatically, isolates other tracks and supports A/B', async t => {
    const loaded = score();
    loaded.tracks[0].playbackInfo.program = 30;
    const second = score().tracks[0];
    second.index = 1;
    loaded.tracks.push(second);
    const api = fakeApi(loaded);
    let ready;
    api.soundFontLoaded = { on(callback) { ready = callback; } };
    api.loadSoundFont = () => { ready(); return true; };
    globalThis.document = {
        querySelector: selector => selector === 'meta[name="vg-electric-bank"]' ? { content: '/audio/electric.sf2' } : null
    };
    t.after(() => { delete globalThis.document; });
    t.mock.method(globalThis,'fetch',async () => new Response(new Uint8Array([1])));
    const sound = createPlayerSound(api);
    sound.refresh();
    await sound.loadBank();
    assert.equal(loaded.tracks[0].playbackInfo.bank,28);
    assert.equal(second.playbackInfo.bank,0);
    await sound.setTrackMix(0,{drive:0,cabinet:2});
    assert.equal(loaded.tracks[0].playbackInfo.bank,23);
    await sound.loadBank('studio');
    assert.equal(loaded.tracks[0].playbackInfo.bank,0);
    await sound.loadBank('electric');
    assert.equal(loaded.tracks[0].playbackInfo.bank,23);
    sound.dispose();
});

test('local general GM bank replaces studio bank and keeps full acoustic volume', async t => {
    const loaded = score();
    loaded.tracks[0].playbackInfo.program = 25;
    const api = fakeApi(loaded);
    const loadedUrls = [];
    let ready;
    api.soundFontLoaded = { on(callback) { ready = callback; } };
    api.loadSoundFont = () => { ready(); return true; };
    globalThis.document = {
        querySelector: selector => selector === 'meta[name="vg-general-bank"]' ? { content: '/audio/general.sf2' } : null
    };
    t.after(() => { delete globalThis.document; });
    t.mock.method(globalThis, 'fetch', async url => {
        loadedUrls.push(String(url));
        return new Response(new Uint8Array([1]));
    });
    const sound = createPlayerSound(api);
    sound.refresh();
    await sound.loadBank('studio');
    assert.ok(loadedUrls.includes('/audio/general.sf2'));
    assert.ok(!loadedUrls.some(url => url.endsWith('/studio.sf2')));
    const lastVolume = api.calls.filter(([name]) => name === 'volume').at(-1)?.[1];
    assert.ok(lastVolume > 1);
    sound.dispose();
});

test('physical tuning can be recorded without changing the score pitch', () => {
    const loaded = score();
    const sound = createPlayerSound(fakeApi(loaded));
    sound.refresh();
    assert.equal(sound.setTuning(0, 'drop-d', { preserveFingering: false, capo: 2 }), true);
    assert.equal(midiNotes(loaded)[0], 41);
    assert.deepEqual(sound.getTrackTuning(0).physicalNotes, [38, 45, 50, 55, 59, 64]);
    assert.equal(sound.getTrackTuning(0).physicalCapo, 2);
});

test('MusicXML bends survive import and generate per-note pitch events', () => {
    const xml = fs.readFileSync(fixture, 'utf8').replace(
        '<fret>1</fret></technical>',
        '<fret>1</fret><bend><bend-alter>2</bend-alter></bend></technical>'
    );
    const loaded = alphaTab.importer.ScoreLoader.loadScoreFromBytes(new TextEncoder().encode(xml));
    const note = loaded.tracks[0].staves[0].bars[0].voices[0].beats[0].notes[0];
    assert.equal(note.hasBend, true);
    const file = new alphaTab.midi.MidiFile();
    new alphaTab.midi.MidiFileGenerator(loaded, new alphaTab.Settings(),
        new alphaTab.midi.AlphaSynthMidiFileHandler(file)).generate();
    const bends = file.events.filter(event => event instanceof alphaTab.midi.NoteBendEvent && event.noteKey === 41);
    assert.ok(new Set(bends.map(event => event.value)).size > 1);
});

test('AlphaTab shortens muted notes and reduces ghost-note velocity', () => {
    function firstNoteOn(effect) {
        const loaded = score();
        const note = loaded.tracks[0].staves[0].bars[0].voices[0].beats[0].notes[0];
        note[effect] = true;
        const file = new alphaTab.midi.MidiFile();
        new alphaTab.midi.MidiFileGenerator(loaded, new alphaTab.Settings(),
            new alphaTab.midi.AlphaSynthMidiFileHandler(file)).generate();
        return file.events.find(event => event.type === 144 && event.noteKey === 41);
    }
    const normal = firstNoteOn('isMuted');
    assert.ok(firstNoteOn('isPalmMute').tick < normal.tick);
    assert.ok(firstNoteOn('isDead').tick < firstNoteOn('isPalmMute').tick);
    assert.ok(firstNoteOn('isGhost').noteVelocity < normal.noteVelocity);
});

test('both local soundfonts load in the installed AlphaSynth', () => {
    const event = { on: () => {} };
    const output = { sampleRate: 44100, ready: event, sampleRequest: event, samplesPlayed: event, open() {} };
    const synth = new alphaTab.synth.AlphaSynth(output);
    const failures = [];
    synth.soundFontLoadFailed.on(error => failures.push(error));
    synth.loadSoundFont(fs.readFileSync(new URL('lib/alphatab/soundfont/sonivox.sf2', root)), false);
    synth.loadSoundFont(fs.readFileSync(new URL('lib/alphatab/soundfont/studio.sf2', root)), true);
    assert.equal(synth.isSoundFontLoaded, true);
    assert.deepEqual(failures, []);
});

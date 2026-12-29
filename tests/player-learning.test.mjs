import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';
import {
    analyzeStructure, buildLearningRoute, getFretboard, getTrackEvents, NoteAttackGate, PitchDetector, seedRepertoireSections
} from '../src/VoidGuitar.UI/wwwroot/js/player-learning.js';
import * as alphaTab from '../src/VoidGuitar.UI/wwwroot/lib/alphatab/alphaTab.core.min.mjs';
import { createPlayerSound } from '../src/VoidGuitar.UI/wwwroot/js/player-sound.js';

const fixtures = JSON.parse((await readFile(new URL('./player-learning-signals.json', import.meta.url), 'utf8')).replace(/^\uFEFF/, ''));

function frameFor(midi) {
    const bytes = Buffer.from(fixtures.find(item => item.midi === midi).samples, 'base64');
    const samples = new Float32Array(bytes.length / 2);
    for (let index = 0; index < samples.length; index++) {
        samples[index] = bytes.readInt16LE(index * 2) / 32767;
    }
    return samples;
}

function makeScore(pitches) {
    const masterBars = pitches.map((_, index) => ({ start: index * 3840 }));
    const bars = pitches.map((pitch, index) => ({
        masterBar: masterBars[index],
        voices: [{ beats: [{
            playbackStart: 0,
            playbackDuration: 960,
            notes: pitch === null ? [] : [{ realValue: pitch }]
        }] }]
    }));
    const staff = { tuning: [64, 59, 55, 50, 45, 40], capo: 0, bars };
    return { masterBars, tracks: [{ staves: [staff] }] };
}

test('detects GuitarSignalSynthesizer notes, silence and wrong notes', () => {
    const detector = new PitchDetector(48000);
    for (const fixture of fixtures) {
        const frame = detector.detect(frameFor(fixture.midi));
        assert.equal(frame.midi, fixture.midi);
        assert.ok(frame.confidence >= 0.8);
    }
    const silence = detector.detect(new Float32Array(4096));
    assert.equal(silence.midi, null);
    const gate = new NoteAttackGate();
    const wrong = detector.detect(frameFor(38));
    assert.equal(gate.accept(wrong, 40), false);
    assert.equal(gate.accept(wrong, 40), false);
    assert.equal(gate.accept(silence, 40), false);
    const right = detector.detect(frameFor(40));
    assert.equal(gate.accept(right, 40), false);
    assert.equal(gate.accept(right, 40), true);
    assert.equal(gate.accept(right, 40), false);
    assert.equal(gate.accept(silence, 40), false);
    assert.equal(gate.accept(right, 40), false);
    assert.equal(gate.accept(right, 40), true);
});

test('open strings agree across imported tablature, MIDI, fretboard and input detector', async () => {
    const bytes = await readFile(new URL('../src/VoidGuitar.UI/wwwroot/samples/chromatic-warmup-etude.musicxml', import.meta.url));
    const detector = new PitchDetector(48000);
    for (const [tuning, capo, pitches] of [
        ['standard',0,[40,45]], ['drop-d',0,[38,45]], ['drop-d',2,[40]], ['b7',0,[35]]
    ]) {
        const score = alphaTab.importer.ScoreLoader.loadScoreFromBytes(new Uint8Array(bytes));
        const track = score.tracks[0];
        const staff = track.staves[0];
        if (tuning === 'b7') staff.stringTuning.tunings.push(35);
        const sound = createPlayerSound({
            score, tickPosition:0, render() {}, loadMidiForScore() { this.ready(); },
            midiLoaded:{ on(callback) { callbackRef = callback; return () => {}; } },
            ready() { callbackRef(); }, changeTrackVolume() {}, changeTrackMute() {}, changeTrackSolo() {}
        });
        let callbackRef;
        sound.refresh();
        const beats = staff.bars[0].voices[0].beats;
        pitches.forEach((_,i) => Object.assign(beats[i].notes[0],{string:i+1,fret:0}));
        assert.ok(sound.setTuning(0,tuning,{capo}));
        const midi = new alphaTab.midi.MidiFile();
        new alphaTab.midi.MidiFileGenerator(score,new alphaTab.Settings(),
            new alphaTab.midi.AlphaSynthMidiFileHandler(midi)).generate();
        const notes = midi.events.filter(e => e.type === 144);
        pitches.forEach((pitch,i) => {
            const board = getFretboard(track,beats[i].absolutePlaybackStart);
            assert.equal(board.positions[0].midi,pitch);
            assert.equal(notes[i].noteKey,pitch);
            assert.equal(detector.detect(frameFor(pitch)).midi,pitch);
        });
        sound.dispose();
    }
});

test('uses the selected tuning and capo for suggested positions and respects rests', () => {
    const score = makeScore([40, null]);
    const track = score.tracks[0];
    track.staves[0].tuning = [64, 59, 55, 50, 45, 38, 35];
    track.staves[0].capo = 2;
    const events = getTrackEvents(track);
    assert.deepEqual(getFretboard(track, 0, events).positions, [{ string: 2, fret: 0, midi: 40, suggested: true }]);
    assert.deepEqual(getFretboard(track, 960, events).positions, []);
    track.staves[0].bars[0].voices[0].beats[0].notes[0] = { realValue: 37, string: 1, fret: 0 };
    assert.equal(getFretboard(track, 0).positions[0].suggested, false);
});

test('skips empty introductions, groups repeats, preserves variants and progress', () => {
    const score = makeScore([null, 40, 45, 40, 45, 50, 55]);
    const sections = analyzeStructure(score, 0);
    assert.equal(sections[0].startBar, 1);
    assert.equal(sections[0].endBar, 2);
    assert.deepEqual(sections[0].occurrences, [{ startBar: 1, endBar: 2 }, { startBar: 3, endBar: 4 }]);
    sections[0].completed = true;
    const restored = analyzeStructure(score, 0, sections);
    assert.equal(restored[0].id, sections[0].id);
    assert.equal(restored[0].completed, true);
    assert.equal(buildLearningRoute(restored).at(-1).kind, 'memory');
    const variants = makeScore([40, 45, 50, 55, 40, 45, 50, 60]);
    const result = analyzeStructure(variants, 0);
    assert.equal(result.length, 2);
    assert.equal(result[1].kind, 'variant');
});

test('maps actual AlphaTab repeat ticks to the original notes', async () => {
    const bytes = await readFile(new URL('../src/VoidGuitar.UI/wwwroot/samples/chromatic-warmup-etude.musicxml', import.meta.url));
    const score = alphaTab.importer.ScoreLoader.loadScoreFromBytes(new Uint8Array(bytes));
    score.masterBars[0].isRepeatStart = true;
    score.masterBars[1].repeatCount = 2;
    score.rebuildRepeatGroups();
    const generator = new alphaTab.midi.MidiFileGenerator(score, new alphaTab.Settings(),
        new alphaTab.midi.AlphaSynthMidiFileHandler(new alphaTab.midi.MidiFile()));
    generator.generate();
    const cache = generator.tickLookup;
    assert.deepEqual(cache.masterBars.slice(0, 5).map(item => item.masterBar.index), [0, 1, 0, 1, 2]);
    const events = getTrackEvents(score.tracks[0], cache);
    const original = events.filter(event => event.tick < cache.masterBars[2].start);
    const repeated = events.filter(event => event.tick >= cache.masterBars[2].start && event.tick < cache.masterBars[4].start);
    assert.deepEqual(repeated.map(event => event.notes.map(note => note.midi)), original.map(event => event.notes.map(note => note.midi)));
    assert.deepEqual(getFretboard(score.tracks[0], repeated[0].tick, events).positions,
        getFretboard(score.tracks[0], original[0].tick, events).positions);
});

test('preserves T5 identifiers and manual ranges when seeding and reanalyzing', () => {
    const score = makeScore([40, 45, 50, 55, 60, 65]);
    const seeds = [
        { id: 'existing-id', name: 'Фраза 1', startBar: 1, endBar: 4 },
        { id: 'manual-id', name: 'Сложный переход', startBar: 5, endBar: 6, masteryScore: 1 }
    ];
    const sections = seedRepertoireSections(score, 0, analyzeStructure(score, 0), seeds);
    assert.equal(sections[0].id, 'existing-id');
    assert.equal(sections[1].id, 'manual-id');
    assert.equal(sections[1].completed, true);
    const previous = sections.map(section => ({ ...section, startBar: section.startBar + 1, endBar: section.endBar + 1 }));
    const restored = seedRepertoireSections(score, 0, analyzeStructure(score, 0, sections), previous);
    assert.equal(restored.find(section => section.id === 'manual-id').startBar, 4);
    assert.equal(restored.find(section => section.id === 'manual-id').completed, true);
});

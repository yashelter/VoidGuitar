import test from 'node:test';
import assert from 'node:assert/strict';
import { midi, model } from '../src/VoidGuitar.UI/wwwroot/lib/alphatab/alphaTab.core.min.mjs';
import { shapePicking, softenChords, loadPickedMidi } from '../src/VoidGuitar.UI/wwwroot/js/player-picking.js';

function strokes(mode, authored = false) {
    const beats = [0, 480, 960, 1440].map(playbackStart => ({
        playbackStart, playbackDuration: playbackStart === 1440 ? 960 : 480,
        notes: [{ string: 1, fret: 0, realValue: 38, isPalmMute: authored && playbackStart === 480 }]
    }));
    beats.forEach((beat, i) => {
        beat.previousBeat = beats[i - 1];
        beat.nextBeat = beats[i + 1];
    });
    const track = { index: 0, staves: [{ tuning: [64, 59, 55, 50, 45, 38], capo: 0,
        bars: [{ voices: [{ beats }] }] }] };
    const events = beats.map(beat => ({ type: midi.MidiEventType.NoteOn, track: 0,
        tick: beat.playbackStart + 120, noteKey: 38, noteVelocity: 95 }));
    events.push({ ...events[0], track: 1 });
    const before = structuredClone(events);
    shapePicking({ events, tickShift: 120 }, { masterBars: [{ start: 0, masterBar: { index: 0 } }] }, track, mode);
    assert.deepEqual(events.map((e, i) => ({ ...e, noteVelocity: before[i].noteVelocity })), before);
    assert.equal(events.pop().noteVelocity, 95);
    return events.map(e => e.noteVelocity % 16);
}

test('Drop D repeats alternate attacks and preserve the long note', () => {
    assert.deepEqual(strokes('auto'), [1, 4, 6, 9]);
    assert.deepEqual(strokes('written'), [9, 12, 14, 9]);
    assert.deepEqual(strokes('auto', true), [9, 4, 14, 9]);
    assert.deepEqual(strokes('tight', true), [1, 4, 6, 9]);
});

test('DI strokes respect written direction, alternate fast attacks and reset after rests', () => {
    const beats = [0, 480, 960, 1440, 2400].map((playbackStart, i) => ({
        playbackStart, playbackDuration:480,
        pickStroke: i === 2 ? model.PickStroke.Up : model.PickStroke.None,
        notes: [38, 45].map(realValue => ({ realValue, isPalmMute:i < 2 }))
    }));
    const track = { index:0, staves:[{ tuning:[45,38], capo:0, bars:[{ voices:[{ beats }] }] }] };
    const events = beats.flatMap(beat => beat.notes.map(note => ({
        type:midi.MidiEventType.NoteOn, track:0, tick:beat.playbackStart, noteKey:note.realValue, noteVelocity:95
    })));
    shapePicking({ events }, { masterBars:[{ start:0, masterBar:{ index:0 } }] }, track, 'auto', true);
    assert.deepEqual(events.map(event => event.noteVelocity % 8), [1,1,3,3,7,7,5,5,5,5]);
    const singles = events.filter(event => event.noteKey === 38).map(event => ({ ...event, noteVelocity:95 }));
    shapePicking({ events:singles }, { masterBars:[{ start:0, masterBar:{ index:0 } }] }, track, 'auto', true);
    const power = notes => notes.reduce((sum, e) => sum + e.noteVelocity ** 2, 0);
    assert.ok(power(events) < power(singles) * 1.25);
    // Offbeat single palm mutes are deliberately softer than chord attacks.
    assert.ok(singles.slice(2).every((event, i) => event.noteVelocity >= events[(i+2)*2].noteVelocity));
    assert.ok(singles[0].noteVelocity > events[0].noteVelocity);
    assert.ok(singles[0].noteVelocity > singles[1].noteVelocity);
});

test('repeated written downstrokes vary the take without disturbing timing or direction', () => {
    const beats = Array.from({length:10}, (_, i) => ({
        playbackStart:480*i, playbackDuration:480, pickStroke:model.PickStroke.Down,
        notes:[{realValue:38, isPalmMute:true}]
    }));
    const track = {index:0, staves:[{tuning:[38], capo:0, bars:[{voices:[{beats}]}]}]};
    const render = () => {
        const events = beats.map(beat => ({type:midi.MidiEventType.NoteOn, track:0,
            tick:beat.playbackStart, noteKey:38, noteVelocity:95}));
        shapePicking({events}, {masterBars:[{start:0, masterBar:{index:0}}]}, track, 'auto', true);
        assert.ok(events.every((e, i) => e.tick === beats[i].playbackStart && e.noteVelocity % 8 === 1));
        return events.map(e => e.noteVelocity);
    };
    const hits = render();
    assert.deepEqual(hits, render());
    assert.equal(new Set(hits.map(v => v % 16)).size, 2);
    assert.ok(hits.slice(1).every((v, i) => v % 16 !== hits[i] % 16));
    assert.ok(new Set(hits).size >= 4);
});

test('failed MIDI generation restores the synth loader', () => {
    const loadMidiFile = () => {};
    const player = { loadMidiFile };
    assert.throws(() => loadPickedMidi({ player, loadMidiForScore() { throw Error('failed'); } }, [{}]), /failed/);
    assert.equal(player.loadMidiFile, loadMidiFile);
});

test('softenChords rolls simultaneous acoustic chord strings and tames 5-string velocity', () => {
    const notes = [48, 55, 60, 64, 67].map(realValue => ({ realValue, isTieOrigin: true, isTieDestination: false }));
    const track = {
        index: 0, isPercussion: false,
        staves: [{ bars: [{ voices: [{ beats: [{ playbackStart: 2640, playbackDuration: 240, brushType: 0, notes }] }] }] }]
    };
    const events = [
        ...notes.map(n => ({ type: midi.MidiEventType.NoteOn, track: 0, tick: 2640, noteKey: n.realValue, noteVelocity: 95 })),
        ...notes.map(n => ({ type: midi.MidiEventType.NoteOff, track: 0, tick: 5760, noteKey: n.realValue, noteVelocity: 95 }))
    ];
    softenChords({ events }, { masterBars: [{ start: 0, masterBar: { index: 0 } }] }, track);
    const ons = events.filter(e => e.type === midi.MidiEventType.NoteOn);
    assert.deepEqual(ons.map(e => e.noteKey), [48, 55, 60, 64, 67]);
    assert.ok(ons.every((e, i) => i === 0 ? e.tick === 2640 : e.tick > ons[i - 1].tick));
    assert.ok(ons.every(e => e.noteVelocity < 90));
    assert.ok(events.every((e, i) => i === 0 || e.tick >= events[i - 1].tick));
});

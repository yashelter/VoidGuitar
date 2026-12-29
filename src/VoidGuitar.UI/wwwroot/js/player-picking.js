import { midi, model } from '../lib/alphatab/alphaTab.core.min.mjs';

const EIGHTH = 480;
const FORCE = [0, -1, 1, -2, 0, 1, -1, 2, -1, 0, 1];
const PICK_ORDER = [0, 1, 2, 0, 2, 1, 0, 2, 1, 2, 0, 1];
const LAYERS = [1, 4, 6, 9, 12, 14];

// Each 16-velocity band of electric-pick.sf2 has three muted and three open
// recordings. Stay near the original dynamic, including ghost notes and accents.
function velocity(value, variant, damped) {
    const layer = LAYERS[variant + (damped ? 0 : 3)];
    const band = Math.max(0, Math.min(7, Math.round((value - layer - (damped ? 5 : 0)) / 16)));
    return band * 16 + layer;
}

function isChug(beat, bass) {
    if (beat.playbackDuration > EIGHTH || beat.isLetRing || beat.notes.length > 3 ||
        beat.notes.some(n => n.isTieOrigin || n.isTieDestination || n.hasBend || n.isHammerPullOrigin)) return false;
    const low = beat.notes.find(n => n.string === 1 && n.fret <= 3 && n.realValue <= bass + 3);
    if (!low) return false;
    return [beat.previousBeat, beat.nextBeat].some(other =>
        other?.notes.some(note => note.string === low.string && note.fret === low.fret));
}

export function shapePicking(file, cache, track, mode, di = false, live = false) {
    const attacks = new Map();
    const directions = new Map();
    const authored = track.staves.some(staff => staff.bars.some(bar =>
        bar.voices.some(voice => voice.beats.some(beat => beat.notes.some(note => note.isPalmMute)))));
    for (const staff of track.staves) {
        const bass = staff.tuning.at(-1) + staff.capo;
        for (const playback of cache.masterBars) {
            const bar = staff.bars[playback.masterBar.index];
            if (!bar) continue;
            for (const voice of bar.voices) {
                for (const beat of voice.beats) {
                    if (!beat.notes.length) continue;
                    const tick = playback.start + beat.playbackStart + (file.tickShift || 0);
                    if (beat.pickStroke) directions.set(tick, beat.pickStroke);
                    const infer = mode === 'auto' && !authored && isChug(beat, bass);
                    for (const note of beat.notes) {
                        if (note.isTieDestination) continue;
                        const muted = note.isDead || note.isPalmMute || infer ||
                            (mode === 'tight' && !note.isTieOrigin && !beat.isLetRing && beat.playbackDuration <= EIGHTH);
                        attacks.set(tick * 128 + note.realValue, muted);
                    }
                }
            }
        }
    }

    let previousTick = -1;
    let stroke = -1;
    let up = false;
    const voices = new Map();
    const repetitions = new Map();
    if (di) {
        for (const event of file.events) {
            if (event.track === track.index && event.type === midi.MidiEventType.NoteOn && event.noteVelocity) {
                voices.set(event.tick, (voices.get(event.tick) || 0) + 1);
            }
        }
    }
    for (const event of file.events) {
        if (event.track !== track.index || event.type !== midi.MidiEventType.NoteOn || !event.noteVelocity) continue;
        if (event.tick !== previousTick) {
            const direction = directions.get(event.tick);
            up = direction ? direction === model.PickStroke.Up :
                previousTick >= 0 && event.tick - previousTick <= EIGHTH && !up;
            previousTick = event.tick;
            stroke++;
        }
        const muted = attacks.get(event.tick * 128 + event.noteKey) ?? false;
        const variant = PICK_ORDER[stroke % PICK_ORDER.length];
        if (di) {
            const layer = (muted ? 1 : 5) + (up ? 2 : 0);
            // Compensate for summed strings without changing the articulation bits.
            const count = voices.get(event.tick);
            const chord = count > 1 ? Math.min(8, count + 2 + (muted && !up ? 2 : 0) +
                (muted && count >= 3 ? 1 : 0)) : 0;
            const phase = (event.tick - (file.tickShift || 0)) % (4 * EIGHTH);
            const accent = muted && count === 1 && event.noteVelocity >= 90
                ? (phase === 0 ? 3 : phase === 2 * EIGHTH ? 1 : -5) : 0;
            const key = event.noteKey * 8 + layer;
            const repeat = repetitions.get(key) || 0;
            repetitions.set(key, repeat + 1);
            // Vary the force of successive strokes on the same string, keeping
            // the written dynamics and identical timing on every loop.
            const variation = count === 1 && event.noteVelocity >= 75 ? FORCE[repeat % FORCE.length] : 0;
            // The common preamp compresses chord peaks and needs more input
            // from the second stroke of a muted pair.
            const boost = live && muted && count === 1 && up ? 3 : 0;
            const target = Math.round((event.noteVelocity - layer - (up ? 3 : 0)) / 8) - chord + accent + variation + boost;
            let band = Math.max(0, Math.min(15, target));
            if (count === 1 && event.noteVelocity >= 75 && (muted || event.noteKey <= 45) && band % 2 === repeat % 2) {
                band += band === 0 || (band < 15 && variation > 0) ? 1 : -1;
            }
            event.noteVelocity = band * 8 + layer;
        } else {
            event.noteVelocity = velocity(event.noteVelocity, variant, muted);
        }
    }
}

export function softenChords(file, cache, track) {
    if (track.isPercussion || !cache?.masterBars?.length) return;
    const shift = file.tickShift || 0;
    const chordInfo = new Map();
    for (const staff of track.staves) {
        for (const playback of cache.masterBars) {
            const bar = staff.bars[playback.masterBar.index];
            if (!bar) continue;
            for (const voice of bar.voices) {
                for (const beat of voice.beats) {
                    if (beat.brushType) continue;
                    const attacking = beat.notes.filter(n => !n.isTieDestination);
                    if (attacking.length < 3) continue;
                    const tick = playback.start + beat.playbackStart + shift;
                    const tied = attacking.some(n => n.isTieOrigin);
                    const span = tied ? Math.max(beat.playbackDuration, EIGHTH * 2) : beat.playbackDuration;
                    chordInfo.set(tick, {
                        up: beat.pickStroke === model.PickStroke.Up,
                        span,
                        tied
                    });
                }
            }
        }
    }
    if (!chordInfo.size) return;

    const noteOnsByTick = new Map();
    const noteOffTick = new Map();
    for (const event of file.events) {
        if (event.track !== track.index) continue;
        if (event.type === midi.MidiEventType.NoteOn && event.noteVelocity > 0) {
            if (chordInfo.has(event.tick)) {
                let list = noteOnsByTick.get(event.tick);
                if (!list) {
                    list = [];
                    noteOnsByTick.set(event.tick, list);
                }
                list.push(event);
            }
        } else if (event.type === midi.MidiEventType.NoteOff) {
            const key = event.noteKey;
            let list = noteOffTick.get(key);
            if (!list) {
                list = [];
                noteOffTick.set(key, list);
            }
            list.push(event.tick);
        }
    }

    let moved = false;
    for (const [tick, events] of noteOnsByTick) {
        if (events.length < 3) continue;
        const info = chordInfo.get(tick);
        // Natural guitar roll: ~10–14 ms between strings at 120 BPM, gentler on tied chords.
        const maxStep = info.tied ? 24 : 18;
        const step = Math.min(maxStep, Math.max(6, Math.floor(info.span / (events.length * 3))));
        events.sort((a, b) => info.up ? b.noteKey - a.noteKey : a.noteKey - b.noteKey);
        // Prevent 4-6 simultaneous strings from summing into a harsh percussive slap.
        const chordScale = events.length >= 5 ? 0.78 : events.length === 4 ? 0.85 : 0.91;
        events.forEach((event, index) => {
            const offset = index * step;
            const offs = noteOffTick.get(event.noteKey);
            const nextOff = offs?.find(t => t > tick);
            const safeOffset = nextOff !== undefined ? Math.min(offset, Math.max(0, nextOff - tick - 2)) : offset;
            if (safeOffset > 0) {
                event.tick = tick + safeOffset;
                moved = true;
            }
            const voiceShape = 0.92 + 0.10 * (index / Math.max(1, events.length - 1));
            event.noteVelocity = Math.max(1, Math.min(127, Math.round(event.noteVelocity * chordScale * voiceShape)));
        });
    }

    if (moved) {
        file.events.sort((a, b) => a.tick - b.tick);
    }
}

// AlphaTab builds its repeat-aware tick cache inside loadMidiForScore. Apply
// the layers at the handoff to this player's synth, before worker serialization.
export function loadPickedMidi(api, tracks) {
    const player = api.player;
    if (!tracks.length || !player?.loadMidiFile) {
        api.loadMidiForScore();
        return;
    }
    const load = player.loadMidiFile;
    player.loadMidiFile = function(file) {
        for (const item of tracks) {
            if (item.soften) softenChords(file, api.tickCache, item.track);
            else shapePicking(file, api.tickCache, item.track, item.mode, item.di, item.live);
        }
        return load.call(this, file);
    };
    try {
        api.loadMidiForScore();
    } finally {
        player.loadMidiFile = load;
    }
}

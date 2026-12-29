export function percent(value) {
    const number = Number(value);
    return Number.isFinite(number) ? Math.max(25, Math.min(150, Math.round(number))) : 100;
}

export function bpm(tempo, speed) {
    return Math.round(tempo * Math.max(25, Math.min(150, speed))) / 100;
}

export function practiceSpeed(tempo, speed, change, target) {
    const next = percent(speed + change * 100 / tempo);
    return change > 0 ? Math.max(speed, Math.min(next, percent(target))) : next;
}

// Playback order includes repeated bars and alternate endings.
export function locate(bars, tick) {
    let low = 0;
    let high = bars.length;
    while (low + 1 < high) {
        const mid = (low + high) >>> 1;
        if (bars[mid].start <= tick) low = mid;
        else high = mid;
    }
    return bars[low];
}

export function rangeFor(bars, first, last) {
    const start = bars.findIndex(bar => bar.masterBar.index === first);
    const end = bars.find((bar, index) => index >= start && bar.masterBar.index === last);
    if (start < 0 || !end) return null;
    return { startTick: bars[start].start, endTick: end.end - 1 };
}

export function hasNotes(track, index) {
    return track.staves.some(staff => staff.bars[index]?.voices.some(voice =>
        voice.beats.some(beat => beat.notes.some(note => !note.isTieDestination))));
}

export function playableRange(bars, range, audible) {
    return bars.some(bar => bar.start >= range.startTick && bar.start <= range.endTick &&
        audible(bar.masterBar.index));
}

export function resumeTick(bars, tick, range, audible) {
    const first = range?.startTick ?? 0;
    const last = range?.endTick ?? bars.at(-1).end - 1;
    if (tick < first || tick > last) tick = first;
    if (audible(locate(bars, tick).masterBar.index)) return tick;
    const next = bars.find(bar => bar.start > tick && bar.start <= last && audible(bar.masterBar.index));
    return next?.start ?? bars.find(bar => bar.start >= first && bar.start <= last &&
        audible(bar.masterBar.index))?.start ?? tick;
}

// AlphaTab uses 960 ticks per quarter note. Keep the written order of the
// selection even when the score contains repeat signs or alternate endings.
const QUARTER = 960

// Keep engraved beats fixed and interpolate subdivisions without their own glyph.
export function gridPositions(anchors,width) {
    const positions = [...anchors,width]
    if (!Number.isFinite(positions[0])) positions[0] = width / (2 * anchors.length)
    let start = 0
    for (let end=1;end<positions.length;end++) {
        if (!Number.isFinite(positions[end])) continue
        const step = (positions[end]-positions[start])/(end-start)
        for (let i=start+1;i<end;i++) positions[i] = positions[start]+step*(i-start)
        start = end
    }
    return positions
}

export function measure(bar, tempo, graceNone) {
    const master = bar.masterBar
    const beats = master.timeSignatureNumerator
    const unit = master.timeSignatureDenominator
    const ticks = QUARTER * 4 / unit
    const meter = beats + '/' + unit
    const starts = new Set()
    for (const voice of bar.voices) {
        for (const beat of voice.beats) {
            if (beat.graceType !== graceNone || !beat.notes.some(note => !note.isTieDestination)) continue
            starts.add(beat.displayStart)
        }
    }
    const positions = [...starts].sort((a,b) => a-b)
    const divisions = unit === 8 ? [2,3,4,6] : [4,3,6,8,12]
    const split = divisions.find(n => beats*n <= 48 && positions.every(p =>
        p >= 0 && p < ticks*beats && Math.abs(p-Math.round(p*n/ticks)*ticks/n) < 1))
    if (!split || master.isAnacrusis || ![2,4,8].includes(unit)) {
        return { meter, tempo, error:true, hits:[], split:4, slots:16 }
    }
    const hits = positions.map(p => Math.round(p*split/ticks))
    return { meter, tempo, hits, split, slots:beats*split, ticksPerSlot:ticks/split }
}

export function timeline(phrase, bpm) {
    let duration = 0
    const pages = phrase.map(bar => {
        const tempo = bpm * bar.tempo / phrase[0].tempo
        const step = 60 / tempo * bar.ticksPerSlot / QUARTER
        const start = duration
        duration += bar.slots * step
        return {start, end:duration, step, tempo}
    })
    return {pages, duration}
}

export function nearest(targets, time) {
    let match = null
    let best = Infinity
    for (let i=targets.length-1;i>=0;i--) {
        const target = targets[i]
        if (time-target.t > .13) break
        const distance = Math.abs(time-target.t)
        if (target.delta == null && distance <= target.window && distance < best) {
            match = target
            best = distance
        }
    }
    return match
}

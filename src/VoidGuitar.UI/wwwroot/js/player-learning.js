const MAX_FRETS = 24;
const PHRASE_BARS = 4;
const MIN_FREQUENCY = 55;
const MAX_FREQUENCY = 1400;
const MIN_RMS = 0.008;
const INPUT_SETTLE_MS = 350;
const FRAME_INTERVAL_MS = 45;
const NOTE_NAMES = ['До', 'До♯', 'Ре', 'Ре♯', 'Ми', 'Фа', 'Фа♯', 'Соль', 'Соль♯', 'Ля', 'Ля♯', 'Си'];

function noteName(midi) {
    return Number.isFinite(midi) ? NOTE_NAMES[((midi % 12) + 12) % 12] + (Math.floor(midi / 12) - 1) : '—';
}

function hash(value) {
    let result = 2166136261;
    for (let i = 0; i < value.length; i++) {
        result = Math.imul(result ^ value.charCodeAt(i), 16777619);
    }
    return (result >>> 0).toString(36);
}

function getStaff(track) {
    return track?.staves?.find(staff => staff.isStringed || staff.tuning?.length) ?? track?.staves?.[0];
}

function barBeats(bar) {
    return (bar?.voices ?? []).flatMap(voice => voice.beats ?? []);
}

function beatStart(beat, bar) {
    return Number.isFinite(beat.absolutePlaybackStart) ? beat.absolutePlaybackStart
        : (bar?.masterBar?.start ?? 0) + (beat.playbackStart ?? beat.displayStart ?? 0);
}

function soundingNotes(beat) {
    return (beat.notes ?? []).filter(note => !note.isTieDestination && !note.isDead && Number.isFinite(note.realValue));
}

function noteEnd(note, tick, beat) {
    let end = tick + (beat.playbackDuration || beat.displayDuration || 1);
    let tied = note.tieDestination;
    const visited = new Set([note]);
    while (tied?.beat && !visited.has(tied)) {
        visited.add(tied);
        end = Math.max(end, (tied.beat.absolutePlaybackStart ?? end) + (tied.beat.playbackDuration || 1));
        tied = tied.tieDestination;
    }
    return end;
}

function hasFret(note, stringCount) {
    return Number.isInteger(note.string) && note.string >= 1 && note.string <= stringCount
        && Number.isInteger(note.fret) && note.fret >= 0 && note.fret <= MAX_FRETS;
}

export function getTrackEvents(track, tickCache) {
    const staff = getStaff(track);
    if (!staff) {
        return [];
    }
    const events = new Map();
    const playbackBars = tickCache?.masterBars?.length
        ? tickCache.masterBars.map(item => ({ bar: staff.bars[item.masterBar.index], offset: item.start - item.masterBar.start }))
        : (staff.bars ?? []).map(bar => ({ bar, offset: 0 }));
    for (const { bar, offset } of playbackBars) {
        if (!bar) {
            continue;
        }
        for (const beat of barBeats(bar)) {
            const notes = soundingNotes(beat);
            if (!notes.length) {
                continue;
            }
            const originalTick = beatStart(beat, bar);
            const tick = originalTick + offset;
            const event = events.get(tick) ?? { tick, notes: [] };
            event.notes.push(...notes.map(note => ({
                midi: note.realValue,
                string: Number.isFinite(note.string) ? note.string : null,
                fret: Number.isFinite(note.fret) ? note.fret : null,
                endTick: noteEnd(note, originalTick, beat) + offset
            })));
            events.set(tick, event);
        }
    }
    return [...events.values()].sort((a, b) => a.tick - b.tick);
}

export function getFretboard(track, tick, events = getTrackEvents(track)) {
    const staff = getStaff(track);
    const tuning = staff?.tuning ?? staff?.stringTuning?.tunings ?? [];
    const capo = staff?.capo ?? 0;
    const notes = events.filter(event => event.tick <= tick)
        .flatMap(event => event.notes.filter(note => note.endTick > tick));
    const used = new Set();
    const positions = [];
    for (const note of notes) {
        const string = note.string;
        const fret = note.fret;
        if (hasFret(note, tuning.length)) {
            positions.push({ string, fret, midi: note.midi, suggested: false });
            used.add(string);
        }
    }
    for (const note of notes) {
        if (hasFret(note, tuning.length)) {
            continue;
        }
        let best = null;
        for (let string = 1; string <= tuning.length; string++) {
            const fret = note.midi - tuning[tuning.length - string] - capo;
            if (!used.has(string) && fret >= 0 && fret <= MAX_FRETS && (!best || fret < best.fret)) {
                best = { string, fret, midi: note.midi, suggested: true };
            }
        }
        if (best) {
            positions.push(best);
            used.add(best.string);
        }
    }
    return { tuning: [...tuning], capo, positions };
}

function barSignature(bar) {
    const beats = barBeats(bar).map(beat => {
        const pitches = soundingNotes(beat).map(note => note.realValue).sort((a, b) => a - b);
        return pitches.length ? [beat.playbackStart ?? beat.displayStart ?? 0, beat.playbackDuration ?? beat.displayDuration ?? 0, pitches] : null;
    }).filter(Boolean).sort((a, b) => a[0] - b[0] || JSON.stringify(a[2]).localeCompare(JSON.stringify(b[2])));
    return JSON.stringify(beats);
}

function sectionId(signature) {
    return 'phrase-' + hash(signature);
}

export function analyzeStructure(score, trackIndex, previous = []) {
    const bars = getStaff(score?.tracks?.[trackIndex])?.bars ?? [];
    const masterBars = score?.masterBars ?? [];
    const signatures = bars.map(barSignature);
    const phrases = [];
    let start = -1;
    let targetLength = PHRASE_BARS;
    function isBoundary(index) {
        const master = masterBars[index];
        return Boolean(master?.section || master?.isRepeatStart || master?.alternateEndings || masterBars[index - 1]?.repeatCount);
    }
    function repeatedLength(index) {
        for (const phrase of phrases) {
            const length = phrase.endBar - phrase.startBar + 1;
            if (index + length <= signatures.length && signatures.slice(index, index + length).join('|') === phrase.signature
                && !Array.from({ length: length - 1 }, (_, offset) => index + offset + 1).some(isBoundary)) {
                return length;
            }
        }
        for (let length = 1; length <= PHRASE_BARS && index + 2 * length <= signatures.length; length++) {
            let matches = true;
            for (let offset = 0; offset < length * 2; offset++) {
                if ((offset > 0 && isBoundary(index + offset)) || signatures[index + offset] === '[]'
                    || signatures[index + offset] !== signatures[index + offset % length]) {
                    matches = false;
                    break;
                }
            }
            if (matches) {
                return length;
            }
        }
        return PHRASE_BARS;
    }
    function finish(end) {
        if (start < 0) {
            return;
        }
        const signature = signatures.slice(start, end + 1).join('|');
        phrases.push({ startBar: start, endBar: end, signature });
        start = -1;
    }
    for (let index = 0; index < bars.length; index++) {
        const master = masterBars[index];
        const empty = signatures[index] === '[]';
        if (start >= 0 && (empty || isBoundary(index) || index - start >= targetLength)) {
            finish(index - 1);
        }
        if (!empty && start < 0) {
            start = index;
            targetLength = repeatedLength(index);
        }
        if (start >= 0 && master?.repeatCount) {
            finish(index);
        }
    }
    finish(bars.length - 1);
    const sections = [];
    for (const phrase of phrases) {
        const existing = sections.find(section => section.signature === phrase.signature);
        const occurrence = { startBar: phrase.startBar, endBar: phrase.endBar };
        if (existing) {
            existing.occurrences.push(occurrence);
            continue;
        }
        const prior = previous.find(section => section.signature === phrase.signature || section.id === sectionId(phrase.signature))
            ?? previous.find(section => section.startBar === phrase.startBar && section.endBar === phrase.endBar);
        const marker = masterBars[phrase.startBar]?.section;
        const prefix = sections.find(section => {
            const a = section.signature.split('|');
            const b = phrase.signature.split('|');
            return a.length > 1 && b.length > 1 && a[0] === b[0] && a[a.length - 1] !== b[b.length - 1];
        });
        sections.push({
            id: prior?.id ?? sectionId(phrase.signature),
            name: prior?.name ?? marker?.text ?? (prefix ? 'Вариант ' : 'Фраза ') + (sections.length + 1),
            startBar: phrase.startBar,
            endBar: phrase.endBar,
            occurrences: [occurrence],
            signature: phrase.signature,
            kind: prefix ? 'variant' : 'phrase',
            manual: prior?.manual ?? false,
            completed: prior?.completed ?? false
        });
    }
    return sections;
}

export function seedRepertoireSections(score, trackIndex, sections, repertoire) {
    const bars = getStaff(score?.tracks?.[trackIndex])?.bars ?? [];
    const seeds = (repertoire ?? []).map(item => ({
        id: item.id,
        name: item.name,
        startBar: item.startBar - 1,
        endBar: item.endBar - 1,
        masteryScore: item.masteryScore ?? 0,
        lastPracticedAtUtc: item.lastPracticedAtUtc,
        manual: item.manual,
        completed: item.completed,
        occurrences: item.occurrences
    })).filter(item => item.id && Number.isInteger(item.startBar) && Number.isInteger(item.endBar)
        && item.startBar >= 0 && item.startBar <= item.endBar && item.endBar < bars.length);
    const manual = seeds.filter(item => item.manual ?? (!/^Фраза \d+$/.test(item.name ?? '')
        || item.startBar % PHRASE_BARS !== 0
        || item.endBar !== Math.min(item.startBar + PHRASE_BARS - 1, bars.length - 1)
        || item.masteryScore > 0 || item.lastPracticedAtUtc));
    const result = manual.map(item => ({
        ...item,
        signature: bars.slice(item.startBar, item.endBar + 1).map(barSignature).join('|'),
        occurrences: item.occurrences ?? [{ startBar: item.startBar, endBar: item.endBar }],
        kind: 'phrase',
        manual: true,
        completed: item.completed ?? item.masteryScore >= 1
    }));
    const used = new Set(manual.map(item => item.id));
    for (const section of sections) {
        const remaining = [];
        for (const occurrence of section.occurrences) {
            let ranges = [occurrence];
            for (const reserved of manual) {
                ranges = ranges.flatMap(range => {
                    if (reserved.endBar < range.startBar || reserved.startBar > range.endBar) {
                        return [range];
                    }
                    return [
                        { startBar: range.startBar, endBar: Math.min(range.endBar, reserved.startBar - 1) },
                        { startBar: Math.max(range.startBar, reserved.endBar + 1), endBar: range.endBar }
                    ].filter(part => part.startBar <= part.endBar);
                });
            }
            remaining.push(...ranges);
        }
        const fragments = new Map();
        for (const range of remaining) {
            const signature = bars.slice(range.startBar, range.endBar + 1).map(barSignature).join('|');
            const fragment = fragments.get(signature) ?? { ...section, ...range, signature,
                id: signature === section.signature && !used.has(section.id) ? section.id : sectionId(signature), occurrences: [] };
            fragment.occurrences.push(range);
            fragments.set(signature, fragment);
        }
        for (const fragment of fragments.values()) {
            const seed = seeds.filter(item => !used.has(item.id)
                && item.startBar <= fragment.endBar && item.endBar >= fragment.startBar)
                .sort((a, b) => Number(b.startBar === fragment.startBar) - Number(a.startBar === fragment.startBar)
                    || (b.endBar - b.startBar) - (a.endBar - a.startBar))[0];
            if (seed) {
                fragment.id = seed.id;
                fragment.name = seed.name;
                fragment.masteryScore = seed.masteryScore;
                fragment.completed = seed.completed ?? fragment.completed;
                used.add(seed.id);
            }
            result.push(fragment);
        }
    }
    return result.sort((a, b) => a.startBar - b.startBar);
}

export function buildLearningRoute(sections) {
    const ordered = [...sections].sort((a, b) => a.startBar - b.startBar);
    const route = [];
    for (const section of ordered) {
        route.push({ kind: section.kind === 'variant' ? 'variant' : 'phrase', sectionId: section.id,
            startBar: section.startBar, endBar: section.endBar, name: section.name });
    }
    const occurrences = ordered.flatMap(section => section.occurrences.map(range => ({ ...range, section })))
        .sort((a, b) => a.startBar - b.startBar);
    for (let index = 1; index < occurrences.length; index++) {
        const left = occurrences[index - 1];
        const right = occurrences[index];
        if (left.endBar + 1 === right.startBar && left.section.id !== right.section.id) {
            route.push({ kind: 'transition', sectionId: right.section.id, startBar: left.endBar,
                endBar: right.startBar, name: 'Стык ' + (left.endBar + 1) + '–' + (right.startBar + 1) });
        }
    }
    if (ordered.length) {
        route.push({ kind: 'memory', sectionId: null, startBar: ordered[0].startBar,
            endBar: Math.max(...occurrences.map(item => item.endBar)), name: 'Исполнение по памяти' });
    }
    return route;
}

export class PitchDetector {
    constructor(sampleRate, frameSize = 4096) {
        this.sampleRate = sampleRate;
        this.stride = Math.max(1, Math.floor(sampleRate / 12000));
        this.rate = sampleRate / this.stride;
        this.signal = new Float32Array(Math.floor(frameSize / this.stride));
        this.difference = new Float32Array(Math.floor(this.rate / MIN_FREQUENCY) + 2);
    }

    detect(samples) {
        let energy = 0;
        const count = Math.min(this.signal.length, Math.floor(samples.length / this.stride));
        for (let i = 0; i < count; i++) {
            let value = 0;
            for (let j = 0; j < this.stride; j++) {
                value += samples[i * this.stride + j];
            }
            value /= this.stride;
            this.signal[i] = value;
            energy += value * value;
        }
        const rms = Math.sqrt(energy / count);
        if (rms < MIN_RMS || !Number.isFinite(rms)) {
            return { midi: null, rms, confidence: 0 };
        }
        const minLag = Math.max(2, Math.floor(this.rate / MAX_FREQUENCY));
        const maxLag = Math.min(Math.floor(count / 2) - 1, Math.floor(this.rate / MIN_FREQUENCY));
        const window = count - maxLag;
        let sum = 0;
        this.difference[0] = 1;
        for (let lag = 1; lag <= maxLag; lag++) {
            let difference = 0;
            for (let i = 0; i < window; i++) {
                const delta = this.signal[i] - this.signal[i + lag];
                difference += delta * delta;
            }
            sum += difference;
            this.difference[lag] = sum > 0 ? difference * lag / sum : 1;
        }
        for (let lag = minLag; lag < maxLag; lag++) {
            if (this.difference[lag] < 0.15 && this.difference[lag] <= this.difference[lag + 1]) {
                const left = this.difference[lag - 1];
                const center = this.difference[lag];
                const right = this.difference[lag + 1];
                const denominator = 2 * (2 * center - right - left);
                const refined = lag + (denominator ? (right - left) / denominator : 0);
                const frequency = this.rate / refined;
                return { midi: Math.round(69 + 12 * Math.log2(frequency / 440)), rms, confidence: 1 - center };
            }
        }
        return { midi: null, rms, confidence: 0 };
    }
}

export class NoteAttackGate {
    constructor() {
        this.reset();
    }

    reset() {
        this.lastMidi = null;
        this.armed = true;
        this.valley = Infinity;
        this.candidate = null;
        this.frames = 0;
    }

    accept(frame, expected) {
        const { midi, rms, confidence } = frame;
        if (midi === null || confidence < 0.8 || rms < MIN_RMS) {
            this.valley = Math.min(this.valley, rms);
            if (rms < MIN_RMS / 2) {
                this.armed = true;
            }
            this.candidate = null;
            this.frames = 0;
            return false;
        }
        if (!this.armed && midi === this.lastMidi) {
            this.valley = Math.min(this.valley, rms);
        }
        if (midi !== this.lastMidi || (rms > this.valley * 1.8 && rms > MIN_RMS * 2)) {
            this.armed = true;
        }
        if (this.candidate === midi) {
            this.frames++;
        } else {
            this.candidate = midi;
            this.frames = 1;
        }
        if (this.armed && this.frames >= 2 && midi === expected) {
            this.lastMidi = midi;
            this.armed = false;
            this.valley = Infinity;
            return true;
        }
        return false;
    }
}

function element(tag, text, className) {
    const node = document.createElement(tag);
    if (text !== undefined) {
        node.textContent = text;
    }
    if (className) {
        node.className = className;
    }
    return node;
}

function button(text, action) {
    const node = element('button', text);
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
}

function labeled(text, control) {
    const label = element('label', text);
    label.append(control);
    return label;
}

function loadStyles() {
    if (!document.getElementById('void-player-learning-css')) {
        const link = document.createElement('link');
        link.id = 'void-player-learning-css';
        link.rel = 'stylesheet';
        link.href = new URL('../css/player-learning.css', import.meta.url).href;
        document.head.append(link);
    }
}

function readSections(key) {
    try {
        const data = JSON.parse(localStorage.getItem(key) ?? 'null');
        return Array.isArray(data) ? data : [];
    } catch {
        return [];
    }
}

function saveSections(key, sections) {
    try {
        localStorage.setItem(key, JSON.stringify(sections));
    } catch {
        return;
    }
}

function renderFretboard(host, board) {
    host.replaceChildren();
    if (!board.tuning.length) {
        host.append(element('p', 'Для этой партии гриф недоступен.'));
        return;
    }
    const grid = element('div', undefined, 'learning-fretboard');
    grid.style.setProperty('--learning-frets', String(MAX_FRETS + 1));
    for (let string = board.tuning.length; string >= 1; string--) {
        const tuning = board.tuning[board.tuning.length - string];
        const name = element('span', noteName(tuning + board.capo), 'learning-string-name');
        grid.append(name);
        for (let fret = 0; fret <= MAX_FRETS; fret++) {
            const position = board.positions.find(item => item.string === string && item.fret === fret);
            const cell = element('span', position ? String(fret) : '', 'learning-fret');
            cell.title = 'Струна ' + (board.tuning.length + 1 - string) + ', лад ' + fret;
            if (position) {
                cell.classList.add('learning-fret-active');
                if (position.suggested) {
                    cell.classList.add('learning-fret-suggested');
                }
                cell.title += ', ' + noteName(position.midi) + (position.suggested ? ', предложенная аппликатура' : '');
            }
            grid.append(cell);
        }
    }
    host.append(grid);
    const active = grid.querySelector('.learning-fret-active');
    if (active) {
        const left = active.getBoundingClientRect().left - host.getBoundingClientRect().left;
        if (left < 0 || left + active.offsetWidth > host.clientWidth) {
            host.scrollLeft += left - host.clientWidth / 2;
        }
    }
    if (board.capo) {
        host.append(element('p', 'Каподастр: ' + board.capo));
    }
    if (board.positions.some(position => position.suggested)) {
        host.append(element('p', 'Пунктиром отмечена предложенная аппликатура.'));
    }
}

export function createPlayerLearning(api, host, options = {}) {
    if (!host) {
        throw new Error('Не указан контейнер режима разучивания.');
    }
    loadStyles();
    const root = element('section', undefined, 'void-player-learning');
    const boardPanel = element('details');
    boardPanel.append(element('summary', 'Виртуальный гриф'));
    const boardHost = element('div', undefined, 'learning-board-scroll');
    boardPanel.append(boardHost);
    const routePanel = element('details');
    routePanel.open = true;
    routePanel.append(element('summary', 'Структура и маршрут разучивания'));
    const routeHost = element('div');
    routePanel.append(routeHost);
    const waitPanel = element('details');
    waitPanel.append(element('summary', 'Ожидание сыгранной ноты'));
    const device = element('select');
    device.append(new Option('Системный микрофон', ''));
    const channel = element('select');
    channel.append(new Option('Канал 1', '0'), new Option('Канал 2', '1'));
    const status = element('p', 'Для начала включите микрофон.', 'learning-status');
    status.setAttribute('role', 'status');
    const waitButton = button('Включить ожидание', () => {
        if (waiting || starting) {
            stopWait(true);
        } else {
            void startWait();
        }
    });
    const skipButton = button('Пропустить', () => advance());
    skipButton.disabled = true;
    const controls = element('div', undefined, 'learning-controls');
    controls.append(labeled('Аудиовход', device), labeled('Канал', channel), waitButton, skipButton);
    waitPanel.append(controls, status);
    root.append(boardPanel, routePanel, waitPanel);
    host.append(root);

    let trackIndex = 0;
    let events = [];
    let sections = [];
    let storageKey = '';
    let tick = 0;
    let boardKey = '';
    let waiting = false;
    let starting = false;
    let generation = 0;
    let stream = null;
    let context = null;
    let frameId = 0;
    let eventIndex = -1;
    let settleUntil = 0;
    let seekUntil = 0;
    let disposed = false;
    let gate = new NoteAttackGate();

    function track() {
        return api.score?.tracks?.[trackIndex];
    }

    function seek(bar) {
        const master = api.score?.masterBars?.[bar];
        if (master) {
            api.tickPosition = api.tickCache?.getMasterBarStart(master) ?? master.start;
        }
    }

    function persist() {
        if (storageKey) {
            saveSections(storageKey, sections);
        }
        options.onStructureChanged?.(sections);
    }

    function renderRoute() {
        routeHost.replaceChildren();
        const next = sections.find(section => !section.completed);
        if (next) {
            routeHost.append(element('p', 'Начните отсюда · ' + next.name + ' · такты ' +
                (next.startBar + 1) + '–' + (next.endBar + 1), 'learning-next'));
        }
        routeHost.append(button('Пересчитать маршрут', () => {
            const previous = sections.map(section => ({
                ...section,
                startBar: section.startBar + 1,
                endBar: section.endBar + 1
            }));
            sections = seedRepertoireSections(api.score, trackIndex, analyzeStructure(api.score, trackIndex, sections), previous);
            persist();
            renderRoute();
        }));
        const route = buildLearningRoute(sections);
        if (!route.length) {
            routeHost.append(element('p', 'В партии нет звучащих фраз.'));
            return;
        }
        const list = element('ol', undefined, 'learning-route');
        for (const step of route) {
            const item = element('li');
            if (next && step.sectionId === next.id && step.kind !== 'transition') item.className = 'is-next';
            const title = step.name + ' · такты ' + (step.startBar + 1) + '–' + (step.endBar + 1);
            item.append(button(title, () => {
                if (waiting) {
                    stopWait(false);
                }
                seek(step.startBar);
                options.onLoop?.(step.startBar, step.endBar, step.kind);
            }));
            if (step.kind === 'phrase' || step.kind === 'variant') {
                const section = sections.find(item => item.id === step.sectionId);
                const done = button(section.completed ? 'Изучено ✓' : 'Отметить изученной', () => {
                    section.completed = !section.completed;
                    persist();
                    renderRoute();
                });
                const edit = button('Изменить', () => {
                    const form = element('form', undefined, 'learning-edit');
                    const name = element('input');
                    name.value = section.name;
                    name.required = true;
                    const first = element('input');
                    first.type = 'number';
                    first.required = true;
                    first.min = '1';
                    first.max = String(api.score.masterBars.length);
                    first.value = String(section.startBar + 1);
                    const last = element('input');
                    last.type = 'number';
                    last.required = true;
                    last.min = '1';
                    last.max = first.max;
                    last.value = String(section.endBar + 1);
                    const submit = element('button', 'Сохранить');
                    submit.type = 'submit';
                    form.append(labeled('Название', name), labeled('Первый такт', first), labeled('Последний такт', last), submit);
                    form.addEventListener('submit', event => {
                        event.preventDefault();
                        const start = Number(first.value) - 1;
                        const end = Number(last.value) - 1;
                        if (start > end || !name.value.trim()) {
                            last.setCustomValidity('Проверьте границы фразы.');
                            last.reportValidity();
                            return;
                        }
                        section.name = name.value.trim();
                        section.startBar = start;
                        section.endBar = end;
                        section.occurrences = [{ startBar: start, endBar: end }, ...section.occurrences.slice(1)];
                        section.manual = true;
                        persist();
                        renderRoute();
                    });
                    last.addEventListener('input', () => last.setCustomValidity(''));
                    first.addEventListener('input', () => last.setCustomValidity(''));
                    item.append(form);
                    edit.disabled = true;
                });
                item.append(done, edit);
            }
            list.append(item);
        }
        routeHost.append(list);
    }

    function updateBoard() {
        if (host.hidden || !boardPanel.open) return;
        const board = getFretboard(track(), tick, events);
        const key = JSON.stringify(board);
        if (key !== boardKey) {
            boardKey = key;
            renderFretboard(boardHost, board);
        }
    }
    boardPanel.addEventListener('toggle', updateBoard);

    function refresh(index = 0, savedSections, repertoireSections) {
        if (waiting || starting) {
            stopWait(false);
        }
        trackIndex = index;
        events = getTrackEvents(track(), api.tickCache);
        const score = api.score;
        const identity = hash(JSON.stringify([score?.title, score?.artist, track()?.name, score?.masterBars?.length]));
        storageKey = options.storageKey ? options.storageKey + ':' + index : 'void-learning:' + identity;
        const previous = savedSections ?? readSections(storageKey);
        sections = previous.length ? previous : seedRepertoireSections(score, index, analyzeStructure(score, index), repertoireSections);
        boardKey = '';
        updateBoard();
        renderRoute();
    }

    function stopWait(resume) {
        generation++;
        waiting = false;
        starting = false;
        cancelAnimationFrame(frameId);
        stream?.getTracks().forEach(item => item.stop());
        stream = null;
        if (context) {
            void context.close().catch(() => {});
            context = null;
        }
        gate = new NoteAttackGate();
        eventIndex = -1;
        waitButton.textContent = 'Включить ожидание';
        skipButton.disabled = true;
        status.textContent = 'Ожидание выключено.';
        if (resume) {
            api.play();
        }
    }

    function showExpected() {
        if (eventIndex >= events.length || eventIndex < 0 ||
            (api.isLooping && api.playbackRange && events[eventIndex].tick > api.playbackRange.endTick)) {
            stopWait(false);
            status.textContent = 'Фраза завершена.';
            return;
        }
        const event = events[eventIndex];
        seekUntil = performance.now() + INPUT_SETTLE_MS;
        api.tickPosition = event.tick;
        tick = event.tick;
        updateBoard();
        const pitches = [...new Set(event.notes.map(note => note.midi))];
        const chord = event.notes.length > 1;
        status.textContent = chord
            ? 'Аккорд: ' + pitches.map(noteName).join(', ') + '. Подтвердите вручную или пропустите.'
            : 'Сыграйте ' + noteName(pitches[0]) + '.';
        skipButton.textContent = chord ? 'Подтвердить аккорд' : 'Пропустить';
    }

    function advance() {
        if (!waiting) {
            return;
        }
        eventIndex++;
        showExpected();
    }

    async function startWait() {
        if (!events.length) {
            status.textContent = 'В партии нет нот для проверки.';
            return;
        }
        const currentGeneration = ++generation;
        starting = true;
        waitButton.textContent = 'Отменить ожидание';
        status.textContent = 'Запрашиваем доступ к аудиовходу…';
        try {
            if (!navigator.mediaDevices?.getUserMedia) {
                throw new Error('Аудиовход недоступен в этом браузере.');
            }
            const audio = { echoCancellation: false, noiseSuppression: false, autoGainControl: false, channelCount: { ideal: 2 } };
            if (device.value) {
                audio.deviceId = { exact: device.value };
            }
            const acquired = await navigator.mediaDevices.getUserMedia({ audio });
            if (currentGeneration !== generation || disposed) {
                acquired.getTracks().forEach(item => item.stop());
                return;
            }
            stream = acquired;
            const AudioContextType = window.AudioContext || window.webkitAudioContext;
            context = new AudioContextType();
            await context.resume();
            if (currentGeneration !== generation || disposed) {
                return;
            }
            const source = context.createMediaStreamSource(stream);
            const splitter = context.createChannelSplitter(2);
            const analyser = context.createAnalyser();
            analyser.fftSize = 4096;
            source.connect(splitter);
            splitter.connect(analyser, Number(channel.value));
            const samples = new Float32Array(analyser.fftSize);
            const detector = new PitchDetector(context.sampleRate, analyser.fftSize);
            const selectedDevice = device.value;
            const devices = await navigator.mediaDevices.enumerateDevices().catch(() => []);
            if (currentGeneration !== generation || disposed) {
                return;
            }
            device.replaceChildren(new Option('Системный микрофон', ''));
            for (const item of devices.filter(item => item.kind === 'audioinput' && item.deviceId !== 'default')) {
                device.append(new Option(item.label || 'Аудиовход', item.deviceId));
            }
            device.value = selectedDevice;
            starting = false;
            waiting = true;
            api.pause();
            settleUntil = performance.now() + INPUT_SETTLE_MS;
            waitButton.textContent = 'Вернуться к воспроизведению';
            skipButton.disabled = false;
            const start = api.isLooping && api.playbackRange ? api.playbackRange.startTick : 0;
            eventIndex = events.findIndex(event => event.tick >= Math.max(start, tick - 1));
            if (eventIndex < 0) {
                eventIndex = events.findIndex(event => event.tick >= start);
            }
            showExpected();
            let lastFrame = 0;
            function poll(now) {
                if (!waiting) {
                    return;
                }
                if (now - lastFrame >= FRAME_INTERVAL_MS && now >= settleUntil && now >= seekUntil) {
                    lastFrame = now;
                    analyser.getFloatTimeDomainData(samples);
                    const frame = detector.detect(samples);
                    const expected = events[eventIndex]?.notes.map(note => note.midi) ?? [];
                    if (expected.length === 1) {
                        if (gate.accept(frame, expected[0])) {
                            advance();
                        } else if (frame.midi !== null && frame.midi !== expected[0] && frame.confidence >= 0.8) {
                            status.textContent = 'Слышно ' + noteName(frame.midi) + '. Сыграйте ' + noteName(expected[0]) + '.';
                        }
                    }
                }
                frameId = requestAnimationFrame(poll);
            }
            frameId = requestAnimationFrame(poll);
        } catch (error) {
            if (currentGeneration === generation) {
                stopWait(false);
                status.textContent = error?.name === 'NotAllowedError'
                    ? 'Доступ к микрофону запрещён. Можно продолжить обычное воспроизведение.'
                    : 'Не удалось открыть аудиовход. Проверьте устройство и разрешения.';
            }
        }
    }

    function changeInput() {
        if (waiting || starting) {
            stopWait(false);
            void startWait();
        }
    }

    device.addEventListener('change', changeInput);
    channel.addEventListener('change', changeInput);
    waitPanel.addEventListener('toggle', () => {
        if (!waitPanel.open && (waiting || starting)) {
            stopWait(false);
        }
    });
    function preventPlayback(args) {
        if (waiting && (args?.state === 1 || args?.state === 'playing')) {
            api.pause();
            settleUntil = performance.now() + INPUT_SETTLE_MS;
        }
    }
    api.playerStateChanged?.on(preventPlayback);

    return {
        refresh,
        stopWait(resume = false) {
            if (waiting || starting) {
                stopWait(resume);
            }
        },
        update(currentTick) {
            if (!Number.isFinite(currentTick)) {
                return;
            }
            tick = currentTick;
            if (waiting && performance.now() > seekUntil && Math.abs(tick - (events[eventIndex]?.tick ?? tick)) > 120) {
                const next = events.findIndex(event => event.tick >= tick);
                if (next >= 0) {
                    eventIndex = next;
                    showExpected();
                }
            }
            updateBoard();
        },
        getStructure() {
            return sections.map(section => ({ ...section, occurrences: section.occurrences.map(range => ({ ...range })) }));
        },
        dispose() {
            disposed = true;
            stopWait(false);
            api.playerStateChanged?.off?.(preventPlayback);
            root.remove();
        }
    };
}

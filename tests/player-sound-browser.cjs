const { chromium } = require('playwright-core');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const assert = require('node:assert/strict');

const root = path.resolve(__dirname, '../src/VoidGuitar.UI/wwwroot');
const output = path.resolve(__dirname, '../artifacts/player-sound');
const pitchNames = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];

function pitch(midi) {
    const name = pitchNames[midi % 12];
    return `<pitch><step>${name[0]}</step>${name.length > 1 ? '<alter>1</alter>' : ''}<octave>${Math.floor(midi / 12) - 1}</octave></pitch>`;
}

function fixture(tuning, classical, lead = false) {
    const names = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
    const details = tuning.map((midi, index) => {
        const name = names[midi % 12];
        return `<staff-tuning line="${index + 1}"><tuning-step>${name[0]}</tuning-step>${name.length > 1 ? '<tuning-alter>1</tuning-alter>' : ''}<tuning-octave>${Math.floor(midi / 12) - 1}</tuning-octave></staff-tuning>`;
    }).join('');
    const note = (string, fret, duration, chord = false) => `<note>${chord ? '<chord/>' : ''}${pitch(tuning[string - 1] + fret)}<duration>${duration}</duration><type>${duration === 1 ? 'eighth' : duration === 4 ? 'half' : 'quarter'}</type><notations><technical><string>${7 - string}</string><fret>${fret}</fret></technical></notations></note>`;
    const measures = [0, 1].map((_, measure) => {
        const attributes = measure ? '' : `<attributes><divisions>2</divisions><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line><clef-octave-change>-1</clef-octave-change></clef><staff-details><staff-lines>6</staff-lines>${details}</staff-details></attributes><direction><sound tempo="150"/></direction>`;
        const notes = lead ? note(4, measure ? 7 : 5, 4) + note(5, measure ? 5 : 3, 4) : classical
            ? [note(0 + 1, measure ? 3 : 0, 2), note(4, 0, 2, true), note(3, 2, 2), note(5, 0, 2), note(2, 2, 2), note(6, 0, 2, true)]
            : [0, 0, 3, 5].map(fret => note(1, fret, 2) + note(2, fret + 2, 2, true)).join('');
        const body = Array.isArray(notes) ? notes.join('') : notes;
        return `<measure number="${measure + 1}">${attributes}${body}</measure>`;
    }).join('');
    return `<?xml version="1.0"?><score-partwise version="3.1"><work><work-title>Sound comparison</work-title></work><part-list><score-part id="P1"><part-name>Guitar</part-name><score-instrument id="I1"><instrument-name>Guitar</instrument-name></score-instrument><midi-instrument id="I1"><midi-channel>1</midi-channel><midi-program>${classical ? 25 : 31}</midi-program></midi-instrument></score-part></part-list><part id="P1">${measures}</part></score-partwise>`;
}

(async () => {
    const server = http.createServer((request, response) => {
        if (request.url === '/') {
            response.writeHead(200, { 'Content-Type': 'text/html' });
            response.end('<!doctype html><meta charset="utf-8"><div id="score" style="width:1000px"></div>');
            return;
        }
        const file = path.resolve(root, '.' + decodeURIComponent(request.url.split('?')[0]));
        if (!file.startsWith(root + path.sep) || !fs.existsSync(file)) {
            response.writeHead(404).end();
            return;
        }
        const type = { '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css' }[path.extname(file)];
        response.writeHead(200, { 'Content-Type': type || 'application/octet-stream' });
        fs.createReadStream(file).pipe(response);
    });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const browser = await chromium.launch({ channel: process.env.VG_BROWSER || 'chrome', args: ['--autoplay-policy=no-user-gesture-required'] });
    try {
        const page = await browser.newPage();
        page.on('pageerror', error => console.error(error));
        page.on('console', message => {
            if (message.type() === 'error' || message.type() === 'warning') console.log(message.text());
        });
        await page.addInitScript(() => {
            const connect = AudioNode.prototype.connect;
            const attached = new WeakSet();
            const processors = new WeakMap();
            window.capture = { active: false, chunks: [] };
            AudioNode.prototype.connect = function (destination, ...args) {
                if (destination === this.context.destination && !attached.has(this)) {
                    attached.add(this);
                    let processor = processors.get(this.context);
                    if (!processor) {
                        processor = this.context.createScriptProcessor(4096, 2, 2);
                        processors.set(this.context, processor);
                        const silent = this.context.createGain();
                        silent.gain.value = 0;
                        processor.onaudioprocess = event => {
                            if (window.capture.active) {
                                window.capture.chunks.push([0, 1].map(channel =>
                                    new Float32Array(event.inputBuffer.getChannelData(channel))));
                            }
                        };
                        connect.call(processor, silent);
                        connect.call(silent, destination);
                    }
                    connect.call(this, processor);
                    window.capture.rate = this.context.sampleRate;
                    window.capture.baseLatency = this.context.baseLatency;
                }
                return connect.call(this, destination, ...args);
            };
        });
        await page.goto('http://127.0.0.1:' + server.address().port);
        await page.evaluate(async () => {
            const alpha = await import('/lib/alphatab/alphaTab.min.mjs');
            const { createPlayerSound } = await import('/js/player-sound.js');
            const settings = new alpha.Settings();
            settings.core.useWorkers = false;
            settings.core.fontDirectory = '/lib/alphatab/font/';
            settings.player.enablePlayer = true;
            settings.player.playerMode = alpha.PlayerMode.EnabledSynthesizer;
            settings.player.soundFont = null;
            settings.player.outputMode = alpha.PlayerOutputMode.WebAudioScriptProcessor;
            const api = new alpha.AlphaTabApi(document.querySelector('#score'), settings);
            const sound = createPlayerSound(api, { onBankStatus: status => { window.bankStatus = status; } });
            window.api = api;
            window.sound = sound;
        });
        fs.mkdirSync(output, { recursive: true });
        const results = [];
        for (const [name, tuning, classical, profile] of [
            ['standard-rhythm', [40, 45, 50, 55, 59, 64], false, 'rhythm'],
            ['drop-d-rhythm', [38, 45, 50, 55, 59, 64], false, 'rhythm'],
            ['drop-c-rhythm', [36, 43, 48, 53, 57, 62], false, 'rhythm'],
            ['classical', [40, 45, 50, 55, 59, 64], true, 'nylon'],
            ['steel', [40, 45, 50, 55, 59, 64], true, 'steel'],
            ['lead', [40, 45, 50, 55, 59, 64], false, 'lead']
        ]) {
            if (process.env.VG_CASES && !process.env.VG_CASES.split(',').includes(name)) {
                continue;
            }
            await page.evaluate(xml => new Promise(resolve => {
                let armed = false;
                const off = window.api.scoreLoaded.on(() => {
                    if (armed) { off(); resolve(); }
                });
                armed = true;
                window.api.load(new TextEncoder().encode(xml));
            }), fixture(tuning, classical, profile === 'lead'));
            await page.evaluate(() => window.sound.refresh());
            for (const bank of ['original', 'studio']) {
                const load = await page.evaluate(async ({ bank, profile }) => {
                    const started = performance.now();
                    await window.sound.loadBank(bank);
                    const milliseconds = performance.now() - started;
                    window.sound.refresh();
                    await window.sound.setTrackMix(0, { profile });
                    return { milliseconds, heap: performance.memory?.usedJSHeapSize };
                }, { bank, profile });
                console.log('Bank load', name, bank, load);
                await page.waitForFunction(() => window.api.isReadyForPlayback);
                console.log('Engine', await page.evaluate(() => ({
                    ready: window.api.isReadyForPlayback, status: window.bankStatus,
                    tracks: window.api.score.tracks.length,
                    notes: window.api.score.tracks[0].staves[0].bars[0].voices[0].beats.flatMap(beat => beat.notes).map(note => note.realValue)
                })));
                for (const speed of [0.5, 1]) {
                    const result = await page.evaluate(async speed => {
                        const api = window.api;
                        api.stop();
                        api.playbackSpeed = speed;
                        api.tickPosition = 0;
                        window.capture.chunks = [];
                        window.capture.active = true;
                        const ended = new Promise((resolve, reject) => {
                            const timer = setTimeout(() => reject(new Error('Playback timeout')), 18000);
                            const off = api.playerFinished.on(() => { clearTimeout(timer); off(); resolve(); });
                        });
                        api.play();
                        await ended;
                        await new Promise(resolve => setTimeout(resolve, 200));
                        window.capture.active = false;
                        const { chunks, rate } = window.capture;
                        const count = chunks.reduce((sum, chunk) => sum + chunk[0].length, 0);
                        const buffer = new ArrayBuffer(44 + count * 4);
                        const view = new DataView(buffer);
                        const str = (offset, value) => [...value].forEach((letter, index) => view.setUint8(offset + index, letter.charCodeAt(0)));
                        str(0, 'RIFF'); view.setUint32(4, 36 + count * 4, true); str(8, 'WAVE');
                        str(12, 'fmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true);
                        view.setUint16(22, 2, true); view.setUint32(24, rate, true); view.setUint32(28, rate * 4, true);
                        view.setUint16(32, 4, true); view.setUint16(34, 16, true); str(36, 'data'); view.setUint32(40, count * 4, true);
                        let offset = 44, peak = 0, sum = 0, clipped = 0;
                        for (const chunk of chunks) {
                            for (let i = 0; i < chunk[0].length; i++) {
                                for (let channel = 0; channel < 2; channel++) {
                                    const sample = chunk[channel][i];
                                    peak = Math.max(peak, Math.abs(sample));
                                    sum += sample * sample;
                                    if (Math.abs(sample) >= 1) clipped++;
                                    view.setInt16(offset, Math.max(-32768, Math.min(32767, Math.round(sample * 32767))), true);
                                    offset += 2;
                                }
                            }
                        }
                        const bytes = new Uint8Array(buffer);
                        let binary = '';
                        for (let i = 0; i < bytes.length; i += 8192) {
                            binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
                        }
                        return { wav: btoa(binary), seconds: count / rate, peak, rms: Math.sqrt(sum / (count * 2)), clipped };
                    }, speed);
                    console.log(name, bank, speed, result.seconds, result.peak, result.rms);
                    assert.ok(result.rms > 0.0001, 'Expected audible output');
                    assert.equal(result.clipped, 0, 'Unexpected digital clipping');
                    const file = `${name}-${bank}-${speed * 100}.wav`;
                    fs.writeFileSync(path.join(output, file), Buffer.from(result.wav, 'base64'));
                    delete result.wav;
                    results.push({ file, ...result });
                }
            }
        }
        if (process.env.VG_CASES && fs.existsSync(path.join(output, 'measurements.json'))) {
            const previous = JSON.parse(fs.readFileSync(path.join(output, 'measurements.json'), 'utf8'));
            const names = process.env.VG_CASES.split(',');
            results.unshift(...previous.filter(item => !names.some(name => item.file.startsWith(name + '-'))));
        }
        fs.writeFileSync(path.join(output, 'measurements.json'), JSON.stringify(results, null, 2));
        await page.route('**/studio.sf2', route => route.fulfill({ status: 404, body: '' }));
        const fallback = await page.evaluate(async () => {
            await window.sound.loadBank('studio');
            return window.bankStatus;
        });
        assert.equal(fallback.bank, 'original');
        assert.match(fallback.message, /недоступен/);
        console.log('Missing-bank fallback:', fallback);
        await page.unroute('**/studio.sf2');
        await page.evaluate(async () => { await window.sound.loadBank('studio'); window.api.play(); });
        await page.waitForFunction(() => window.api.playerState === 1 && window.api.tickPosition > 200);
        const before = await page.evaluate(() => window.api.tickPosition);
        await page.evaluate(() => window.sound.loadBank('original'));
        await page.waitForFunction(() => window.api.playerState === 1);
        const after = await page.evaluate(() => window.api.tickPosition);
        assert.ok(after >= before - 100, 'Bank switch must preserve the playback position');
        await page.evaluate(() => window.api.pause());
        console.log('Bank switch while playing:', { before, after });
        console.log(results);
    } finally {
        await browser.close();
        server.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });

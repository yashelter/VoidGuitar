import test from 'node:test';
import assert from 'node:assert/strict';
import { createAmp, createGuitarFx } from '../src/VoidGuitar.UI/wwwroot/js/player-amp.js';

const mix = {drive:2, cabinet:1, pan:0, volume:1};
const ir = new Float32Array(512);
ir.set([0, 0.9, 0.5, -0.85]);

test('independent DI takes keep their stereo image and respect hard panning', () => {
    const render = pan => {
        const pcm = Float32Array.from({length:8192}, (_, i) =>
            i%2 ? 0.045*Math.sin(i*0.037) : 0.06*Math.sin(i*0.015));
        createAmp(44100, ir).process(pcm, {...mix, pan});
        return pcm;
    };
    const stereo = render(0);
    let mid = 0, side = 0;
    for (let i = 0; i < stereo.length; i += 2) {
        mid += (stereo[i]+stereo[i+1])**2;
        side += (stereo[i]-stereo[i+1])**2;
    }
    assert.ok(side > mid*0.25 && mid > side*0.25);
    assert.ok(render(-1).every((x,i) => i%2 === 0 || x === 0));
    assert.ok(render(1).every((x,i) => i%2 === 1 || x === 0));
});

test('shared amp keeps state across PCM packets and clears it on seek', () => {
    const amp = createAmp(48000, ir);
    const input = Float32Array.from({ length: 16384 }, (_, i) =>
        i < 8192 ? 0.05*Math.sin(Math.floor(i/2)*0.073) : 0);
    const output = input.slice();
    amp.process(output, mix);
    assert.ok(output.some(x => Math.abs(x) > 0.001));
    assert.ok(output.every(x => Number.isFinite(x) && Math.abs(x) < 1));
    assert.ok(output.slice(9000).some(x => x !== 0));
    amp.reset();
    amp.process(input.subarray(0, 7000), mix);
    amp.process(input.subarray(7000), mix);
    assert.deepEqual(input, output);
    amp.reset();
    input.fill(0);
    amp.process(input, mix);
    assert.ok(input.every(x => x === 0));
});

test('strings interact in the gain stages and the master fader follows distortion', () => {
    const render = (a,b,volume=1) => {
        const pcm = Float32Array.from({length:4096}, (_, i) =>
            a*Math.sin(0.013*(i>>1)) + b*Math.sin(0.021*(i>>1)));
        createAmp(44100, ir).process(pcm, {...mix,volume});
        return pcm;
    };
    const chord = render(.06,.06), first = render(.06,0), second = render(0,.06);
    assert.ok(chord.some((x,i) => Math.abs(x-first[i]-second[i]) > 0.005));
    assert.ok(render(.06,.06,0).every(x => x === 0));
});

test('createAmp has zero slapback room echo tail after cabinet impulse settles', () => {
    const rate = 44100;
    const amp = createAmp(rate, ir);
    const pcm = Float32Array.from({ length: rate }, (_, i) =>
        i < 4000 ? 0.06 * Math.sin(Math.floor(i / 2) * 0.05) : 0);
    amp.process(pcm, mix);
    // Past ~30ms after input stops (index 4000 + 2800 = 6800), there must be no repeating room echo.
    let tailPeak = 0;
    for (let i = 7200; i < pcm.length; i++) tailPeak = Math.max(tailPeak, Math.abs(pcm[i]));
    assert.ok(tailPeak < 0.0005, `Expected dry 4x12 cabinet without room echo, got tail peak ${tailPeak}`);
});

test('createGuitarFx keeps clean electric dry without echo while adding subtle acoustic body for steel and nylon', () => {
    for (const mode of ['steel', 'clean', 'nylon']) {
        const fx = createGuitarFx(44100);
        const pcm = Float32Array.from({ length: 16384 }, (_, i) =>
            i < 6000 ? 0.12 * Math.sin(Math.floor(i / 2) * 0.045) : 0);
        fx.process(pcm, mode);
        assert.ok(pcm.every(x => Number.isFinite(x) && Math.abs(x) < 1), mode);
        if (mode === 'clean') {
            assert.ok(pcm.slice(8000).every(x => Math.abs(x) < 0.0001), 'clean electric must have zero echo tail');
        } else {
            assert.ok(pcm.slice(8000).some(x => Math.abs(x) > 0.0002), mode + ' subtle acoustic tail');
        }
        let diff = 0;
        for (let i = 0; i < 6000; i += 2) diff += Math.abs(pcm[i] - pcm[i + 1]);
        assert.ok(diff > 0.2, mode + ' stereo width');
        fx.reset();
        const silence = new Float32Array(2048);
        fx.process(silence, mode);
        assert.ok(silence.every(x => x === 0), mode + ' reset');
    }
});

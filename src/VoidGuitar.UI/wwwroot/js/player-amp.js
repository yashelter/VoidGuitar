// Bake the tone stack into the cabinet response once per audio context.
function peak(kernel, rate, hz, q, db) {
    const w = 2*Math.PI*hz/rate;
    const a = 10**(db/40), alpha = Math.sin(w)/(2*q), b = -2*Math.cos(w);
    let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
    for (let i = 0; i < kernel.length; i++) {
        const x = kernel[i];
        const y = ((1+alpha*a)*x + b*(x1-y1) + (1-alpha*a)*x2 - (1-alpha/a)*y2)/(1+alpha/a);
        kernel[i] = y;
        x2 = x1;
        x1 = x;
        y2 = y1;
        y1 = y;
    }
}

// The synth delivers interleaved stereo before the Web Audio output queue.
// Only a single DI guitar can own this bus.
export function createAmp(rate, impulse) {
    const left = createChannel(rate, impulse, 0);
    const right = createChannel(rate, impulse, 1);
    return {
        reset() {
            left.reset();
            right.reset();
        },
        process(samples, mix) {
            left.process(samples, mix);
            right.process(samples, mix);
            const bleed = 0.06*(1-Math.abs(mix.pan));
            for (let i = 0; i < samples.length; i += 2) {
                const side = (samples[i]-samples[i+1])*bleed;
                samples[i] -= side;
                samples[i+1] += side;
            }
        }
    };
}

function createChannel(rate, impulse, channel) {
    const length = Math.min(impulse.length, Math.ceil(rate * 0.018));
    const kernel = new Float32Array(length);
    for (let i = 0; i < length; i++) {
        kernel[i] = impulse[i] * 44100 / rate * Math.min(1, (length-i)/(rate*0.002));
    }
    // Musical 4x12 V30 tone stack: tight low-end punch, controlled boxiness, full body, V30 bite.
    peak(kernel, rate, 115, 1.4, 6.5);
    peak(kernel, rate, 260, 1.4, -3.5);
    peak(kernel, rate, 680, 0.9, -3.0);
    peak(kernel, rate, channel ? 2450 : 2150, 0.9, 5.0);
    peak(kernel, rate, channel ? 4400 : 4100, 1.8, 3.0);
    let energySum = 0;
    for (let i = 0; i < length; i++) energySum += kernel[i] * kernel[i];
    if (energySum > 1e-12) {
        const norm = 1.85 / Math.sqrt(energySum);
        for (let i = 0; i < length; i++) kernel[i] *= norm;
    }
    const history = new Float32Array(length*2);
    const pole = hz => 1 - Math.exp(-2*Math.PI*hz/rate);
    const bass = pole(95), mudCut = pole(320), midPush = pole(850), dc = pole(60), air = pole(3600);
    const tone = [pole(3400), pole(5200), pole(6800)];
    const gain = [14, 38, 78];
    const release = pole(8);
    const attack = pole(90), recovery = pole(14), sustain = pole(6);
    let low, mud, push, offset, treble, top, last, lastStage, position, envelope, power, average, onset, crest;
    function reset() {
        history.fill(0);
        low = mud = push = offset = treble = top = last = lastStage = position = envelope = power = average = onset = crest = 0;
    }
    reset();
    function clip(x) {
        // Three-stage asymmetric tube saturation for dense harmonic weight without fizz.
        const s1 = Math.tanh(x);
        const s2 = Math.tanh(s1 * (1.85 + 0.38 * s1));
        return Math.tanh(s2 * (1.35 - 0.18 * s2));
    }
    function process(samples, mix) {
        const drive = gain[mix.drive] * (channel ? 0.96 : 1);
        const cutoff = tone[mix.cabinet];
        const level = 0.088 * mix.volume * Math.min(1, 1+(channel ? mix.pan : -mix.pan));
        for (let i = channel; i < samples.length; i += 2) {
            const input = samples[i];
            envelope = Math.max(Math.abs(input), envelope*(1-release));
            average += sustain*(Math.abs(input)-average);
            onset += attack*(Math.abs(input)-onset);
            low += bass*(input-low);
            const tight = input - low;
            mud += mudCut*(tight-mud);
            push += midPush*(tight-push);
            // Tube-screamer style pre-shaping: tighten low mud and push upper-mid pick bite into distortion.
            const pre = drive * (tight - 0.22*mud + 0.55*(tight - push));
            // Two samples per input frame through the asymmetric preamp.
            const a = clip((last + pre) * 0.5);
            const b = clip(pre);
            last = pre;
            const stage = (lastStage+2*a+b)*0.25;
            lastStage = b;
            offset += dc*(stage-offset);
            const centered = stage - offset;
            treble += air*(centered-treble);
            top += cutoff*(centered + 0.65*(centered-treble)-top);
            if (--position < 0) position = length-1;
            history[position] = history[position+length] = top;
            let cab = 0;
            for (let j = 0; j < length; j++) cab += kernel[j]*history[position+j];
            const energy = cab*cab;
            power += (energy > power ? 2*recovery : recovery)*(energy-power);
            const pick = Math.max(0, Math.min(1, (onset-average)/(0.02+average)));
            cab *= Math.min(1, envelope*140) / Math.sqrt(0.45 + 0.22*power);
            crest += attack*(cab*cab-crest);
            // Dry close-miked 4x12 cabinet output with zero room slapback echo.
            const accent = Math.max(0, onset - 0.14 - average*0.15);
            const force = Math.min(2.6, 0.95 + 3.2*onset + 28*accent);
            const direct = cab*force*(1 + 0.14*pick) / Math.sqrt(1 + 0.12*Math.max(0,crest-4));
            samples[i] = Math.tanh(level*direct);
        }
    }
    return {process, reset};
}

export function createGuitarFx(rate) {
    const pole = hz => 1 - Math.exp(-2 * Math.PI * hz / rate);
    const lowPole = pole(140), midPole = pole(460), highPole = pole(3400), dampPole = pole(4200);
    const revL1 = new Float32Array(Math.round(rate * 0.029));
    const revL2 = new Float32Array(Math.round(rate * 0.043));
    const revR1 = new Float32Array(Math.round(rate * 0.031));
    const revR2 = new Float32Array(Math.round(rate * 0.047));
    const chorusBufL = new Float32Array(Math.round(rate * 0.035));
    const chorusBufR = new Float32Array(Math.round(rate * 0.035));
    let iL1 = 0, iL2 = 0, iR1 = 0, iR2 = 0, cIdx = 0, phase = 0;
    let lLow = 0, lMid = 0, lHigh = 0, rLow = 0, rMid = 0, rHigh = 0;
    let dampL = 0, dampR = 0;

    function reset() {
        revL1.fill(0); revL2.fill(0); revR1.fill(0); revR2.fill(0);
        chorusBufL.fill(0); chorusBufR.fill(0);
        iL1 = iL2 = iR1 = iR2 = cIdx = phase = 0;
        lLow = lMid = lHigh = rLow = rMid = rHigh = dampL = dampR = 0;
    }

    function process(samples, mode) {
        const isClean = mode === 'clean';
        const isSteel = mode === 'steel';
        const lowBoost = isSteel ? 0.24 : isClean ? 0.18 : 0.14;
        const midCut = isSteel ? -0.18 : isClean ? -0.12 : -0.08;
        const airBoost = isSteel ? 0.36 : isClean ? 0.30 : 0.12;
        // Keep clean electric completely dry (no room echo or slapback chorus); gentle wood ambience only on acoustics.
        const roomMix = isClean ? 0 : isSteel ? 0.09 : 0.08;
        const feedback = isClean ? 0 : 0.22;
        const chorusMix = isClean ? 0 : isSteel ? 0.05 : 0.03;
        const lfoInc = (2 * Math.PI * 0.32) / rate;
        const cLen = chorusBufL.length;

        for (let i = 0; i < samples.length; i += 2) {
            let xL = samples[i];
            let xR = samples[i + 1];

            // Gentle tube warmth on clean electric (even harmonics without grit).
            if (isClean) {
                xL = Math.tanh(xL * 1.18 + 0.08 * xL * xL);
                xR = Math.tanh(xR * 1.18 + 0.08 * xR * xR);
            }

            // 3-band body / box-cut / sparkle EQ.
            lLow += lowPole * (xL - lLow);
            lMid += midPole * (xL - lLow - lMid);
            lHigh += highPole * (xL - lHigh);
            const eqL = xL + lowBoost * lLow + midCut * lMid + airBoost * (xL - lHigh);

            rLow += lowPole * (xR - rLow);
            rMid += midPole * (xR - rLow - rMid);
            rHigh += highPole * (xR - rHigh);
            const eqR = xR + lowBoost * rLow + midCut * rMid + airBoost * (xR - rHigh);

            // Subtle acoustic body stereo width; clean electric uses slight L/R cabinet brilliance tilt with zero delay.
            let chL = eqL;
            let chR = eqR;
            if (isClean) {
                chL = eqL + 0.06 * (xL - lHigh);
                chR = eqR - 0.04 * (xR - rHigh) + 0.04 * rLow;
            } else {
                chorusBufL[cIdx] = eqL;
                chorusBufR[cIdx] = eqR;
                phase += lfoInc;
                if (phase > 6.2831853) phase -= 6.2831853;
                const mod = Math.sin(phase);
                const dL = (0.011 + 0.0022 * mod) * rate;
                const dR = (0.013 - 0.0022 * mod) * rate;
                const pL = (cIdx - Math.floor(dL) + cLen) % cLen;
                const pR = (cIdx - Math.floor(dR) + cLen) % cLen;
                chL = eqL + chorusMix * chorusBufR[pL];
                chR = eqR + chorusMix * chorusBufL[pR];
                if (++cIdx === cLen) cIdx = 0;
            }

            if (roomMix > 0) {
                const tapL = 0.55 * revL1[iL1] + 0.45 * revL2[iL2];
                const tapR = 0.55 * revR1[iR1] + 0.45 * revR2[iR2];
                dampL += dampPole * (tapL - dampL);
                dampR += dampPole * (tapR - dampR);
                revL1[iL1] = chL + feedback * dampR;
                revL2[iL2] = chL - feedback * 0.85 * dampL;
                revR1[iR1] = chR + feedback * dampL;
                revR2[iR2] = chR - feedback * 0.85 * dampR;
                if (++iL1 === revL1.length) iL1 = 0;
                if (++iL2 === revL2.length) iL2 = 0;
                if (++iR1 === revR1.length) iR1 = 0;
                if (++iR2 === revR2.length) iR2 = 0;

                samples[i] = Math.tanh((chL + roomMix * dampL) * 0.96);
                samples[i + 1] = Math.tanh((chR + roomMix * dampR) * 0.96);
            } else {
                samples[i] = Math.tanh(chL * 0.98);
                samples[i + 1] = Math.tanh(chR * 0.98);
            }
        }
    }

    return { process, reset };
}

export async function connectAmp(output, currentMix, currentGuitarFx = null) {
    const context = output?.context;
    if (!context?.decodeAudioData || !output.addSamples || !output.resetSamples) return null;
    let amp = null;
    try {
        const response = await fetch(new URL('./4x12_straight.wav', import.meta.url));
        if (response.ok) {
            const buffer = await context.decodeAudioData(await response.arrayBuffer());
            amp = createAmp(context.sampleRate, buffer.getChannelData(0));
        }
    } catch (error) {
        console.warn('Cabinet impulse unavailable, using guitar room FX only', error);
    }
    const guitarFx = createGuitarFx(context.sampleRate);
    const add = output.addSamples, reset = output.resetSamples;
    output.addSamples = function(samples) {
        const mix = currentMix?.();
        if (mix && amp) amp.process(samples, mix);
        else {
            const fx = currentGuitarFx?.();
            if (fx) guitarFx.process(samples, fx);
        }
        add.call(this, samples);
    };
    output.resetSamples = function() {
        amp?.reset();
        guitarFx.reset();
        reset.call(this);
    };
    return () => {
        output.addSamples = add;
        output.resetSamples = reset;
    };
}

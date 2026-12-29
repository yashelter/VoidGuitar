"""Generate original, offline SF2 instrument samples for the tab player."""

import math
from functools import lru_cache
import random
import struct
from pathlib import Path

RATE = 22050
TAU = math.tau
ROOTS = (35, 47, 59, 71, 83)
PROGRAMS = (24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 48, 49)
DRUMS = (36, 38, 42, 44, 45, 46, 47, 49, 50, 51)
OUTPUT = Path(__file__).resolve().parents[1] / "src/VoidGuitar.UI/wwwroot/lib/alphatab/soundfont/studio.sf2"


def pack(fmt, *values):
    return struct.pack("<" + fmt, *values)


def name(value):
    return value.encode("ascii")[:19].ljust(20, b"\0")


def chunk(tag, data):
    return tag + pack("I", len(data)) + data + (b"\0" if len(data) % 2 else b"")


def group(tag, kind, data):
    return chunk(tag, kind + data)


def sample(program, root, drum=False, drive_level=2, cabinet=1):
    rng = random.Random(program * 1000 + root)
    frequency = 440 * 2 ** ((root - 69) / 12)
    duration = 1.9 if not drum else (1.2 if root in (49, 51) else 0.48)
    result = []
    phase = 0.0
    low = 0.0
    high = 0.0
    previous_noise = 0.0
    for index in range(int(RATE * duration)):
        time = index / RATE
        noise = rng.uniform(-1, 1)
        if drum:
            if root == 36:
                phase += TAU * (48 + 110 * math.exp(-time * 35)) / RATE
                value = math.sin(phase) * math.exp(-time * 11) + noise * math.exp(-time * 100) * .15
            elif root in (45, 47, 50):
                phase += TAU * frequency / RATE
                value = (math.sin(phase + 2 * math.exp(-time * 25)) + .15 * noise) * math.exp(-time * 9)
            else:
                decay = 13 if root == 38 else (5 if root in (46, 49, 51) else 35)
                value = (noise - previous_noise * .7) * math.exp(-time * decay)
                if root == 38:
                    value += .3 * math.sin(TAU * 180 * time) * math.exp(-time * 22)
            previous_noise = noise
        else:
            phase = TAU * frequency * time
            if program in (48, 49):
                attack = min(1, time * 12)
                vibrato = phase + .012 * math.sin(TAU * 5 * time)
                value = sum(math.sin(vibrato * h) * math.exp(-h / 4) / h ** .5 for h in range(1, 9))
                value *= attack * math.exp(-time * .45)
            else:
                nylon = program == 24
                bass = program in (32, 33, 34, 35)
                bright = 2.8 if nylon else (6.0 if bass else 10.0)
                decay = 2.1 if bass else (3.1 if nylon else 2.2)
                value = sum(
                    math.sin(phase * h * (1 + .00008 * h * h) + .11 * h)
                    * math.exp(-h / bright) * math.exp(-time * (decay + .16 * h))
                    / h ** (.8 if nylon else .45)
                    for h in range(1, min(24, int(RATE / (2 * frequency))) + 1)
                )
                value += (noise - previous_noise * .7) * math.exp(-time * 65) * (.12 if nylon else .38)
                previous_noise = noise
                if program in (28, 29, 30, 31):
                    drive = {28: 1.5, 29: 4.0, 30: (1.5, 4.0, 10.0)[drive_level], 31: 2.3}[program]
                    value = math.tanh(value * drive) + .12 * math.tanh(value * drive * 3)
                    high += .035 * (value - high)
                    value -= high
                    low += (.48, .65, .82)[cabinet] * (value - low)
                    value = low * 1.25
            value *= min(1, time * 700) * min(1, (duration - time) * 12)
        result.append(max(-32760, min(32760, int(value * 16500))))
    return pack(str(len(result)) + "h", *result), len(result)


def generate(output=OUTPUT, guitar=None, di=False, second=None):
    samples = bytearray()
    headers = bytearray()
    presets = bytearray()
    preset_bags = bytearray()
    preset_gens = bytearray()
    instruments = bytearray()
    instrument_bags = bytearray()
    instrument_gens = bytearray()
    zone_count = 0
    sample_count = 0
    all_presets = [(program, 0, 2, 1) for program in PROGRAMS] + [(0, 128, 2, 1)]
    all_presets += [(30, 1 + drive * 3 + cabinet, drive, cabinet)
                    for drive in range(3) for cabinet in range(3)]
    if guitar:
        all_presets = [(30, 21 + drive * 3 + cabinet, drive, cabinet)
                       for drive in range(3) for cabinet in range(3)]
    if di:
        all_presets.append((30, 30, 0, 0))
    for preset_index, (program, bank, drive, cabinet) in enumerate(all_presets):
        presets += name("Studio " + str(program)) + pack("HHHIII", program, bank, preset_index, 0, 0, 0)
        preset_bags += pack("HH", preset_index, 0)
        preset_gens += pack("HH", 41, preset_index)
        instruments += name("Studio " + str(program)) + pack("H", zone_count)
        roots = DRUMS if bank == 128 else ROOTS
        if guitar:
            roots = sorted(guitar)
        stereo = second is not None and bank == 30
        first_sample = sample_count
        starts = {}
        for root in roots:
            if di and bank == 30:
                starts[root] = sample_count
                voices = [render_clean(x, i % 4 < 2) for i, x in enumerate(guitar[root])]
                if stereo:
                    voices.extend(render_clean(x, i % 4 < 2) for i, x in enumerate(second[root]))
            elif di:
                starts[root] = sample_count
                voices = [render_di(x, drive, cabinet, i % 4 < 2, i % 2 == 1) for i, x in enumerate(guitar[root])]
            elif guitar:
                voices = render_electric(guitar[root], drive, cabinet)
            else:
                voices = [sample(program, root, bank == 128, drive, cabinet)[0]]
            for data in voices:
                start = len(samples) // 2
                length = len(data) // 2
                samples += data + bytes(46 * 2)
                headers += name("Voice " + str(sample_count)) + pack(
                    "IIIIIBbHH", start, start + length, start, start + length,
                    RATE, root, 0, 0, 1
                )
                sample_count += 1

        # Alternate adjacent recordings at their original tuning centers. The
        # synth transposes to the requested pitch, including dropped tunings.
        layers = [(0, 127, 0, False)]
        if di:
            layers = [(base + i*2, base + i*2 + 1, i, i < 2)
                      for base in range(0, 128, 8) for i in range(4)]
        elif guitar:
            layers = [(base + lo, base + hi, offset, lo < 8)
                      for base in range(0, 128, 16)
                      for lo, hi, offset in [(0, 2, 0), (3, 5, 1), (6, 7, -1),
                                              (8, 10, 0), (11, 13, 1), (14, 15, -1)]]
        for lo, hi, offset, damped in layers:
            keys = roots[offset % 3::3] if guitar and not di else roots
            for i, root in enumerate(keys):
                low_key = 0 if i == 0 else (keys[i - 1] + root) // 2 + 1
                high_key = 127 if i == len(keys) - 1 else (root + keys[i + 1]) // 2
                zone = pack("HH", 43, low_key | high_key << 8)
                if guitar:
                    zone += pack("HH", 44, lo | hi << 8)
                release = (-4300 if damped else -1850) if guitar else -1800
                if di:
                    release = 1180 if damped else 740
                zone += pack("Hh", 38, release)
                index = first_sample + roots.index(root) * (2 if guitar else 1) + int(damped)
                if di:
                    # Adjacent velocity bands alternate attacks without extra SF2 zones.
                    alternate = (lo // 8) % 2 == 0 and offset + 4 < len(guitar[root])
                    index = starts[root] + offset + (4 if alternate else 0)
                for channel in range(2 if stereo else 1):
                    instrument_bags += pack("HH", len(instrument_gens) // 4, 0)
                    instrument_gens += zone
                    if stereo:
                        instrument_gens += pack("Hh", 17, 500 if channel else -500)
                    instrument_gens += pack("HH", 53, index + (len(guitar[root]) if channel else 0))
                    zone_count += 1
    presets += name("EOP") + pack("HHHIII", 0, 0, len(all_presets), 0, 0, 0)
    preset_bags += pack("HH", len(all_presets), 0)
    preset_gens += pack("HH", 0, 0)
    instruments += name("EOI") + pack("H", zone_count)
    instrument_bags += pack("HH", len(instrument_gens) // 4, 0)
    instrument_gens += pack("HH", 0, 0)
    headers += name("EOS") + bytes(26)
    info = chunk(b"ifil", pack("HH", 2, 1)) + chunk(b"isng", b"EMU8000\0") + chunk(b"INAM", b"VoidGuitar Studio\0")
    pdta = b"".join(chunk(tag, data) for tag, data in (
        (b"phdr", presets), (b"pbag", preset_bags), (b"pmod", bytes(10)),
        (b"pgen", preset_gens), (b"inst", instruments), (b"ibag", instrument_bags),
        (b"imod", bytes(10)), (b"igen", instrument_gens), (b"shdr", headers)
    ))
    body = b"sfbk" + group(b"LIST", b"INFO", info) + group(b"LIST", b"sdta", chunk(b"smpl", samples)) + group(b"LIST", b"pdta", pdta)
    output.parent.mkdir(exist_ok=True, parents=True)
    temporary = output.with_suffix(".sf2.tmp")
    temporary.write_bytes(b"RIFF" + pack("I", len(body)) + body)
    temporary.replace(output)


def load_attacks(archive):
    import struct
    import zipfile
    import numpy as np
    from scipy import signal

    attacks = {}
    with zipfile.ZipFile(archive) as bank:
        for up, label in enumerate(['Hard Down', 'Up Strums']):
            data = bank.read(f'Laviera Guitar Headstocks/Instruments/Superstrat {label}.fmsi')
            if not data.startswith(b'FMSINST1'):
                raise ValueError('Expected Laviera Guitar Headstocks v1.0.0')
            for take in range(4):
                sound_id = (746269 if up else 746262) + take
                filename = f'Laviera_{sound_id}_midi60_v1_rr{take+1}_sus.wav'.encode()
                pos = data.index(filename)
                rate, frames = struct.unpack_from('<dI', data, pos-12)
                if rate != 44100 or frames < 2048:
                    raise ValueError('Unexpected pick recording format')
                # FMSINST1 stores planar float PCM. Both channels are identical.
                x = np.frombuffer(data, dtype='<f4', offset=pos+len(filename), count=2048)
                x = signal.resample_poly(x, 1, 2)
                x = signal.sosfilt(signal.butter(2, (1600, 6800), 'bandpass', fs=RATE, output='sos'), x)
                # Use only the contact transient, excluding the headstock resonance.
                x = x[np.argmax(abs(x) > 0.02):][:int(RATE * 0.014)]
                x *= np.exp(-np.arange(len(x)) / (RATE * 0.004))
                attacks[up, take] = x / np.max(abs(x))
    return attacks


def load_di(archive, picks, strokes=None, second=None):
    import io
    import re
    import zipfile
    import soundfile
    import numpy as np
    from scipy import signal

    notes = {}
    attacks = load_attacks(picks)
    with zipfile.ZipFile(archive) as bank:
        folder = 'geoffs-guitar-di/'
        tunings = {}
        for path in bank.namelist():
            if path.startswith(folder + 'per-string/') and path.endswith('.sfz'):
                for cents, filename in re.findall(r'tune=([-\d.]+) sample=(\S+)', bank.read(path).decode()):
                    tunings[filename] = float(cents)
        for string, key in [('LowE',40), ('A',45), ('D',50), ('G',55), ('B',59), ('HighE',64)]:
            frets = [0,4,7,10,13,19,22] if key == 64 else [0,1,4] if key < 55 else [0,1]
            for fret in frets:
                root = key + fret
                notes[root] = []
                for layer, suffix in enumerate(['mute_hard', 'mute_med', 'hard', 'med']):
                    name = f'{string}_f{fret:02}_{suffix}.flac'
                    custom = ('pm-' if layer < 2 else '') + ('up' if layer % 2 else 'down')
                    path = strokes / f'{root}-{custom}.wav' if strokes else None
                    if path and path.exists():
                        audio, rate = soundfile.read(path)
                        cents = 0
                    else:
                        audio, rate = soundfile.read(io.BytesIO(bank.read(folder + 'Samples/' + name)))
                        cents = tunings[name]
                    if audio.ndim == 2:
                        audio = audio.mean(axis=1)
                    audio = audio[:int(rate * (1.05 if layer < 2 else 3.8))]
                    if len(audio) < rate // 10 or np.std(audio[:rate // 10]) < 0.0001:
                        raise ValueError(f'No attack in {root}-{custom}')
                    x = signal.resample_poly(audio, RATE, rate)
                    x = signal.resample(x, round(len(x) / 2**(cents / 1200)))
                    notes[root].append(x)
                if second is not None:
                    second[root] = []
                    for i in range(8 if root <= 45 else 6):
                        layer = i % 4
                        # Pair different takes of the same fret. Preserve stroke
                        # direction while varying pick contact and initial tension.
                        custom = ('pm-' if layer < 2 else '') + ('up' if layer % 2 else 'down')
                        supplied = strokes and (strokes / f'{root}-{custom}.wav').exists()
                        opposite = custom.replace('up', 'down') if layer % 2 else custom.replace('down', 'up')
                        preserve = supplied or (strokes and (strokes / f'{root}-{opposite}.wav').exists())
                        other = notes[root][layer] if preserve else notes[root][layer ^ 1]
                        frames = np.arange(len(other))
                        cents = (2.5 if i < 4 else -3.5) + (root % 3 - 1)
                        lag = (3 + (root*3 + i*5) % 9) * RATE / 1000
                        take = np.interp(frames * 2**(cents/1200), frames, other)
                        if not supplied:
                            pick = attacks[layer % 2, (root + layer//2 + 1 + 2*(i//4)) % 4]
                            take[:len(pick)] += pick * np.std(take[:RATE//10])
                        second[root].append(np.pad(take, (round(lag), 0)))
                for layer, x in enumerate(notes[root].copy()):
                    custom = ('pm-' if layer < 2 else '') + ('up' if layer % 2 else 'down')
                    if strokes and (strokes / f'{root}-{custom}.wav').exists():
                        if layer < 2 or root <= 45:
                            notes[root].append(x)
                        continue
                    take = (root + layer // 2) % 4
                    level = np.std(x[:RATE // 10])
                    if layer < 2 or root <= 45:
                        # A slightly sharper initial deflection settles back to pitch.
                        frames = np.arange(len(x))
                        alt = np.interp(frames + 4*(1-np.exp(-frames/(RATE*0.044))), frames, x)
                        pick = attacks[layer % 2, (take + 2) % 4]
                        alt[:len(pick)] += pick * level * 0.84
                        notes[root].append(alt)
                    attack = attacks[layer % 2, take]
                    x[:len(attack)] += attack * level * 1.15
    return notes


def render_clean(source, muted):
    import numpy as np
    from scipy import signal

    x = signal.sosfilt(signal.butter(2, 45, 'highpass', fs=RATE, output='sos'), source)
    x *= 0.125 / max(np.std(x[:RATE//10]), 0.001)
    if muted:
        t = np.arange(len(x))/RATE
        # Feed the pick edge into the amp before saturation masks it.
        edge = signal.sosfilt(signal.butter(1, 900, 'highpass', fs=RATE, output='sos'), x)
        x += edge * (0.65 + 1.2*np.exp(-42*t))
        x *= 1.35*np.exp(-0.3*t - 10*np.maximum(0, t-0.19))
    x[:12] *= np.linspace(0, 1, 12)
    fade = min(len(x)//3, RATE//4)
    x[-fade:] *= np.linspace(1, 0, fade)**2
    return (np.tanh(x) * 32767).astype('<i2').tobytes()


@lru_cache(maxsize=1)
def speaker_response():
    import numpy as np
    from scipy import signal

    # Minimum phase keeps the pick transient aligned with the MIDI attack.
    hz = [0, 85, 155, 195, 260, 380, 660, 1050, 1550, 2100, 2900, 3800, 4900, 6300, RATE//2]
    gain_db = [-10, -5, -2.6, -4.5, -15.5, -10.5, -12, -7, -2.5, 2, 16, 18, 17, 6, -30]
    linear = signal.firwin2(513, hz, 10**(np.array(gain_db)/10), fs=RATE)
    return signal.minimum_phase(linear)


def render_di(source, drive, cabinet, muted, up=False):
    import numpy as np
    from scipy import signal

    def band(x, hz, kind, order=2):
        return signal.sosfilt(signal.butter(order, hz, kind, fs=RATE, output='sos'), x)

    x = source / np.std(source[:RATE // 10])
    # Tighten the bass before clipping, then restore speaker resonance after it.
    x = band(x, 65, 'highpass')
    x += 1.7 * band(x, 680, 'highpass', 1)
    x = signal.resample_poly(x, 4, 1)
    x = np.tanh(x * (0.28, 0.75, 1.65)[drive])
    x = np.tanh(1.7*x + 0.14*x*x)
    x = band(signal.resample_poly(x, 1, 4), 58, 'highpass')
    x += 0.72 * band(x, (85, 180), 'bandpass')
    x += 0.48 * band(x, (1400, 2900), 'bandpass')
    x = signal.lfilter(speaker_response(), [1], x)
    x = band(x, (4000, 5400, 6500)[cabinet], 'lowpass', 5)
    t = np.arange(len(x)) / RATE
    x *= 1 - (0.32 if muted else 0.55)*np.exp(-100*t)
    # A single pick spike must not set the gain of the whole sustained note.
    # Limit gain recovery so a dying string cannot bring up the DI noise floor.
    from scipy.ndimage import uniform_filter1d
    rms = np.sqrt(np.maximum(uniform_filter1d(x*x, RATE//32), 0))
    body = np.median(rms[RATE//50:RATE//10])
    envelope = np.maximum(rms, max(0.025, body*0.52))
    x *= 0.145 / (envelope**0.8 * max(body, 0.025)**0.2)
    if muted:
        x *= 1 + (0.18 if up else 0.95)*np.exp(-45*t)
        x *= np.exp(-0.5*t - 4.0*np.maximum(0, t-0.18))
    else:
        x *= np.exp(-0.43*t)
    # Limit only the crest of a hard pick. Scaling the entire take by its
    # loudest sample makes the stronger downstroke quieter than the upstroke.
    peaks = np.abs(x) > 0.70
    x[peaks] = np.sign(x[peaks]) * (0.70 + 0.24*np.tanh((np.abs(x[peaks])-0.70)/0.24))
    x[:12] *= np.linspace(0, 1, 12)
    fade = min(len(x)//3, RATE//4)
    x[-fade:] *= np.linspace(1, 0, fade)**2
    return (x * 32767).astype('<i2').tobytes()


def load_electric(directory):
    import io
    import re
    import soundfile
    from scipy import signal

    notes = {}
    for path in directory.glob("*DARK STAR METAL_*OGG.wav"):
        match = re.search(r"_([A-G])(#?)(\d)OGG$", path.stem)
        if not match:
            continue
        letter, sharp, octave = match.groups()
        key = 12 * (int(octave) + 1) + "C D EF G A B".index(letter) + bool(sharp)
        raw = path.read_bytes()
        # FL's legacy WAV container holds a complete Vorbis stream.
        audio, rate = soundfile.read(io.BytesIO(raw[raw.index(b"OggS"):]))
        if audio.ndim == 2:
            audio = audio.mean(axis=1)
        notes[key] = signal.resample_poly(audio[:rate * 4], RATE, rate)
    if sorted(notes) != list(range(40, 85)):
        raise ValueError("Expected the complete E2–C6 Electric Guitar 01 multisample")
    return notes


def render_electric(source, drive, cabinet):
    import numpy as np
    from scipy import signal

    def filter_band(x, frequency, kind, order):
        return signal.sosfilt(signal.butter(order, frequency, kind, fs=RATE, output="sos"), x)

    # The source already has amp distortion. Preserve its attack and apply
    # additional saturation at 4x sample rate to avoid folding highs into the mids.
    x = filter_band(source, 65, "highpass", 2)
    x = signal.resample_poly(x, 4, 1)
    x = np.tanh(x * (0.85, 1.4, 2.1)[drive])
    x = signal.resample_poly(x, 1, 4)
    x = filter_band(x, (3800, 5100, 6500)[cabinet], "lowpass", 4)
    x += (0.55, 0.35, 0.12)[cabinet] * filter_band(x, (90, 260), "bandpass", 2)
    # Keep the pick transient, then let upper harmonics die faster than the body.
    t = np.arange(len(x)) / RATE
    body = filter_band(x, 1150, "lowpass", 2)
    high = x - body
    ringing = (body + high * (0.43 + 0.57 * np.exp(-3.2*t))) * (
        0.78 * np.exp(-0.56*t) + 0.22 * np.exp(-16*t))
    # Palm pressure shortens the string and emphasizes a brief low-mid thump.
    thump = filter_band(x, (78, 340), "bandpass", 2)
    muted = (0.65 * body + 1.35 * thump + high * (0.15 + 0.85*np.exp(-56*t))) * np.exp(-16*t)
    muted = muted[:int(RATE * 0.32)]
    for voice, level in [(ringing, 0.245), (muted, 0.225)]:
        voice *= min(0.94 / np.max(abs(voice)), level / np.std(voice[:RATE // 20]))
        voice[:12] *= np.linspace(0, 1, 12)
        # Short early reflections add depth without smearing the next attack.
        dry = voice.copy()
        for delay, gain in [(0.011, 0.075), (0.019, -0.055), (0.033, 0.033)]:
            shift = int(RATE * delay)
            voice[shift:] += gain * dry[:-shift]
        voice *= min(1, 0.97 / np.max(abs(voice)))
    muted[-256:] *= np.linspace(1, 0, 256)
    x = ringing
    fade = min(len(x) // 3, RATE // 2)
    x[-fade:] *= np.linspace(1, 0, fade) ** 2
    return [(v * 32767).astype("<i2").tobytes() for v in (ringing, muted)]


if __name__ == "__main__":
    import argparse
    import os
    parser = argparse.ArgumentParser()
    parser.add_argument("--electric", type=Path, help="Local FL Studio Electric Guitar 01 folder")
    parser.add_argument("--di", type=Path, help="Geoff's Guitar DI v1.0 ZIP")
    parser.add_argument("--picks", type=Path, help="Laviera Guitar Headstocks v1.0.0 ZIP")
    parser.add_argument("--strokes", type=Path, help="Directional WAV overrides")
    args = parser.parse_args()
    if args.di:
        if not args.picks:
            parser.error("--di requires --picks")
        second = {}
        guitar = load_di(args.di, args.picks, args.strokes, second)
        generate(Path(os.environ["LOCALAPPDATA"]) / "VoidGuitar" / "electric-live.sf2",
                 guitar, di=True, second=second)
    elif args.electric:
        generate(Path(os.environ["LOCALAPPDATA"]) / "VoidGuitar" / "electric-pick.sf2", load_electric(args.electric))
    else:
        generate()

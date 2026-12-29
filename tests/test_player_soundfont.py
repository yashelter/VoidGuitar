import runpy
import struct
import tempfile
import unittest
from unittest.mock import patch
from pathlib import Path

import numpy as np
from scipy import signal


bank = runpy.run_path(str(Path(__file__).resolve().parents[1] / 'scripts/generate-player-soundfont.py'))
rate = bank['RATE']


class GuitarBankTests(unittest.TestCase):
    def test_dry_zones_pair_distinct_takes_without_overflowing_sf2_indices(self):
        roots = [40,41,44,45,46,49,50,51,54,55,56,59,60,64,68,71,74,77,83,86]
        takes = {root: [None] * (8 if root <= 45 else 6) for root in roots}
        generate = bank['generate']
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'bank.sf2'
            with patch.dict(generate.__globals__, render_di=lambda *args: bytes(64),
                            render_clean=lambda *args: bytes(64)):
                generate(path, takes, di=True, second=takes)
            data = path.read_bytes()
        start = data.rindex(b'igen') + 8
        size = struct.unpack_from('<I', data, start-4)[0]
        self.assertLess(size//4, 65536)
        zones = np.frombuffer(data, dtype='<i2', count=size//2, offset=start).reshape(-1, 2)
        dry = zones[-20*64*10-1:-1].reshape(-1, 2, 5, 2)
        self.assertTrue(np.all(dry[:,0,:3] == dry[:,1,:3]))
        self.assertTrue(np.all(dry[:,:,3,1] == [-500,500]))
        self.assertTrue(np.all(dry[:,0,4,1] != dry[:,1,4,1]))

    def test_clean_bank_preserves_input_and_damps_muted_strings(self):
        t = np.arange(rate) / rate
        x = np.sin(2*np.pi*110*t)
        original = x.copy()
        def render(mute):
            return np.frombuffer(bank['render_clean'](x, mute), '<i2') / 32768
        clean, muted = render(False), render(True)
        np.testing.assert_array_equal(x, original)
        self.assertGreater(np.std(clean), 0.1)
        self.assertLess(np.std(muted[rate//2:]), 0.01)
        self.assertEqual(clean[-1], 0)

    def test_strong_pick_does_not_suppress_the_sustain(self):
        t = np.arange(rate // 2) / rate
        x = np.sin(2*np.pi*110*t) * np.exp(-3*t)
        x[:200] += 3*np.sin(2*np.pi*3100*t[:200])
        audio = np.frombuffer(bank['render_di'](x, 2, 1, False), '<i2') / 32768
        attack = np.std(audio[:rate//50])
        body = np.std(audio[rate//10:rate//5])
        self.assertGreater(body, 0.075)
        self.assertLess(attack, 2*body)

    def test_speaker_preserves_attack_and_scoops_midrange(self):
        response = bank['speaker_response']()
        _, h = signal.freqz(response, worN=[155, 660, 2900], fs=rate)
        bass, mids, presence = 20 * np.log10(abs(h))
        self.assertGreater(bass - mids, 8)
        self.assertGreater(presence - mids, 18)
        self.assertLess(np.argmax(abs(response)), rate // 1000)

    def test_mute_has_audible_body_and_shorter_tail_without_clipping(self):
        t = np.arange(rate // 2) / rate
        x = np.sin(2*np.pi*82.41*t) + 0.1*np.sin(2*np.pi*2300*t)
        x[30] += 10
        for drive in range(3):
            for cabinet in range(3):
                def render(muted):
                    pcm = bank['render_di'](x, drive, cabinet, muted)
                    audio = np.frombuffer(pcm, '<i2') / 32768
                    self.assertLess(max(abs(audio)), 0.97)
                    self.assertEqual(audio[-1], 0)
                    return audio

                ringing, muted = render(False), render(True)
                self.assertGreater(np.std(muted[rate//10:rate//5]), 0.06)
                tail = slice(rate//4, rate//3)
                self.assertLess(np.std(muted[tail]), np.std(ringing[tail]) * 0.85)


if __name__ == '__main__':
    unittest.main()

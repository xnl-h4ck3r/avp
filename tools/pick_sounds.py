"""Copy + normalize sampled SFX from the AvP (2010) game rip into assets/sfx.

Source: The Sounds Resource, PC / Aliens vs. Predator "Sound Effects" pack
(asset 925, media/assets/391/394526.zip), extracted to /tmp/avpsnd.
Personal use only. Each pick is peak-normalized and downmixed to mono.

Falls back cleanly: anything missing in the rip is simply skipped (the
app skips missing wavs too).
"""
import os
import subprocess
import tempfile
import numpy as np
from scipy.io import wavfile

SRC = '/tmp/avpsnd'
ASSETS = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'assets', 'sfx')

PICKS = {
    # melee impacts (wet splats)
    'hit1': 'character/human/impacts/blood/blood_splat_med_02.wav',
    'hit2': 'character/human/impacts/blood/blood_splat_lrg_01.wav',
    # victim pain vocals, mixed in on some hits
    'pain_alien': 'character/alien/vocals/aln_pain_small_02.wav',
    'pain_pred': 'character/predator/vocals/prd_hurt_medium_03.wav',
    # the inner-jaw headbite + the predator's death
    'bite': 'character/alien/special/alien_brainbite_in_direct.wav',
    'death_pred': 'character/predator/vocals/prd_death_scream_01.wav',
    # plasma caster sequence + the alien's death
    'lock': 'weapons/predator/plasma_caster/plasma_caster_locking_on_01.wav',
    'charge': 'weapons/predator/plasma_caster/plasma_caster_charge_05.wav',
    'laser': 'weapons/predator/plasma_caster/plasma_caster_shot_01.wav',
    'explode': 'weapons/predator/plasma_caster/plasma_bolt_explosion_01.wav',
    'death_alien': 'character/alien/vocals/aln_death_scream_21.wav',
    # winner-specific victory vocals
    'roar_pred': 'character/predator/vocals/prd_trophy_growl_01.wav',
    'roar_alien': 'character/alien/vocals/alien_hiss_scream_long_01.wav',
}


def main():
    os.makedirs(ASSETS, exist_ok=True)
    # clear out the old synthesized set so no stale names linger
    for f in os.listdir(ASSETS):
        if f.endswith('.wav'):
            os.remove(os.path.join(ASSETS, f))
    for name, rel in PICKS.items():
        path = os.path.join(SRC, rel)
        if not os.path.exists(path):
            print('MISSING', rel)
            continue
        # the rip is ADPCM-encoded; decode to PCM via ffmpeg first
        with tempfile.NamedTemporaryFile(suffix='.wav', delete=False) as tmp:
            tmp_path = tmp.name
        subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', path,
                        '-acodec', 'pcm_s16le', tmp_path], check=True)
        sr, data = wavfile.read(tmp_path)
        os.unlink(tmp_path)
        x = data.astype(np.float64)
        if x.ndim == 2:
            x = x.mean(axis=1)
        x /= np.abs(x).max() + 1e-9
        pcm = (x * 0.88 * 32767).astype(np.int16)
        wavfile.write(os.path.join(ASSETS, name + '.wav'), sr, pcm)
        print(f'{name}.wav  <- {rel}  ({len(x)/sr*1000:.0f}ms @ {sr}Hz)')


main()

import numpy as np
from scipy.io import wavfile
from scipy.signal import chirp
from scipy.signal.windows import tukey

fs = 48000
chirp_duration = 0.5   # 500 ms sweep
lead_in = 0.5          # 500 ms silence before (prevents DAC/speaker attack clipping)
lead_out = 0.5         # 500 ms silence after
f0 = 1000.0            # 1 kHz
f1 = 10000.0           # 10 kHz
amplitude = 0.85       # -1.4 dBFS headroom

# 1. Generate active chirp
n_chirp = int(fs * chirp_duration)
t_chirp = np.linspace(0, chirp_duration, n_chirp, endpoint=False)
chirp_signal = chirp(t_chirp, f0=f0, f1=f1, t1=chirp_duration, method='linear')

# 2. Apply Tukey window (5% ramp at start and end: ~12.5 ms fade in/out)
window = tukey(n_chirp, alpha=0.05)
chirp_signal = chirp_signal * window

# 3. Add lead-in / lead-out silence
n_lead_in = int(fs * lead_in)
n_lead_out = int(fs * lead_out)
full_signal = np.concatenate([
    np.zeros(n_lead_in),
    chirp_signal * amplitude,
    np.zeros(n_lead_out)
])

# 4. Export 16-bit PCM WAV
pcm16_data = (full_signal * 32767).astype(np.int16)
wavfile.write("research_audio_slate.wav", fs, pcm16_data)
print(f"Generated slate: {len(full_signal)/fs:.2f}s total ({chirp_duration}s chirp, {f0/1e3:.0f}-{f1/1e3:.0f} kHz)")

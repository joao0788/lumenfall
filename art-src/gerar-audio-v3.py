#!/usr/bin/env python3
"""LUMENFALL v0.5.0 — SFX e musicas originais sintetizados localmente.
Nenhum asset baixado. Gera WAV em /tmp e converte p/ OGG (ffmpeg) em Assets/."""
import math, os, random, struct, subprocess, wave

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'Assets')
SR = 22050
rng = random.Random(42)

def save_ogg(name, samples, q=3):
    samples = [max(-0.92, min(0.92, s)) for s in samples]
    wav = f'/tmp/lumen-{name}.wav'
    with wave.open(wav, 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes(b''.join(struct.pack('<h', int(s*32767)) for s in samples))
    ogg = os.path.join(OUT, name + '.ogg')
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', wav,
                    '-c:a', 'libvorbis', '-q:a', str(q), ogg], check=True)
    print(name, round(os.path.getsize(ogg)/1024), 'KB', round(len(samples)/SR, 2), 's')

def tone(dur, f0, f1=None, vol=0.5, shape='sine', attack=0.005):
    n = int(dur*SR); out = []
    phase = 0.0
    for i in range(n):
        t = i/SR; f = f0 + ((f1 or f0)-f0)*(i/n)
        phase += 2*math.pi*f/SR
        if shape == 'sine': v = math.sin(phase)
        elif shape == 'tri': v = 2/math.pi*math.asin(math.sin(phase))
        elif shape == 'square': v = 0.6*(1 if math.sin(phase) >= 0 else -1)
        else: v = math.sin(phase) + 0.35*math.sin(2*phase) + 0.12*math.sin(3*phase)
        env = min(1, t/attack) * (1 - i/n)**1.6
        out.append(v*vol*env)
    return out

def noise(dur, vol=0.5, lowpass=0.25, sweep=None):
    n = int(dur*SR); out = []; last = 0.0
    for i in range(n):
        a = lowpass if sweep is None else lowpass + (sweep-lowpass)*(i/n)
        last += a*((rng.random()*2-1) - last)
        out.append(last*vol*(1-i/n)**1.3*2.2)
    return out

def mix(*tracks):
    n = max(len(t) for t in tracks); out = [0.0]*n
    for t in tracks:
        for i, v in enumerate(t): out[i] += v
    return out

def seq(notes, note_dur=0.16, vol=0.4, shape='tri'):
    out = []
    for f in notes:
        seg = tone(note_dur*1.7, f, vol=vol, shape=shape) if f else [0.0]*int(note_dur*SR)
        start = len(out); out.extend([0.0]*int(note_dur*SR))
        for i, v in enumerate(seg):
            if start+i >= len(out): out.append(0.0)
            out[start+i] += v
    return out

# ---- SFX ----
save_ogg('sfx-pulo', tone(0.22, 380, 760, 0.42, 'tri'))
save_ogg('sfx-pulo-duplo', mix(tone(0.3, 620, 1240, 0.4, 'tri'),
                               tone(0.3, 930, 1860, 0.18, 'sine'), noise(0.18, 0.1, 0.6)))
save_ogg('sfx-pouso', mix(noise(0.14, 0.4, 0.12), tone(0.12, 110, 60, 0.4)))
save_ogg('sfx-dash', noise(0.28, 0.5, 0.05, sweep=0.85))
save_ogg('sfx-ataque', noise(0.16, 0.45, 0.9, sweep=0.08))
save_ogg('sfx-acerto', mix(tone(0.14, 900, 300, 0.45, 'square'), noise(0.1, 0.3, 0.5)))
save_ogg('sfx-dano', tone(0.3, 320, 110, 0.55, 'square'))
save_ogg('sfx-inimigo-morre', mix(tone(0.45, 700, 90, 0.45, 'tri'), noise(0.35, 0.3, 0.3)))
save_ogg('sfx-alerta', seq([880, 1174], 0.09, 0.3, 'square'))
save_ogg('sfx-brasa', seq([523, 659, 784, 1046, 1318], 0.14, 0.42))
save_ogg('sfx-banco', seq([392, 523, 659], 0.2, 0.38))
save_ogg('sfx-ui', tone(0.09, 660, 880, 0.3, 'tri'))
save_ogg('sfx-placa', seq([587, 880], 0.11, 0.28))
save_ogg('sfx-porta', mix(noise(0.5, 0.35, 0.08), tone(0.5, 90, 55, 0.4)))
save_ogg('sfx-agua', noise(0.4, 0.5, 0.35, sweep=0.1))
save_ogg('sfx-lava', noise(0.5, 0.4, 0.06, sweep=0.2))
save_ogg('sfx-morte', seq([440, 349, 262, 196], 0.24, 0.42))
save_ogg('sfx-vitoria', seq([523, 659, 784, 1046, 784, 1046, 1318, 1568], 0.19, 0.42))
save_ogg('sfx-planar', noise(0.6, 0.22, 0.5, sweep=0.15))
# passos por superficie: bosque grama, caverna pedra, canais molhado, forja metal, torre marmore
save_ogg('sfx-passo-0', noise(0.09, 0.32, 0.18))
save_ogg('sfx-passo-1', mix(noise(0.07, 0.3, 0.55), tone(0.06, 180, 120, 0.2)))
save_ogg('sfx-passo-2', noise(0.12, 0.34, 0.3, sweep=0.08))
save_ogg('sfx-passo-3', mix(noise(0.08, 0.28, 0.7), tone(0.1, 620, 590, 0.12, 'sine')))
save_ogg('sfx-passo-4', mix(noise(0.07, 0.26, 0.6), tone(0.08, 240, 200, 0.16)))

# ---- Musica ambiente em loop por area (pads + sinos pentatonicos) ----
AREAS = [
    # nome, acorde base (Hz), escala, andamento s/passo, brilho
    ('musica-bosque',  [196, 247, 294], [392, 440, 523, 587, 659, 784], 0.42, 0.16),
    ('musica-caverna', [147, 175, 220], [294, 349, 392, 440, 523],       0.55, 0.12),
    ('musica-canais',  [175, 220, 262], [349, 392, 466, 523, 587],       0.5,  0.13),
    ('musica-forja',   [131, 156, 196], [262, 311, 349, 392, 466],       0.46, 0.12),
    ('musica-torre',   [262, 330, 392], [523, 587, 659, 784, 880, 1046], 0.48, 0.17),
]
for name, chord, scale, step, vol in AREAS:
    steps = 32; total = int(steps*step*SR); out = [0.0]*total
    # pad: acorde com tremolo lento, loop perfeito (ciclos inteiros aprox.)
    for f in chord:
        for i in range(total):
            t = i/SR
            trem = 0.75 + 0.25*math.sin(2*math.pi*t/(steps*step)*2)
            fade = min(1, i/(SR*0.8), (total-i)/(SR*0.8))
            out[i] += (math.sin(2*math.pi*f*t) + 0.3*math.sin(2*math.pi*f*2*t)) * vol*0.5*trem*fade
    # melodia esparsa deterministica
    r = random.Random(hash(name) & 0xffff)
    idx = len(scale)//2
    for s in range(steps):
        if r.random() < 0.42: continue
        idx = max(0, min(len(scale)-1, idx + r.choice([-2,-1,-1,0,1,1,2])))
        seg = tone(step*2.6, scale[idx], vol=vol*1.5, shape='sine', attack=0.01)
        start = int(s*step*SR)
        for i, v in enumerate(seg):
            out[(start+i) % total] += v  # cauda dobra p/ inicio: loop sem corte
    save_ogg(name, out, q=2)
print('OK audio v0.5.0')

#!/usr/bin/env python3
"""LUMENFALL v0.5.0 — folhas de animacao expandidas a partir da arte v0.4.0.
Gera frames NOVOS e distintos (pose/respiracao/capa/pernas/giro/impacto),
mantendo grade 32x48 (Nara) e 32x32 (inimigos), nearest-neighbor.
Nara 256x240 (8x5): idle4 run8 pulo/apice/queda/pouso giro4 ataque3 dash3
agachar dano vitoria2 lume4 corte2 planar.
Inimigos 384x160 (12x5): chao4 voo4 ataque-chao ataque-voo dano morte."""
import os, hashlib
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
A = os.path.join(ROOT, 'Assets')

def cell(sheet, cw, ch, c, r):
    return sheet.crop((c*cw, r*ch, (c+1)*cw, (r+1)*ch)).copy()

def blank(w, h): return Image.new('RGBA', (w, h), (0,0,0,0))

def shift(im, dx, dy):
    out = blank(*im.size); out.alpha_composite(im, (dx, dy)); return out

def sway(im, amt, start=0.45):
    """Desloca progressivamente as linhas inferiores (capa/roupa balancando)."""
    w, h = im.size; out = blank(w, h)
    for y in range(h):
        t = max(0.0, (y/h - start) / (1-start))
        dx = round(amt * t * t)
        out.alpha_composite(im.crop((0, y, w, y+1)), (dx, y))
    return out

def lean(im, amt):
    """Inclina: topo desloca amt, pes fixos."""
    w, h = im.size; out = blank(w, h)
    for y in range(h):
        dx = round(amt * (1 - y/h))
        out.alpha_composite(im.crop((0, y, w, y+1)), (dx, y))
    return out

def squash(im, sx, sy):
    """Escala conteudo ancorado nos pes/centro (nearest)."""
    bbox = im.split()[3].getbbox()
    if not bbox: return im.copy()
    content = im.crop(bbox)
    nw = max(1, round(content.width*sx)); nh = max(1, round(content.height*sy))
    small = content.resize((nw, nh), Image.NEAREST)
    out = blank(*im.size)
    out.alpha_composite(small, ((im.width-nw)//2, im.height-nh))
    return out

def leg_swap(im, split=0.76):
    """Espelha a regiao das pernas (passo oposto) mantendo tronco/cabeca."""
    w, h = im.size; y0 = int(h*split)
    out = im.copy()
    legs = im.crop((0, y0, w, h)).transpose(Image.FLIP_LEFT_RIGHT)
    out.paste(blank(w, h-y0), (0, y0)); out.alpha_composite(legs, (0, y0))
    return out

def wing(im, amt):
    """Voadores/Lume: linhas superiores sobem/descem (batida de asa)."""
    w, h = im.size; out = blank(w, h)
    for y in range(h):
        dy = round(amt * max(0.0, 1 - y/(h*0.62)))
        out.alpha_composite(im.crop((0, y, w, y+1)), (0, y+dy))
    return out

def tint(im, rgb, k):
    px = im.load(); out = im.copy(); op = out.load()
    for y in range(im.height):
        for x in range(im.width):
            r,g,b,a = px[x,y]
            if a: op[x,y] = (int(r+(rgb[0]-r)*k), int(g+(rgb[1]-g)*k), int(b+(rgb[2]-b)*k), a)
    return out

def fade(im, k):
    out = im.copy(); a = out.split()[3].point(lambda v: int(v*k)); out.putalpha(a); return out

def spin(im, turns):
    """Giro do pulo duplo: rotacoes exatas de 90 graus (nearest, sem blur)."""
    if turns == 0: return squash(im, 0.94, 0.9)
    bbox = im.split()[3].getbbox(); content = im.crop(bbox)
    rot = content.transpose({1: Image.ROTATE_270, 2: Image.ROTATE_180, 3: Image.ROTATE_90}[turns])
    # encaixa na celula preservando proporcao
    scale = min((im.width-2)/rot.width, (im.height-2)/rot.height)
    nw, nh = max(1, round(rot.width*scale)), max(1, round(rot.height*scale))
    rot = rot.resize((nw, nh), Image.NEAREST)
    out = blank(*im.size)
    out.alpha_composite(rot, ((im.width-nw)//2, (im.height-nh)//2))
    return out

def eye_glow(im):
    """Olhos/alerta: pontos vermelhos brilhantes sobre pixels escuros altos."""
    out = im.copy(); px = out.load()
    placed = 0
    for y in range(4, im.height//2):
        for x in range(3, im.width-3):
            r,g,b,a = px[x,y]
            if a and r < 60 and g < 60 and b < 70 and placed < 6:
                # so em aglomerados escuros cercados de corpo
                if px[x-2,y][3] and px[x+2,y][3]:
                    px[x,y] = (255, 64, 48, 255); placed += 1
    return out

# ---------- NARA ----------
nara_old = Image.open(os.path.join(A, 'nara-pixel.png')).convert('RGBA')
def N(c, r): return cell(nara_old, 32, 48, c, r)
idle0, idle1 = N(0,0), N(1,0)
run = [N(2+i,0) for i in range(4)]
jump, fall = N(6,0), N(7,0)
dash, attack, hurt, victory = N(0,1), N(1,1), N(2,1), N(3,1)
lume0, lume1, slash = N(4,1), N(5,1), N(6,1)

idle = [idle0, sway(idle0, 1), idle1, sway(idle1, -1)]
run8 = []
for i, f in enumerate(run):
    run8.append(f)
    run8.append(shift(sway(leg_swap(f), 1 if i % 2 == 0 else -1), 0, -1 if i % 2 == 0 else 0))
apex = shift(sway(jump, 1), 0, -1)
land = squash(idle0, 1.14, 0.76)
crouch = lean(squash(idle0, 1.06, 0.84), 1)
spin4 = [spin(jump, t) for t in range(4)]
atk = [lean(shift(attack, -3, 0), -3), attack, lean(shift(attack, 2, 1), 2)]
dash3 = [lean(shift(dash, -2, 0), -2), dash, squash(dash, 1.16, 0.9)]
victory2 = [victory, shift(sway(victory, 1), 0, -2)]
lume4 = [lume0, wing(lume0, -3), lume1, wing(lume1, 3)]
slash2 = [slash, fade(slash.transpose(Image.FLIP_TOP_BOTTOM), 0.85)]
glide = lean(sway(fall, 2), 2)

frames = []
frames += idle + run8[:4]                    # linha 0: idle0-3 run0-3
frames += run8[4:] + [jump, apex, fall, land]  # linha 1: run4-7 pulo apice queda pouso
frames += spin4 + atk + [dash3[0]]           # linha 2: giro0-3 ataque0-2 dash0
frames += [dash3[1], dash3[2], crouch, hurt] + victory2 + lume4[:2]  # linha 3
frames += lume4[2:] + slash2 + [glide, lean(hurt, -2), squash(idle0, 1.1, 0.82), shift(victory, 0, -3)]  # linha 4
assert len(frames) == 40, len(frames)
sheet = blank(256, 240)
for i, f in enumerate(frames):
    sheet.alpha_composite(f, ((i % 8)*32, (i//8)*48))
sheet.save(os.path.join(A, 'nara-pixel.png'))
hashes = [hashlib.md5(f.tobytes()).hexdigest()[:8] for f in frames]
print('nara frames unicos:', len(set(hashes)), '/ 40')
for name, group in [('idle', idle), ('run', run8), ('spin', spin4), ('atk', atk), ('dash', dash3), ('lume', lume4)]:
    hs = {hashlib.md5(f.tobytes()).hexdigest() for f in group}
    print(' ', name, len(hs), '/', len(group), 'unicos')
    assert len(hs) == len(group), name

# ---------- INIMIGOS ----------
foe_old = Image.open(os.path.join(A, 'inimigos-pixel.png')).convert('RGBA')
out = blank(384, 160)
for area in range(5):
    g0, g1 = cell(foe_old, 32, 32, 0, area), cell(foe_old, 32, 32, 1, area)
    f0, f1 = cell(foe_old, 32, 32, 2, area), cell(foe_old, 32, 32, 3, area)
    ground = [g0, squash(leg_swap(g0), 1.05, 0.94), g1, shift(squash(leg_swap(g1), 0.96, 1.04), 0, -1)]
    fly = [f0, wing(f0, -3), f1, wing(f1, 3)]
    atk_g = eye_glow(lean(tint(g1, (255, 90, 60), 0.18), 3))
    atk_f = eye_glow(lean(tint(f1, (255, 90, 60), 0.18), 4))
    hurt_f = tint(g0, (255, 255, 255), 0.75)
    death = fade(squash(g0, 1.25, 0.45), 0.65)
    row = ground + fly + [atk_g, atk_f, hurt_f, death]
    hs = {hashlib.md5(f.tobytes()).hexdigest() for f in row}
    print('area', area, 'inimigo frames unicos:', len(hs), '/ 12')
    assert len(hs) == 12
    for i, f in enumerate(row):
        out.alpha_composite(f, (i*32, area*32))
out.save(os.path.join(A, 'inimigos-pixel.png'))
print('OK folhas v0.5.0')

#!/usr/bin/env python3
"""Harness da colisao one-way v0.5.0 (espelha MoveAndCollide do GameView.cs).
Grade de teste: plataforma tile2 em y=10, x=5..9 (topo=640); chao y=14.
Roda casos e compara com a regra antiga (prevBottom <= topo+1, 1 linha)."""
import math
Tile=64; PW=38; PH=96; DT=1/60
grid={}
for x in range(5,10): grid[(x,10)]=2
for x in range(0,20): grid[(x,14)]=1
def tile(tx,ty): return grid.get((tx,ty),1 if tx<0 or ty<0 else 0)

def step_new(px,py,vx,vy,was_grounded,drop=0):
    px+=vx*DT
    prevBottom=py+PH; py+=vy*DT; newBottom=py+PH
    grounded=False; onplat=False
    x0=math.floor((px+1)/Tile); x1=math.floor((px+PW-1)/Tile)
    if vy>=0:
        snap=12 if was_grounded else 0
        best=10**9; bestplat=False
        for ty in range(math.floor((prevBottom-16)/Tile), math.floor((newBottom+snap)/Tile)+1):
            top=ty*Tile
            if top<prevBottom-16 or top>newBottom+snap: continue
            for x in range(x0,x1+1):
                t=tile(x,ty)
                if (t==1 or (t==2 and drop<=0)) and top<best:
                    best=top; bestplat=(t==2)
        if best!=10**9: py=best-PH; vy=0; grounded=True; onplat=bestplat
    return px,py,vx,vy,grounded,onplat

def step_old(px,py,vx,vy,was_grounded,drop=0):
    px+=vx*DT
    prevBottom=py+PH; py+=vy*DT
    grounded=False
    x0=math.floor((px+2)/Tile); x1=math.floor((px+PW-2)/Tile)
    if vy>=0:
        ty=math.floor((py+PH)/Tile)
        for x in range(x0,x1+1):
            t=tile(x,ty)
            if t==1 or (t==2 and prevBottom<=ty*Tile+1):
                py=ty*Tile-PH; vy=0; grounded=True; break
    return px,py,vx,vy,grounded,grounded

def run(step, px,py,vx,vy0,grav=2400,steps=240,drop_at=None):
    grounded=False; landed=None
    for i in range(steps):
        vy=min(vy0+grav*DT,1180) if i else vy0
        vy0=vy
        drop=0.28 if drop_at is not None and i>=drop_at else 0
        px,py,vx,vy,grounded,onplat=step(px,py,vx,vy,grounded,drop)
        vy0=vy
        if grounded and landed is None: landed=(i,round(py+PH),onplat)
        if grounded and drop_at is None and i> (landed[0]+5 if landed else 999): break
    return landed, round(px), round(py+PH), grounded

TOP=640
cases=[
 ("queda lenta sobre plataforma", (6*64, TOP-PH-200, 0, 60)),
 ("queda rapida (cap 1180)",     (6*64, TOP-PH-500, 0, 1180)),
 ("apice: pes 10px abaixo do topo caindo", (6*64, TOP-PH+10, 0, 40)),
 ("entrada lateral caindo ao lado", (4*64+34, TOP-PH+6, 345, 220)),
 ("borda direita (6px de apoio)", (10*64-6, TOP-PH-160, 0, 300)),
 ("dash horizontal nivelado",     (3*64, TOP-PH+4, 980, 0)),
]
for name,(px,py,vx,vy) in cases:
    for label,step in [('antiga',step_old),('nova',step_new)]:
        landed,fx,fbot,g=run(step,px,py,vx,vy,grav=0 if 'dash' in name else 2400)
        ok = landed is not None and landed[1]==TOP
        print(f"{name:42s} {label:6s} pousou_na_plataforma={ok} pouso={landed} fim_bottom={fbot}")
    print()

# andar sobre a plataforma inteira sem cair (snap de chao)
px,py,vx,vy=5*64+4,TOP-PH,300,0; grounded=True; fell=False
for i in range(90):
    vy=min(vy+2400*DT,1180)
    px,py,vx,vy,grounded,onplat=step_new(px,py,vx,vy,grounded)
    if px<9*64 and not grounded: fell=True
print("andar sobre plataforma ate a borda: grounded_continuo=", not fell, "x_final=",round(px))

# pular de baixo: sobe atraves e pousa ao cair
px,py,vx,vy=6*64,14*64-PH,0,-1180; grounded=False; crossed=False; landed=None
for i in range(240):
    vy=min(vy+2400*DT,1180)
    px,py,vx,vy,grounded,onplat=step_new(px,py,vx,vy,grounded)
    if py+PH<TOP: crossed=True
    if grounded and crossed: landed=round(py+PH); break
print("pular de baixo atravessa e pousa:", crossed, "bottom_pouso=",landed)

# descer com dropTimer
landed,fx,fbot,g=run(step_new,6*64,TOP-PH,0,0,steps=200,drop_at=2)
print("descer da plataforma (drop): bottom_final=",fbot,"(chao=896)")

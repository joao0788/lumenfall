import os, zipfile
from PIL import Image, ImageDraw
ROOT='/home/hatch/workspace/lumenfall-csharp'; A=ROOT+'/Assets'
YF=os.path.expanduser('~/workspace/your_files')
nara=Image.open(A+'/nara-pixel.png').convert('RGBA')
foes=Image.open(A+'/inimigos-pixel.png').convert('RGBA')
img=Image.new('RGB',(1280,1080),(16,26,30)); d=ImageDraw.Draw(img)
d.text((30,16),'LUMENFALL v0.5.0 - novas animacoes (Nara + inimigos)',fill=(255,240,205))
def strip(frames,y,label,scale=3):
    d.text((30,y+60),label,fill=(159,232,200)); x=230
    for c,r in frames:
        cell=nara.crop((c*32,r*48,(c+1)*32,(r+1)*48)).resize((32*scale,48*scale),Image.NEAREST)
        img.paste(cell,(x,y),cell); x+=32*scale+6
strip([(i,0) for i in range(4)],50,'idle x4')
strip([(4+i,0) for i in range(4)]+[(i,1) for i in range(4)],210,'corrida x8')
strip([(4,1),(5,1),(6,1),(7,1),(2,3),(4,4)],370,'pulo/apice/queda/\npouso/agachar/planar')
strip([(i,2) for i in range(4)],530,'giro pulo duplo x4')
strip([(4,2),(5,2),(6,2),(7,2),(0,3),(1,3)],690,'ataque x3 + dash x3')
strip([(6,3),(7,3),(0,4),(1,4),(4,3),(5,3)],850,'lume x4 + vitoria x2')
d.text((30,1010),'inimigos por area: chao x4, voo, ataque, dano, morte',fill=(159,232,200))
for area in range(5):
    x=430+area*168
    for i,c in enumerate([0,2,4,8]):
        cell=foes.crop((c*32,area*32,(c+1)*32,(area+1)*32)).resize((40,40),Image.NEAREST)
        img.paste(cell,(x+i*42,1030),cell)
img.save(YF+'/lumenfall-animacoes-v0.5.0.png')
zpath=YF+'/lumenfall-pixel-assets-v3.zip'
with zipfile.ZipFile(zpath,'w',zipfile.ZIP_DEFLATED) as z:
    for f in sorted(os.listdir(A)): z.write(os.path.join(A,f),'assets/'+f)
    for f in ['gerar-animacoes-v3.py','gerar-audio-v3.py','teste-plataformas.py','gerar-previa-v3.py']:
        z.write(os.path.join(ROOT,'art-src',f),'art-src/'+f)
    z.writestr('LEIA-ME-v0.5.0.txt',"""LUMENFALL v0.5.0 - assets editaveis (Pixelorama/Piskel no navegador)
nara-pixel.png 256x240 (celulas 32x48): idle4 corrida8 pulo/apice/queda/pouso
giro-do-pulo-duplo4 ataque3 dash3 agachar dano vitoria2 lume4 corte2 planar.
inimigos-pixel.png 384x160 (celulas 32x32, 1 linha por area):
chao4 voo4 ataque-chao ataque-voo dano morte.
Audio .ogg original sintetizado: 24 SFX + 5 musicas ambiente em loop.
Scripts em art-src/ regeneram animacoes/audio e testam as plataformas.
""")
print('ok', os.path.getsize(zpath)//1024,'KB')

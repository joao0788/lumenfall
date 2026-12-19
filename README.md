# LUMENFALL

![Capa do LUMENFALL](capa-lumenfall.jpg)

Jogo 2D de exploração estilo metroidvania para Android, feito em **C# puro
com .NET for Android, sem game engine** (sem Unity, sem Godot, sem MAUI):
motor próprio em Canvas, **pixel art de verdade** em grade fixa
(tile-fonte 32×32, Nara 32×48, nearest-neighbor sem suavização),
mapa conectado com transições estilo Hollow Knight e escala alinhada
ao tamanho da personagem.

**Criado por Joao — [@b13_coringadas](https://youtube.com/@b13_coringadas)**

## A história

Há cem anos, o reino de **Aurélia** vivia sob a Grande Lâmpada, um sol
artificial aceso no topo da Torre do Amanhecer. Numa noite, a Lâmpada
caiu e se partiu em **quatro Brasas** — e a Noite Eterna começou.

Você é **Nara**, a última aprendiz dos Acendedores, com a agulha de
cristal da sua mestra e **Lume**, a mariposa nascida da última faísca.
Recolha as quatro Brasas, reacenda a Torre e traga a manhã de volta.
Cuidado com **Vesper**, o Colecionador de Sombras.

## As áreas (mapa único conectado)

1. **Bosque de Vidro** — início, placa da mestra, Brasa 1 (Asas de Lume: planar)
2. **Caverna de Âmbar** — a mina dos Acendedores, Brasa 2 (dash)
3. **Canais Afogados** — aquedutos inundados, Brasa 3 (impulso na água)
4. **Forja de Cinzas** — onde a Lâmpada nasceu, Brasa 4
5. **Torre do Amanhecer** — subida final e o reacendimento

Portas e túneis ligam as salas com fade, o nome da área aparece ao
entrar, bancos de descanso curam e salvam, placas contam a história
e atalhos abrem caminhos de volta.

## Controles

- **Touch:** mover, pular (toque 2x = pulo duplo com giro, desde o
  início), atacar, dash (após a Brasa 2) e ▼ para descer de
  plataforma flutuante; segurar PULAR caindo plana (após a Brasa 1)
- **Teclado/gamepad:** setas ou A/D, espaço/W pular (2x = duplo),
  J atacar, K dash, S/↓ descer da plataforma, P pausar
- **Som:** botão SOM no título/pausa (música ambiente por área +
  efeitos; preferência salva)

## Assets pixel editáveis

Os sprites são pixel art em grade 32, editáveis no navegador
(Pixelorama/Piskel): folhas da Nara, inimigos, props, tilesets
seamless por área e backgrounds em parallax. No repositório eles
ficam em `assets-src/*.b64`; o `build.sh` decodifica para `Assets/`.

## Build do APK no GitHub

O workflow `.github/workflows/build-apk.yml` compila a cada push na
branch `main` e publica o artefato **`lumenfall-debug-apk`**.

Build local: `./build.sh` (requer .NET SDK 8 + `dotnet workload install
android`, JDK 17 e Android SDK 33).

## Versão

- **v0.5.0** (versionCode 5) — jogabilidade e som: pulo duplo com
  giro desde o início (Brasa 1 vira Asas de Lume: planar segurando
  PULAR + duplo mais alto); plataformas flutuantes com colisão
  varrida one-way (tolerância de borda, snap de chão, botão ▼ para
  descer); animações novas da Nara (idle 4, corrida 8, pulo/ápice/
  queda/pouso, giro 4, ataque 3, dash 3, agachar, planar, vitória 2),
  Lume 4 frames e inimigos com 4 frames de locomoção/voo + ataque,
  dano e morte por área; IA com alerta telegrafado, investida/
  mergulho e recuperação; combo de ataque com buffer, pogo, hitstop,
  screen shake, câmera com lookahead/deadzone, coyote/buffer maiores,
  gravidade de ápice/queda; 24 efeitos sonoros e 5 músicas ambiente
  em loop originais sintetizados (OGG em `assets-src/*.b64`).
- v0.4.0 (versionCode 4) — pixel art refeita detalhe por detalhe:
  Nara sombreada com capa/cabelo/agulha de cristal e animações
  (idle, corrida, pulo, queda, dash com rastro, ataque com arco,
  dano, vitória), Lume detalhada com asas animadas, inimigos com
  identidade por área e 2 frames, tilesets seamless texturizados,
  backgrounds parallax detalhados por área, props/HUD/botões novos
  e escala dos sprites corrigida para a grade.
- v0.3.0 (versionCode 3) — história de Aurélia, mapa em grade de
  tiles alinhado à Nara, salas conectadas com fade, bancos/placas,
  habilidades por Brasa, **pixel art** com assets editáveis e
  correções de performance (só tiles visíveis, sprites pré-escalados,
  física em passo fixo).
- v0.2.0 — porte de Java para C#.
- v0.1.0 — primeira versão jogável em Java.

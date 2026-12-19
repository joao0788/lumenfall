# LUMENFALL

![Capa do LUMENFALL](capa-lumenfall.jpg)

Jogo 2D de exploração estilo metroidvania para Android, feito **sem game engine**:
motor próprio em Java + Canvas, física AABB, sprites recortados de folhas,
backgrounds com parallax, partículas, inimigos, checkpoints e controles touch.

**Criado por Joao — [@b13_coringadas](https://youtube.com/@b13_coringadas)**

## O jogo

Você é **Nara**, exploradora de capa turquesa com uma agulha de cristal e uma
mariposa-lanterna dourada. Explore 4 áreas conectadas, derrote inimigos e
colete os 4 fragmentos de luz para abrir o portão final.

1. **Bosque de Vidro** — musgo, raízes e cristais
2. **Caverna de Âmbar** — rocha quente e estalactites
3. **Canais Afogados** — cidade antiga azul e água
4. **Forja de Cinzas** — pedra negra, ferro e lava

## Controles

- **Touch:** botões de mover, pular (pulo duplo), atacar e dash
- **Teclado/gamepad:** setas ou A/D, espaço/W para pular, J para atacar, K para dash, P para pausar

## Build do APK no GitHub

O workflow `.github/workflows/build-apk.yml` compila a cada push na branch
`main` (ou manualmente em **Actions → Build APK → Run workflow**) e publica o
artefato **`lumenfall-debug-apk`** com o `lumenfall.apk` dentro.

Não usa Gradle nem engine: o `build.sh` compila com `javac` e gera o APK com
`d8`, `aapt`, `zipalign` e `apksigner` do Android SDK.

## Estrutura

- `src/com/b13/lumenfall/MainActivity.java` — tela cheia paisagem
- `src/com/b13/lumenfall/GameView.java` — motor 2D completo do jogo
- `assets-src/*.b64` — sprites da Nara, tiles de chão, inimigos/props,
  backgrounds e ícone em base64; o `build.sh` decodifica para `assets/` e
  `res/drawable/` antes de empacotar
- `build.sh` — build local/CI do APK

## Versão

- **v0.1.0** (versionCode 1) — primeira versão jogável: 4 áreas, parallax,
  inimigos, fragmentos, checkpoints, mini-mapa e portão final.

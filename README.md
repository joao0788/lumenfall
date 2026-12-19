# LUMENFALL

![Capa do LUMENFALL](capa-lumenfall.jpg)

Jogo 2D de exploração estilo metroidvania para Android, feito em **C# puro
com .NET for Android, sem game engine** (sem Unity, sem Godot, sem MAUI):
motor próprio em Canvas, física AABB, sprites recortados de folhas,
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

Build local: `./build.sh` (requer .NET SDK 8 + `dotnet workload install
android`, JDK 17 e Android SDK 33). O script decodifica os sprites de
`assets-src/*.b64` e roda `dotnet publish -c Release -f net8.0-android33.0`.

## Estrutura

- `MainActivity.cs` — tela cheia paisagem
- `GameView.cs` — motor 2D completo do jogo em C#
- `Lumenfall.csproj` — projeto .NET for Android (net8.0-android33.0)
- `Properties/AndroidManifest.xml` — manifesto Android
- `assets-src/*.b64` — sprites, backgrounds, ícone e capa em base64;
  o `build.sh` decodifica para `Assets/` e `Resources/drawable/`
- `build.sh` — build local/CI do APK

## Versão

- **v0.2.0** (versionCode 2) — porte completo de Java para **C#**,
  mantendo as 4 áreas, parallax, inimigos, fragmentos, checkpoints,
  mini-mapa e portão final.
- v0.1.0 — primeira versão jogável em Java.

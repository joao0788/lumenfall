using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Android.Content;
using Android.Graphics;
using Android.Media;
using Android.Views;

// LUMENFALL v0.5.0 — motor 2D proprio em C# (sem game engine).
// Mundo em grade de tiles alinhada ao tamanho da Nara (referencia: Hollow Knight):
// 1 tile = 64 unidades, Nara = 0,7 x 1,6 tile, camera ~20 x 11,25 tiles.
// Performance: sprites pre-escalados no load, so tiles visiveis desenhados,
// objetos de desenho reaproveitados, particulas em pool, fisica em passo fixo.
public class GameView : SurfaceView, ISurfaceHolderCallback
{
    private const float Tile = 64f;
    private const float ViewW = 1280f;   // 20 tiles
    private const float ViewH = 720f;    // 11,25 tiles
    private const float PlayerW = 38f;   // hitbox dentro do sprite 32x48
    private const float PlayerH = 96f;   // sprite-fonte 32x48 em escala x2
    private const float Gravity = 2400f;
    private const float MoveSpeed = 345f;
    private const float JumpVel = 925f;
    private const float StepDt = 1f / 60f;

    private enum State { Title, Intro, Playing, Ability, Paused, Victory }
    private enum Btn { None, Left, Right, Jump, Attack, Dash, Pause, Down }

    // ---------- salas ----------
    private sealed class Door
    {
        public float X, Y, W = 2 * Tile, H = 3 * Tile;
        public int TargetRoom;
        public float SpawnX, SpawnY; // em tiles (pes)
        public int NeedBrasas;
        public bool NeedDash;
        public string LockedMsg = "";
        public bool Gate; // portao da Torre / comporta (desenho diferente)
    }

    private sealed class Sign
    {
        public float X, Y; // pes, em unidades
        public string Title = "";
        public string Text = "";
    }

    private sealed class EnemySpawn
    {
        public int Kind; // 0 chao 1x1, 1 voador 0,9, 2 grande 2x2
        public float Tx, Ty;
    }

    private sealed class Room
    {
        public string Name = "";
        public int Area;
        public int W, H;
        public byte[,] Grid = new byte[0, 0]; // 0 vazio 1 solido 2 plataforma 3 espinhos 4 agua 5 lava
        public readonly List<Door> Doors = new();
        public readonly List<Sign> Signs = new();
        public readonly List<EnemySpawn> Spawns = new();
        public readonly List<(float x, float y)> Benches = new();
        public int BrasaId = -1;
        public float BrasaX, BrasaY;
        public bool HasAltar;
        public float AltarX, AltarY;

        public Room(string name, int area, int w, int h)
        {
            Name = name; Area = area; W = w; H = h;
            Grid = new byte[w, h];
            for (int x = 0; x < w; x++) { Grid[x, 0] = 1; Grid[x, h - 1] = 1; }
            for (int y = 0; y < h; y++) { Grid[0, y] = 1; Grid[w - 1, y] = 1; }
        }
        public void Fill(int x, int y, int w, int h, byte v)
        {
            for (int i = x; i < x + w; i++)
                for (int j = y; j < y + h; j++)
                    if (i >= 0 && j >= 0 && i < W && j < H) Grid[i, j] = v;
        }
        public void Floor(int x, int y, int w) => Fill(x, y, w, H - y, 1);
        public void Plat(int x, int y, int w) => Fill(x, y, w, 1, 2);
        public void Spikes(int x, int y, int w) => Fill(x, y, w, 1, 3);
        public void Water(int x, int y, int w, int h) => Fill(x, y, w, h, 4);
        public void Lava(int x, int y, int w) => Fill(x, y, w, H - y, 5);
        public void Bench(float tx, float floorTy) => Benches.Add((tx * Tile, floorTy * Tile));
        public void AddSign(float tx, float floorTy, string title, string text)
            => Signs.Add(new Sign { X = tx * Tile, Y = floorTy * Tile, Title = title, Text = text });
        public void Enemy(int kind, float tx, float ty)
            => Spawns.Add(new EnemySpawn { Kind = kind, Tx = tx, Ty = ty });
        public Door AddDoor(float tx, float floorTy, int target, float spawnTx, float spawnFloorTy)
        {
            var d = new Door
            {
                X = tx * Tile, Y = (floorTy - 3) * Tile,
                TargetRoom = target, SpawnX = spawnTx, SpawnY = spawnFloorTy
            };
            Doors.Add(d);
            return d;
        }
        public void Brasa(int id, float tx, float ty) { BrasaId = id; BrasaX = tx * Tile; BrasaY = ty * Tile; }
    }

    private sealed class Enemy
    {
        public int Kind;
        public float X, Y, W, H, Vx, Vy;
        public int Hp;
        public int Dir = -1;
        public float Flash, TouchCd, Seed;
        public bool Dead;
        public float HomeX, HomeY, AnimT;
        public int AiState; // 0 patrulha 1 alerta(telegrafo) 2 ataque 3 recuperacao 4 atordoado 5 morrendo
        public float AiTime, DeathTime, DiveVx, DiveVy;
    }

    private sealed class Particle
    {
        public float X, Y, Vx, Vy, Life, MaxLife, Size;
        public int Color;
        public bool Active;
    }

    // ---------- areas ----------
    private static readonly string[] AreaNames =
        { "BOSQUE DE VIDRO", "CAVERNA DE ÂMBAR", "CANAIS AFOGADOS", "FORJA DE CINZAS", "TORRE DO AMANHECER" };
    private static readonly string[] AreaSub =
        { "onde a luz dormia nas árvores", "a mina dos Acendedores", "os aquedutos da capital", "onde a Lâmpada nasceu", "a manhã espera no topo" };
    // base, topo, detalhe, fundo
    private static readonly int[,] AreaColors =
    {
        { 0x1D3A34, 0x3FA37C, 0x7FE8C8, 0x0A1F1C },
        { 0x3A2415, 0xC47A2B, 0xFFB84D, 0x1F1208 },
        { 0x16283E, 0x2E6B8A, 0x6FD3E8, 0x081422 },
        { 0x241A1A, 0x8A3324, 0xFF7A3C, 0x120A0A },
        { 0x3A3428, 0xC9A84C, 0xFFE9A8, 0x1A160E },
    };
    private static readonly string[] BrasaNames =
        { "Brasa do Bosque", "Brasa da Caverna", "Brasa dos Canais", "Brasa da Forja" };
    private static readonly string[] AbilityNames =
        { "ASAS DE LUME — segure PULAR no ar para planar!", "PASSO DE FAÍSCA — dash!", "IMPULSO DE MARÉ — nade com o pulo!", "O PORTÃO DA TORRE SE ABRIU" };
    private static readonly string[] IntroPages =
    {
        "Há cem anos, o reino de Aurélia vivia sob a\nGrande Lâmpada, um sol artificial aceso no topo\nda Torre do Amanhecer. A noite nunca chegava.",
        "Numa noite, a Lâmpada caiu — e se partiu em\nquatro Brasas, que voaram para os cantos do\nreino e adormeceram. A Noite Eterna começou.",
        "Você é Nara, a última aprendiz dos Acendedores.\nCom a agulha da sua mestra e Lume, a mariposa\nnascida da última faísca, desça ao reino.",
        "Recolha as quatro Brasas, reacenda a Torre\ne traga a manhã de volta.\n\nCuidado: Vesper, o Colecionador de Sombras,\nguarda a escuridão há cem anos."
    };

    private readonly Context context;
    private readonly List<Room> rooms = new();
    private readonly List<Enemy> enemies = new();
    private readonly Particle[] particles = new Particle[160];
    private readonly Random rng = new(12345);

    // sprites pre-escalados (2x do tamanho de mundo)
    private Bitmap?[] naraIdle = new Bitmap?[4];
    private Bitmap?[] naraRun = new Bitmap?[8];
    private Bitmap?[] naraSpin = new Bitmap?[4];
    private Bitmap?[] naraAttackF = new Bitmap?[3];
    private Bitmap?[] naraDashF = new Bitmap?[3];
    private Bitmap?[] naraVictoryF = new Bitmap?[2];
    private Bitmap?[] slashF = new Bitmap?[2];
    private Bitmap? naraJump, naraApex, naraFall, naraLand, naraCrouch, naraHurt, naraGlide;
    private Bitmap? naraDash, naraAttack, naraVictory; // aliases p/ telas
    private Bitmap?[,] enemyGround = new Bitmap?[5, 4];
    private Bitmap?[,] enemyFly = new Bitmap?[5, 4];
    private Bitmap?[] enemyAtkG = new Bitmap?[5];
    private Bitmap?[] enemyAtkF = new Bitmap?[5];
    private Bitmap?[] enemyHurt = new Bitmap?[5];
    private Bitmap?[] enemyDeath = new Bitmap?[5];
    private Bitmap?[] benchBmp = new Bitmap?[5];
    private Bitmap?[] signBmp = new Bitmap?[5];
    private Bitmap?[] lumeBmp = new Bitmap?[4];
    private Bitmap? brasaBmp, archBmp, gateBmp, slashBmp, heartFull, heartEmpty;
    private Bitmap?[] propA = new Bitmap?[5];
    private Bitmap?[] propB = new Bitmap?[5];
    private Bitmap?[] backgrounds = new Bitmap?[5];
    private Bitmap?[,] tileBmps = new Bitmap?[5, 8];
    private Bitmap? glowBmp;

    // objetos de desenho reaproveitados (zero alocacao por frame)
    private readonly Paint paint = new() { AntiAlias = true };
    private readonly Paint bmpPaint = new() { AntiAlias = false, FilterBitmap = false }; // pixel art: nearest-neighbor
    private readonly RectF rect = new();
    private readonly Path path = new();

    private Thread? thread;
    private volatile bool running;
    private float surfaceW = ViewW, surfaceH = ViewH;

    private State state = State.Title;
    private int introPage;
    private float time;
    private float playTime;
    private float frameMsAvg = 16f;

    // progresso
    private int brasaMask;
    private int visitedMask;
    private int benchRoom;
    private float benchSpawnX = 3, benchSpawnY = 13;
    private bool hasSave;
    private bool won;

    // jogador
    private int roomIndex;
    private float px, py, vx, vy;
    private int facing = 1;
    private bool grounded;
    private float coyote, jumpBuffer, runAnim;
    private bool canDouble, canDashAir;
    private float dashTime, dashCd, attackTime, attackCd, hurtTime, invuln;
    private float doubleAnim, landTime, attackBuffer, hitstop, shake, dropTimer, stepTimer;
    private float fallPeak, ambientTimer, glideSndCd;
    private int comboStep;
    private bool onPlatform, wasGrounded, jumpHeld, keyJump, gliding, wasInWater;
    private Sign? prevNearSign;
    private int hp = 5;
    private float safeX, safeY;
    private int safeRoom;
    private float lumeX, lumeY;
    private float camX, camY;
    private float fade;          // 0..1 preto
    private int fadePhase;       // 0 nada, 1 escurecendo, 2 clareando
    private Door? pendingDoor;
    private float areaTitleTime;
    private int areaTitleArea = -1;
    private string toast = "";
    private float toastTime;
    private Sign? nearSign;
    private float benchCd;
    private int abilityShown = -1;

    // entrada
    private readonly Dictionary<int, Btn> touchMap = new();
    private bool keyLeft, keyRight;
    private bool btnLeft, btnRight;

    // audio (SFX originais sintetizados + musica ambiente por area)
    private SoundPool? soundPool;
    private readonly Dictionary<string, int> sfxIds = new();
    private MediaPlayer? musicPlayer;
    private int musicArea = -1;
    private bool soundOn = true;
    private bool audioReady;

    public GameView(Context context) : base(context)
    {
        this.context = context;
        Holder?.AddCallback(this);
        Focusable = true;
        FocusableInTouchMode = true;
        for (int i = 0; i < particles.Length; i++) particles[i] = new Particle();
        BuildRooms();
        LoadSprites();
        LoadSave();
        soundOn = Prefs().GetBoolean("sound", true);
        InitAudio();
        EnterRoom(benchRoom, benchSpawnX, benchSpawnY, instant: true);
    }

    // ---------- sprites ----------
    private Bitmap? LoadAsset(string name)
    {
        try
        {
            using var s = context.Assets!.Open(name);
            return BitmapFactory.DecodeStream(s);
        }
        catch { return null; }
    }

    // Recorta a celula da grade pixel e pre-escala em escala inteira (nearest).
    private Bitmap? FramePixel(Bitmap? sheet, int cw, int ch, int col, int row, int scale)
    {
        if (sheet == null) return null;
        using var cell = Bitmap.CreateBitmap(sheet, col * cw, row * ch, cw, ch);
        return Bitmap.CreateScaledBitmap(cell, cw * scale, ch * scale, false);
    }

    private void LoadSprites()
    {
        // Assets pixel art v0.4.0 detalhados: tile-fonte 32x32, Nara 32x48 (editaveis no navegador).
        var nara = LoadAsset("nara-pixel.png");
        var foes = LoadAsset("inimigos-pixel.png");
        var props = LoadAsset("props-pixel.png");
        var tiles = LoadAsset("tiles-pixel.png");
        // Folha v0.5.0 256x240: idle4 run8 pulo/apice/queda/pouso giro4
        // ataque3 dash3 agachar dano vitoria2 lume4 corte2 planar.
        for (int i = 0; i < 4; i++) naraIdle[i] = FramePixel(nara, 32, 48, i, 0, 2);
        for (int i = 0; i < 4; i++) naraRun[i] = FramePixel(nara, 32, 48, 4 + i, 0, 2);
        for (int i = 0; i < 4; i++) naraRun[4 + i] = FramePixel(nara, 32, 48, i, 1, 2);
        naraJump = FramePixel(nara, 32, 48, 4, 1, 2);
        naraApex = FramePixel(nara, 32, 48, 5, 1, 2);
        naraFall = FramePixel(nara, 32, 48, 6, 1, 2);
        naraLand = FramePixel(nara, 32, 48, 7, 1, 2);
        for (int i = 0; i < 4; i++) naraSpin[i] = FramePixel(nara, 32, 48, i, 2, 2);
        for (int i = 0; i < 3; i++) naraAttackF[i] = FramePixel(nara, 32, 48, 4 + i, 2, 2);
        naraDashF[0] = FramePixel(nara, 32, 48, 7, 2, 2);
        naraDashF[1] = FramePixel(nara, 32, 48, 0, 3, 2);
        naraDashF[2] = FramePixel(nara, 32, 48, 1, 3, 2);
        naraCrouch = FramePixel(nara, 32, 48, 2, 3, 2);
        naraHurt = FramePixel(nara, 32, 48, 3, 3, 2);
        naraVictoryF[0] = FramePixel(nara, 32, 48, 4, 3, 2);
        naraVictoryF[1] = FramePixel(nara, 32, 48, 5, 3, 2);
        lumeBmp[0] = FramePixel(nara, 32, 48, 6, 3, 2);
        lumeBmp[1] = FramePixel(nara, 32, 48, 7, 3, 2);
        lumeBmp[2] = FramePixel(nara, 32, 48, 0, 4, 2);
        lumeBmp[3] = FramePixel(nara, 32, 48, 1, 4, 2);
        slashF[0] = FramePixel(nara, 32, 48, 2, 4, 2);
        slashF[1] = FramePixel(nara, 32, 48, 3, 4, 2);
        naraGlide = FramePixel(nara, 32, 48, 4, 4, 2);
        naraDash = naraDashF[1]; naraAttack = naraAttackF[1]; naraVictory = naraVictoryF[0];
        slashBmp = slashF[0];

        for (int area = 0; area < 5; area++)
        {
            for (int i = 0; i < 4; i++) enemyGround[area, i] = FramePixel(foes, 32, 32, i, area, 2);
            for (int i = 0; i < 4; i++) enemyFly[area, i] = FramePixel(foes, 32, 32, 4 + i, area, 2);
            enemyAtkG[area] = FramePixel(foes, 32, 32, 8, area, 2);
            enemyAtkF[area] = FramePixel(foes, 32, 32, 9, area, 2);
            enemyHurt[area] = FramePixel(foes, 32, 32, 10, area, 2);
            enemyDeath[area] = FramePixel(foes, 32, 32, 11, area, 2);
            propA[area] = FramePixel(props, 32, 48, 0, area, 2);
            propB[area] = FramePixel(props, 32, 48, 1, area, 2);
            benchBmp[area] = FramePixel(props, 32, 48, 2, area < 4 ? area : 0, 2);
            signBmp[area] = FramePixel(props, 32, 48, 3, area < 4 ? area : 0, 2);
            for (int k = 0; k < 8; k++)
                tileBmps[area, k] = FramePixel(tiles, 32, 32, k, area, 2);
        }
        heartFull = FramePixel(props, 32, 48, 2, 4, 2);
        heartEmpty = FramePixel(props, 32, 48, 3, 4, 2);
        archBmp = FramePixel(props, 32, 48, 5, 2, 2);
        gateBmp = FramePixel(props, 32, 48, 5, 3, 2);
        brasaBmp = FramePixel(props, 32, 48, 4, 0, 2);

        string[] bgNames = { "bg-bosque-pixel.png", "bg-caverna-pixel.png",
                             "bg-canais-pixel.png", "bg-forja-pixel.png", "bg-torre-pixel.png" };
        for (int i = 0; i < 5; i++)
        {
            var bg = LoadAsset(bgNames[i]);
            if (bg != null)
                backgrounds[i] = Bitmap.CreateScaledBitmap(bg, 1600, 900, false);
        }

        // brilho radial pre-renderizado (sem blur por frame)
        glowBmp = Bitmap.CreateBitmap(128, 128, Bitmap.Config.Argb8888!);
        using (var c = new Canvas(glowBmp))
        {
            var gp = new Paint { AntiAlias = true };
            gp.SetShader(new RadialGradient(64, 64, 64,
                Color.Argb(200, 255, 220, 130), Color.Argb(0, 255, 200, 90),
                Shader.TileMode.Clamp));
            c.DrawCircle(64, 64, 64, gp);
        }
    }


    // ---------- audio ----------
    private static readonly string[] SfxNames =
    {
        "sfx-pulo","sfx-pulo-duplo","sfx-pouso","sfx-dash","sfx-ataque","sfx-acerto",
        "sfx-dano","sfx-inimigo-morre","sfx-alerta","sfx-brasa","sfx-banco","sfx-ui",
        "sfx-placa","sfx-porta","sfx-agua","sfx-lava","sfx-morte","sfx-vitoria",
        "sfx-planar","sfx-passo-0","sfx-passo-1","sfx-passo-2","sfx-passo-3","sfx-passo-4"
    };
    private static readonly string[] MusicNames =
        { "musica-bosque","musica-caverna","musica-canais","musica-forja","musica-torre" };

    private void InitAudio()
    {
        try
        {
            var attrs = new AudioAttributes.Builder()!
                .SetUsage(AudioUsageKind.Game)!
                .SetContentType(AudioContentType.Sonification)!
                .Build();
            soundPool = new SoundPool.Builder()!
                .SetMaxStreams(10)!
                .SetAudioAttributes(attrs)!
                .Build();
            foreach (var name in SfxNames)
            {
                using var afd = context.Assets!.OpenFd(name + ".ogg");
                if (afd != null) sfxIds[name] = soundPool!.Load(afd, 1);
            }
            audioReady = true;
        }
        catch { audioReady = false; }
    }

    private void PlaySfx(string name, float volume = 0.85f, float rate = 1f)
    {
        if (!soundOn || !audioReady || soundPool == null) return;
        if (sfxIds.TryGetValue(name, out int id) && id != 0)
        {
            try { soundPool.Play(id, volume, volume, 1, 0, rate); } catch { }
        }
    }

    private void PlayStep()
    {
        int area = RoomNow.Area;
        PlaySfx(InWater() ? "sfx-passo-2" : "sfx-passo-" + area, 0.4f,
            0.92f + (float)rng.NextDouble() * 0.16f);
    }

    private void StartMusic(int area)
    {
        if (!soundOn || area == musicArea && musicPlayer != null) { musicArea = area; return; }
        musicArea = area;
        try
        {
            musicPlayer?.Stop();
            musicPlayer?.Release();
            musicPlayer = new MediaPlayer();
            using var afd = context.Assets!.OpenFd(MusicNames[area] + ".ogg");
            if (afd == null) return;
            musicPlayer.SetDataSource(afd.FileDescriptor, afd.StartOffset, afd.Length);
            musicPlayer.Looping = true;
            musicPlayer.SetVolume(0.5f, 0.5f);
            musicPlayer.Prepare();
            musicPlayer.Start();
        }
        catch { }
    }

    private void SetSoundOn(bool on)
    {
        soundOn = on;
        Prefs().Edit()!.PutBoolean("sound", on).Apply();
        if (!on)
        {
            try { musicPlayer?.Pause(); } catch { }
            soundPool?.AutoPause();
        }
        else
        {
            int area = musicArea >= 0 ? musicArea : RoomNow.Area;
            musicArea = -1;
            StartMusic(area);
            PlaySfx("sfx-ui");
        }
    }

    public void ReleaseAudio()
    {
        try { musicPlayer?.Stop(); musicPlayer?.Release(); } catch { }
        musicPlayer = null; musicArea = -1;
        try { soundPool?.Release(); } catch { }
        soundPool = null; audioReady = false;
    }

    // ---------- mapa: salas conectadas estilo Hollow Knight ----------
    // Indices: 0 B1 Despertar, 1 B2 Coracao, 2 C1 Mina, 3 C2 Fornalha,
    // 4 A1 Aqueduto, 5 A2 Cisterna, 6 F1 Galeria, 7 F2 Bigorna, 8 T1 Torre
    private void BuildRooms()
    {
        // BOSQUE 1 — despertar, tutorial natural
        var b1 = new Room("O Despertar", 0, 42, 15);
        b1.Floor(1, 13, 40);
        b1.Plat(9, 10, 5); b1.Plat(17, 8, 4); b1.Plat(28, 10, 5);
        b1.Bench(4, 13);
        b1.AddSign(7, 13, "Placa da Mestra",
            "“Nara, se você lê isto, a Noite ainda dura.\nPegue minha agulha. Siga Lume. Recolha as\nquatro Brasas e reacenda a Torre. — Mestra Sela”");
        b1.AddSign(20, 13, "Placa antiga",
            "“Toque PULAR duas vezes: Lume te ergue num\npulo duplo com giro. Ataque com a agulha de\ncristal — as criaturas têm medo do escuro.”");
        b1.Enemy(0, 26, 12);
        b1.Enemy(0, 34, 12);
        b1.AddDoor(39, 13, 1, 3, 15);
        rooms.Add(b1);

        // BOSQUE 2 — Coracao do Bosque (Brasa 1: Asas de Lume/planar; pulo duplo e de inicio)
        var b2 = new Room("Coração do Bosque", 0, 44, 17);
        b2.Floor(1, 15, 32);
        b2.Fill(33, 11, 10, 6, 1);          // patamar alto: so com pulo duplo
        b2.Fill(36, 11, 4, 6, 0);           // poco para os Canais
        b2.Fill(36, 16, 4, 1, 1);
        b2.Plat(5, 12, 4); b2.Plat(10, 10, 4); b2.Plat(14, 8, 4);
        b2.Plat(17, 6, 9);                  // altar da Brasa
        b2.Plat(28, 12, 4);
        b2.Brasa(0, 21, 5);
        b2.Bench(3, 15);
        b2.AddSign(12, 15, "Placa de pedra",
            "“Aqui caiu a primeira Brasa. Quem a recolhe\nganha as Asas de Lume: segure PULAR caindo\npara planar, e o pulo duplo fica mais alto.”");
        b2.AddSign(30, 15, "Placa rachada",
            "“A leste, o túnel da mina. Acima do patamar,\no poço desce aos Canais. Com as Asas de Lume\n(planando), a descida fica segura.”");
        b2.Enemy(0, 24, 14);
        b2.Enemy(1, 29, 9);
        b2.AddDoor(1, 15, 0, 37, 13);
        var tunel = b2.AddDoor(41, 11, 2, 3, 14);
        tunel.Y = 8 * Tile;
        // queda no poco -> Canais (gatilho invisivel no fundo do poco)
        var poco = new Door { X = 36 * Tile, Y = 13 * Tile, W = 4 * Tile, H = 3 * Tile,
                              TargetRoom = 4, SpawnX = 4, SpawnY = 13 };
        b2.Doors.Add(poco);
        rooms.Add(b2);

        // CAVERNA 1 — mina (exige pulo duplo nas plataformas)
        var c1 = new Room("Mina de Âmbar", 1, 46, 16);
        c1.Floor(1, 14, 14); c1.Floor(21, 14, 10); c1.Floor(37, 14, 8);
        c1.Spikes(15, 15, 6); c1.Spikes(31, 15, 6);
        c1.Fill(15, 14, 6, 1, 0); c1.Fill(31, 14, 6, 1, 0);
        c1.Plat(13, 11, 5); c1.Plat(19, 9, 4); c1.Plat(25, 11, 5);
        c1.Plat(32, 9, 4); c1.Plat(38, 11, 5);
        c1.Bench(4, 14);
        c1.AddSign(8, 14, "Placa da mina",
            "“Daqui os Acendedores tiravam o cristal das\nagulhas. Vesper apagou as lamparinas dos\nmineiros uma a uma, sem pressa.”");
        c1.Enemy(0, 26, 13);
        c1.Enemy(1, 23, 7);
        c1.Enemy(1, 35, 7);
        c1.AddDoor(1, 14, 1, 39, 11);
        c1.AddDoor(43, 14, 3, 3, 14);
        rooms.Add(c1);

        // CAVERNA 2 — Fornalha Adormecida (Brasa 2: dash) + atalho de corda
        var c2 = new Room("Fornalha Adormecida", 1, 44, 16);
        c2.Floor(1, 14, 28); c2.Floor(38, 14, 5);
        c2.Spikes(29, 15, 9); c2.Fill(29, 14, 9, 1, 0);
        c2.Plat(6, 11, 4); c2.Plat(11, 9, 4); c2.Plat(15, 7, 10);
        c2.Plat(2, 8, 4); c2.Plat(2, 5, 4); // subida do atalho
        c2.Brasa(1, 19, 6);
        c2.Bench(4, 14);
        c2.AddSign(24, 14, "Placa chamuscada",
            "“A segunda Brasa dorme na fornalha. Com ela,\no Passo de Faísca: um dash rápido, até no ar.\nO abismo a leste só se cruza com ele.”");
        c2.Enemy(0, 12, 13);
        c2.Enemy(1, 27, 8);
        c2.AddDoor(1, 14, 2, 41, 14);
        var atalho = c2.AddDoor(1, 5, 0, 36, 13); // corda de volta ao Bosque
        atalho.Y = 2 * Tile;
        c2.AddDoor(41, 14, 6, 3, 11);
        rooms.Add(c2);

        // CANAIS 1 — aqueduto (entrada pelo poco; saida alta exige pulo duplo)
        var a1 = new Room("Aqueduto", 2, 42, 16);
        a1.Floor(1, 13, 9); a1.Floor(31, 13, 10);
        a1.Fill(10, 15, 21, 1, 1);
        a1.Water(10, 12, 21, 3);
        a1.Plat(12, 10, 4); a1.Plat(19, 8, 4); a1.Plat(26, 10, 4);
        a1.Plat(2, 8, 5); // beiral da saida para o Bosque
        a1.Bench(3, 13);
        a1.AddSign(6, 13, "Placa molhada",
            "“Os aquedutos levavam água limpa à capital.\nNa Noite Eterna, a água ficou escura — e as\ncoisas que nadam nela, com medo.”");
        a1.Enemy(0, 35, 12);
        a1.Enemy(1, 20, 11);
        var subida = a1.AddDoor(1, 8, 1, 34, 11);
        subida.Y = 5 * Tile;
        a1.AddDoor(39, 13, 5, 3, 13);
        rooms.Add(a1);

        // CANAIS 2 — Cisterna Real (Brasa 3: impulso na agua) + comporta (dash)
        var a2 = new Room("Cisterna Real", 2, 42, 16);
        a2.Floor(1, 13, 6); a2.Floor(35, 13, 6);
        a2.Fill(7, 15, 28, 1, 1);
        a2.Water(7, 11, 28, 4);
        a2.Plat(9, 9, 4); a2.Plat(14, 7, 4); a2.Plat(18, 6, 7);
        a2.Plat(27, 8, 4); a2.Plat(31, 10, 4);
        a2.Brasa(2, 21, 5);
        a2.Bench(3, 13);
        a2.AddSign(36, 13, "Placa da comporta",
            "“A comporta de ferro leva à Forja. Ela só\nabre para quem carrega o Passo de Faísca.\nVesper selou as outras passagens.”");
        a2.Enemy(0, 37, 12);
        a2.Enemy(1, 26, 10);
        a2.Enemy(1, 13, 10);
        a2.AddDoor(1, 13, 4, 37, 13);
        var comporta = a2.AddDoor(39, 13, 6, 3, 14);
        comporta.NeedDash = true;
        comporta.Gate = true;
        comporta.LockedMsg = "A comporta está selada. É preciso o Passo de Faísca (dash).";
        rooms.Add(a2);

        // FORJA 1 — galeria (elevador da Caverna em cima, comporta embaixo)
        var f1 = new Room("Galeria das Cinzas", 3, 46, 16);
        f1.Floor(1, 14, 16); f1.Floor(23, 14, 10); f1.Floor(39, 14, 6);
        f1.Lava(17, 15, 6); f1.Lava(33, 15, 6);
        f1.Fill(17, 14, 6, 1, 0); f1.Fill(33, 14, 6, 1, 0);
        f1.Plat(1, 11, 7); // patamar do elevador
        f1.Plat(15, 11, 5); f1.Plat(21, 9, 4); f1.Plat(27, 11, 5);
        f1.Plat(34, 10, 4); f1.Plat(39, 11, 4);
        f1.Bench(4, 14);
        f1.AddSign(10, 14, "Placa de ferro",
            "“Aqui a Grande Lâmpada foi forjada, há cem\nanos. Os servos de Vesper ainda rondam as\nbrasas, apagando o que sobrou de luz.”");
        f1.Enemy(2, 27, 12);
        f1.Enemy(1, 20, 7);
        f1.Enemy(0, 12, 13);
        var elevador = f1.AddDoor(1, 11, 3, 39, 14);
        elevador.Y = 8 * Tile;
        f1.AddDoor(1, 14, 5, 37, 13);
        f1.AddDoor(43, 14, 7, 3, 14);
        rooms.Add(f1);

        // FORJA 2 — Bigorna do Amanhecer (Brasa 4) + portao da Torre
        var f2 = new Room("Bigorna do Amanhecer", 3, 42, 16);
        f2.Floor(1, 14, 14); f2.Floor(21, 14, 9); f2.Floor(36, 14, 5);
        f2.Lava(15, 15, 6); f2.Lava(30, 15, 6);
        f2.Fill(15, 14, 6, 1, 0); f2.Fill(30, 14, 6, 1, 0);
        f2.Plat(6, 11, 4); f2.Plat(11, 9, 4); f2.Plat(15, 7, 10);
        f2.Plat(27, 11, 4); f2.Plat(32, 10, 4);
        f2.Brasa(3, 19, 6);
        f2.Bench(3, 14);
        f2.AddSign(24, 14, "Placa negra",
            "“Vesper escreveu aqui: ‘A escuridão não\nqueima ninguém.’ A última Brasa dorme na\nbigorna. Com as quatro, a Torre se abre.”");
        f2.Enemy(2, 24, 12);
        f2.Enemy(1, 33, 7);
        f2.AddDoor(1, 14, 6, 41, 14);
        var portao = f2.AddDoor(39, 14, 8, 4, 30);
        portao.NeedBrasas = 4;
        portao.Gate = true;
        portao.LockedMsg = "O portão da Torre exige as quatro Brasas.";
        rooms.Add(f2);

        // TORRE — subida curta ate a Grande Lampada
        var t1 = new Room("Torre do Amanhecer", 4, 26, 32);
        t1.Floor(1, 30, 24);
        t1.Plat(3, 27, 5); t1.Plat(11, 24, 5); t1.Plat(18, 21, 5);
        t1.Plat(11, 18, 5); t1.Plat(3, 15, 5); t1.Plat(11, 12, 5);
        t1.Plat(18, 9, 5); t1.Plat(9, 6, 9);
        t1.HasAltar = true;
        t1.AltarX = 13 * Tile; t1.AltarY = 6 * Tile;
        t1.Bench(5, 30);
        t1.AddSign(9, 30, "Placa da Torre",
            "“Acendedor: suba com as quatro Brasas e\ndevolva a manhã a Aurélia. Vesper tentará\napagar a última faísca. Não deixe.”");
        t1.Enemy(1, 13, 20);
        t1.AddDoor(1, 30, 7, 37, 14);
        rooms.Add(t1);
    }

    // ---------- save ----------
    private ISharedPreferences Prefs()
        => context.GetSharedPreferences("lumenfall-v3", FileCreationMode.Private)!;

    private void LoadSave()
    {
        var p = Prefs();
        hasSave = p.Contains("brasas");
        brasaMask = p.GetInt("brasas", 0);
        visitedMask = p.GetInt("visited", 0);
        benchRoom = p.GetInt("benchRoom", 0);
        benchSpawnX = p.GetFloat("benchX", 3f);
        benchSpawnY = p.GetFloat("benchY", 13f);
        playTime = p.GetFloat("playTime", 0f);
        won = p.GetBoolean("won", false);
    }

    private void Save()
    {
        Prefs().Edit()!
            .PutInt("brasas", brasaMask)
            .PutInt("visited", visitedMask)
            .PutInt("benchRoom", benchRoom)
            .PutFloat("benchX", benchSpawnX)
            .PutFloat("benchY", benchSpawnY)
            .PutFloat("playTime", playTime)
            .PutBoolean("won", won)
            .Apply();
        hasSave = true;
    }

    private int BrasaCount()
    {
        int n = 0;
        for (int i = 0; i < 4; i++) if ((brasaMask & (1 << i)) != 0) n++;
        return n;
    }
    private bool HasWings => (brasaMask & 1) != 0; // Brasa 1: planar + pulo duplo mais alto (duplo ja e de inicio)
    private bool HasDash => (brasaMask & 2) != 0;

    // ---------- salas / transicao ----------
    private Room RoomNow => rooms[roomIndex];

    private void EnterRoom(int index, float spawnTx, float spawnFloorTy, bool instant = false)
    {
        roomIndex = index;
        var room = RoomNow;
        px = spawnTx * Tile + (Tile - PlayerW) / 2f;
        py = spawnFloorTy * Tile - PlayerH;
        vx = 0; vy = 0;
        safeX = px; safeY = py; safeRoom = index;
        lumeX = px; lumeY = py - 30;
        enemies.Clear();
        foreach (var s in room.Spawns)
        {
            float w = s.Kind == 2 ? 2 * Tile : s.Kind == 1 ? 0.9f * Tile : Tile;
            float h = s.Kind == 2 ? 2 * Tile : s.Kind == 1 ? 0.9f * Tile : Tile;
            enemies.Add(new Enemy
            {
                Kind = s.Kind, W = w, H = h,
                X = s.Tx * Tile + (Tile - w) / 2f,
                Y = s.Kind == 1 ? s.Ty * Tile : (s.Ty + 1) * Tile - h,
                Hp = s.Kind == 2 ? 6 : s.Kind == 1 ? 1 : 2,
                Seed = rng.Next(1000),
                HomeX = s.Tx * Tile + (Tile - w) / 2f,
                HomeY = s.Kind == 1 ? s.Ty * Tile : (s.Ty + 1) * Tile - h
            });
        }
        canDouble = true; canDashAir = true; doubleAnim = 0; dropTimer = 0;
        SnapCamera();
        StartMusic(room.Area);
        if ((visitedMask & (1 << room.Area)) == 0)
        {
            visitedMask |= 1 << room.Area;
            areaTitleArea = room.Area;
            areaTitleTime = 3f;
            Save();
        }
        if (instant) { fade = 0; fadePhase = 0; }
    }

    private void SnapCamera()
    {
        var room = RoomNow;
        camX = Clamp(px + PlayerW / 2 - ViewW / 2, 0, Math.Max(0, room.W * Tile - ViewW));
        camY = Clamp(py + PlayerH / 2 - ViewH / 2, 0, Math.Max(0, room.H * Tile - ViewH));
        if (room.W * Tile < ViewW) camX = (room.W * Tile - ViewW) / 2;
        if (room.H * Tile < ViewH) camY = (room.H * Tile - ViewH) / 2;
    }

    private static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;

    private byte TileAt(Room room, int tx, int ty)
    {
        if (tx < 0 || ty < 0 || tx >= room.W || ty >= room.H) return 1;
        return room.Grid[tx, ty];
    }

    private bool SolidAt(Room room, float x, float y)
        => TileAt(room, (int)Math.Floor(x / Tile), (int)Math.Floor(y / Tile)) == 1;

    // ---------- loop ----------
    public void SurfaceCreated(ISurfaceHolder holder) => StartLoop();
    public void SurfaceChanged(ISurfaceHolder holder, Format format, int width, int height)
    {
        surfaceW = width; surfaceH = height;
    }
    public void SurfaceDestroyed(ISurfaceHolder holder) => StopLoop();
    public void ResumeGame()
    {
        StartLoop();
        if (soundOn && musicPlayer != null) { try { musicPlayer.Start(); } catch { } }
        else if (soundOn) StartMusic(RoomNow.Area);
    }
    public void PauseGame()
    {
        StopLoop();
        try { musicPlayer?.Pause(); } catch { }
        soundPool?.AutoPause();
    }

    private void StartLoop()
    {
        if (running) return;
        running = true;
        thread = new Thread(Loop) { IsBackground = true, Name = "lumenfall" };
        thread.Start();
    }

    private void StopLoop()
    {
        running = false;
        thread?.Join(300);
        thread = null;
    }

    private void Loop()
    {
        long freq = Stopwatch.Frequency;
        long last = Stopwatch.GetTimestamp();
        double acc = 0;
        while (running)
        {
            long frameStart = Stopwatch.GetTimestamp();
            long now = frameStart;
            double dt = (now - last) / (double)freq;
            last = now;
            if (dt > 0.25) dt = 0.25;
            acc += dt;
            int steps = 0;
            while (acc >= StepDt && steps < 4)
            {
                Update(StepDt);
                acc -= StepDt;
                steps++;
            }
            if (steps == 4) acc = 0;

            var holder = Holder;
            Canvas? canvas = null;
            try
            {
                canvas = holder?.LockCanvas();
                if (canvas != null) Draw(canvas);
            }
            catch { }
            finally
            {
                if (canvas != null)
                {
                    try { holder?.UnlockCanvasAndPost(canvas); } catch { }
                }
            }

            double frameMs = (Stopwatch.GetTimestamp() - frameStart) * 1000.0 / freq;
            frameMsAvg = frameMsAvg * 0.95f + (float)frameMs * 0.05f;
            int sleep = (int)(16.6 - frameMs);
            if (sleep > 0) Thread.Sleep(sleep);
        }
    }

    // ---------- update ----------
    private void Update(float dt)
    {
        if (hitstop > 0)
        {
            hitstop -= dt;
            UpdateParticles(dt * 0.25f);
            return;
        }
        if (shake > 0) shake = Math.Max(0, shake - dt * 26f);
        time += dt;
        if (toastTime > 0) toastTime -= dt;
        if (areaTitleTime > 0) areaTitleTime -= dt;
        UpdateParticles(dt);
        UpdateFade(dt);
        if (state != State.Playing) return;
        playTime += dt;
        UpdatePlayer(dt);
        UpdateEnemies(dt);
        UpdateInteractions(dt);
        // camera suave com lookahead + deadzone (sem enjoo), presa a sala
        var room = RoomNow;
        float tx = px + PlayerW / 2 - ViewW / 2 + facing * 72f + vx * 0.12f;
        float ty = py + PlayerH / 2 - ViewH / 2 - 30 + Clamp(vy * 0.09f, -70, 95);
        float dxCam = tx - camX, dyCam = ty - camY;
        if (Math.Abs(dxCam) > 34) camX += (dxCam - Math.Sign(dxCam) * 34) * Math.Min(1f, dt * 6.5f);
        if (Math.Abs(dyCam) > 46) camY += (dyCam - Math.Sign(dyCam) * 46) * Math.Min(1f, dt * 5.5f);
        // ambiente: borbulhas nos Canais, estalos na Forja
        ambientTimer -= dt;
        if (ambientTimer <= 0)
        {
            ambientTimer = 2.4f + (float)rng.NextDouble() * 3.2f;
            if (room.Area == 2) PlaySfx("sfx-agua", 0.16f, 0.7f);
            else if (room.Area == 3) PlaySfx("sfx-lava", 0.15f, 0.8f);
        }
        camX = Clamp(camX, 0, Math.Max(0, room.W * Tile - ViewW));
        camY = Clamp(camY, 0, Math.Max(0, room.H * Tile - ViewH));
        if (room.W * Tile < ViewW) camX = (room.W * Tile - ViewW) / 2;
        if (room.H * Tile < ViewH) camY = (room.H * Tile - ViewH) / 2;
        // Lume segue com atraso, flutuando
        float lx = px + PlayerW / 2 - facing * 55;
        float ly = py - 26 + (float)Math.Sin(time * 3.2) * 9;
        lumeX += (lx - lumeX) * Math.Min(1f, dt * 4.5f);
        lumeY += (ly - lumeY) * Math.Min(1f, dt * 4.5f);
        if (rng.NextDouble() < dt * 6)
            SpawnParticle(lumeX, lumeY, (float)(rng.NextDouble() - 0.5) * 30, 24, 0.7f, 3.5f, 0xFFD98A);
    }

    private void UpdateFade(float dt)
    {
        if (fadePhase == 1)
        {
            fade += dt * 3.4f;
            if (fade >= 1f && pendingDoor != null)
            {
                fade = 1f;
                EnterRoom(pendingDoor.TargetRoom, pendingDoor.SpawnX, pendingDoor.SpawnY);
                pendingDoor = null;
                fadePhase = 2;
            }
        }
        else if (fadePhase == 2)
        {
            fade -= dt * 3.4f;
            if (fade <= 0) { fade = 0; fadePhase = 0; }
        }
    }

    private bool InWater()
    {
        var room = RoomNow;
        return TileAt(room, (int)((px + PlayerW / 2) / Tile), (int)((py + PlayerH * 0.6f) / Tile)) == 4;
    }

    private void UpdatePlayer(float dt)
    {
        if (coyote > 0) coyote -= dt;
        if (jumpBuffer > 0) jumpBuffer -= dt;
        if (dashCd > 0) dashCd -= dt;
        if (attackCd > 0) attackCd -= dt;
        if (attackTime > 0) attackTime -= dt;
        if (attackBuffer > 0) attackBuffer -= dt;
        if (hurtTime > 0) hurtTime -= dt;
        if (invuln > 0) invuln -= dt;
        if (benchCd > 0) benchCd -= dt;
        if (doubleAnim > 0) doubleAnim -= dt;
        if (landTime > 0) landTime -= dt;
        if (dropTimer > 0) dropTimer -= dt;
        if (glideSndCd > 0) glideSndCd -= dt;
        if (attackBuffer > 0 && attackCd <= 0) { attackBuffer = 0; DoAttack(); }

        bool water = InWater();
        if (water && !wasInWater && vy > 260) { PlaySfx("sfx-agua", 0.7f); Burst(px + PlayerW / 2, py + PlayerH - 10, 10, 0x6FD3E8, 150); }
        wasInWater = water;
        int input = (btnRight || keyRight ? 1 : 0) - (btnLeft || keyLeft ? 1 : 0);
        if (input != 0 && dashTime <= 0) facing = input;
        jumpHeld = touchMap.ContainsValue(Btn.Jump) || keyJump;

        gliding = false;
        if (dashTime > 0)
        {
            dashTime -= dt;
            vx = facing * 980f;
            vy = water ? vy * 0.6f : 0;
            SpawnParticle(px + PlayerW / 2, py + PlayerH / 2,
                -facing * 60, (float)(rng.NextDouble() - 0.5) * 40, 0.35f, 5f, 0x9FE8FF);
        }
        else
        {
            float target = input * MoveSpeed * (water ? 0.62f : 1f);
            // virada responsiva: freia forte ao inverter, acelera suave ao sair
            float rate = grounded
                ? (input == 0 ? 16f : (Math.Sign(vx) != 0 && Math.Sign(vx) != input ? 26f : 13f))
                : (input == 0 ? 4.5f : 10f);
            vx += (target - vx) * Math.Min(1f, dt * rate);
            // gravidade de apice (flutua no topo) e de queda (desce firme)
            float g = Gravity;
            if (!water)
            {
                if (Math.Abs(vy) < 190f) g *= 0.68f;
                else if (vy > 0) g *= 1.28f;
            }
            vy += g * (water ? 0.22f : 1f) * dt;
            float fallCap = water ? 260f : 1180f;
            // planar com as Asas de Lume: segurar PULAR caindo
            if (HasWings && jumpHeld && !grounded && vy > 130f && !water)
            {
                gliding = true;
                vy = Math.Min(vy, 150f);
                if (glideSndCd <= 0) { glideSndCd = 0.65f; PlaySfx("sfx-planar", 0.35f); }
                if (rng.NextDouble() < dt * 22)
                    SpawnParticle(px + PlayerW / 2 - facing * 30, py + 16,
                        -facing * 90, 40, 0.4f, 4f, 0xFFD98A);
            }
            if (vy > fallCap) vy = fallCap;
            if (water) vy *= 1f - Math.Min(0.9f, dt * 2.2f);
        }
        if (vy > fallPeak) fallPeak = vy;

        if (jumpBuffer > 0 && fadePhase == 0)
        {
            if (water)
            {
                vy = -540f;
                jumpBuffer = 0;
                PlaySfx("sfx-agua", 0.5f, 1.25f);
                Burst(px + PlayerW / 2, py + PlayerH, 6, 0x6FD3E8, 130);
            }
            else if (grounded || coyote > 0)
            {
                vy = -JumpVel;
                grounded = false; coyote = 0; jumpBuffer = 0; onPlatform = false;
                PlaySfx("sfx-pulo", 0.8f);
                Burst(px + PlayerW / 2, py + PlayerH, 5, 0xCFFFE8, 90);
            }
            else if (canDouble)
            {
                // pulo duplo desde o inicio; Brasa 1 deixa ele mais alto
                vy = -JumpVel * (HasWings ? 1.0f : 0.94f);
                canDouble = false; jumpBuffer = 0;
                doubleAnim = 0.38f;
                PlaySfx("sfx-pulo-duplo", 0.9f);
                // anel da Lume sob os pes
                for (int i = 0; i < 14; i++)
                {
                    double a = i / 14.0 * Math.PI * 2;
                    SpawnParticle(px + PlayerW / 2 + (float)Math.Cos(a) * 30,
                        py + PlayerH - 4 + (float)Math.Sin(a) * 8,
                        (float)Math.Cos(a) * 150, 30, 0.42f, 4.5f, 0xFFD98A);
                }
                Burst(lumeX, lumeY, 8, 0xFFD98A, 170);
            }
        }

        float impact = fallPeak;
        wasGrounded = grounded;
        MoveAndCollide(dt);
        if (grounded)
        {
            coyote = 0.13f;
            canDouble = true;
            canDashAir = true;
            if (!wasGrounded)
            {
                landTime = impact > 760 ? 0.22f : 0.14f;
                PlaySfx(InWater() ? "sfx-agua" : "sfx-pouso",
                    Clamp(0.3f + impact / 1600f, 0.3f, 0.95f));
                Burst(px + PlayerW / 2, py + PlayerH, impact > 760 ? 10 : 5,
                    AreaColors[RoomNow.Area, 2], 110);
                if (impact > 980) shake = Math.Max(shake, 3.5f);
            }
            fallPeak = 0;
            if (!TouchingHazard())
            {
                safeX = px; safeY = py; safeRoom = roomIndex;
            }
        }
        if (Math.Abs(vx) > 30 && grounded)
        {
            runAnim += dt * Math.Abs(vx) / 40f;
            stepTimer -= dt * Math.Abs(vx);
            if (stepTimer <= 0) { stepTimer = 118f; PlayStep(); }
        }

        if (TouchingHazard() && invuln <= 0)
        {
            Hurt(1, px + PlayerW / 2 < safeX ? 1 : -1);
            if (hp > 0 && safeRoom == roomIndex) { px = safeX; py = safeY; vx = 0; vy = 0; }
        }
    }

    // Descer de plataforma flutuante (botao v / S / seta baixo)
    private void TryDrop()
    {
        if (state != State.Playing || !grounded || !onPlatform) return;
        dropTimer = 0.28f;
        grounded = false; onPlatform = false; coyote = 0;
        py += 6f;
        vy = Math.Max(vy, 90f);
        PlaySfx("sfx-ui", 0.35f, 0.7f);
    }

    private bool TouchingHazard()
    {
        var room = RoomNow;
        int x0 = (int)Math.Floor((px + 6) / Tile), x1 = (int)Math.Floor((px + PlayerW - 6) / Tile);
        int y0 = (int)Math.Floor((py + PlayerH - 14) / Tile), y1 = (int)Math.Floor((py + PlayerH - 2) / Tile);
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                byte t = TileAt(room, x, y);
                if (t == 3 || t == 5) return true;
            }
        return false;
    }

    // Colisao varrida (swept). Plataformas (tile 2) sao one-way robustas:
    // - pouso detectado varrendo todo o caminho dos pes neste passo
    //   (queda rapida nao atravessa);
    // - tolerancia de borda de 16px: quem chega lateralmente ou no apice
    //   do pulo com os pes um pouco abaixo do topo ainda pousa
    //   (antes: prevBottom <= topo+1 fazia atravessar nesses casos);
    // - snap de chao de 12px ao andar sobre a plataforma (sem flicker
    //   de grounded nas bordas/juncoes);
    // - pular de baixo atravessa e pousa ao cair; botao v desce.
    private void MoveAndCollide(float dt)
    {
        var room = RoomNow;
        // X (so solidos bloqueiam; plataforma nunca bloqueia de lado)
        px += vx * dt;
        int y0 = (int)Math.Floor((py + 2) / Tile), y1 = (int)Math.Floor((py + PlayerH - 2) / Tile);
        if (vx > 0)
        {
            int tx = (int)Math.Floor((px + PlayerW) / Tile);
            for (int y = y0; y <= y1; y++)
                if (TileAt(room, tx, y) == 1) { px = tx * Tile - PlayerW - 0.01f; vx = 0; break; }
        }
        else if (vx < 0)
        {
            int tx = (int)Math.Floor(px / Tile);
            for (int y = y0; y <= y1; y++)
                if (TileAt(room, tx, y) == 1) { px = (tx + 1) * Tile + 0.01f; vx = 0; break; }
        }
        // Y varrido
        float prevBottom = py + PlayerH;
        float prevTop = py;
        py += vy * dt;
        float newBottom = py + PlayerH;
        grounded = false;
        onPlatform = false;
        int x0 = (int)Math.Floor((px + 1) / Tile), x1 = (int)Math.Floor((px + PlayerW - 1) / Tile);
        if (vy >= 0)
        {
            // suporte continuo: ja estava no chao e anda sobre ele
            float snap = wasGrounded ? 12f : 0f;
            float bestTop = float.MaxValue;
            bool bestPlat = false;
            int tyFrom = (int)Math.Floor((prevBottom - 16f) / Tile);
            int tyTo = (int)Math.Floor((newBottom + snap) / Tile);
            for (int ty = tyFrom; ty <= tyTo; ty++)
            {
                float top = ty * Tile;
                if (top < prevBottom - 16f || top > newBottom + snap) continue;
                for (int x = x0; x <= x1; x++)
                {
                    byte t = TileAt(room, x, ty);
                    bool solid = t == 1;
                    bool plat = t == 2 && dropTimer <= 0;
                    if ((solid || plat) && top < bestTop)
                    {
                        bestTop = top;
                        bestPlat = plat && !solid;
                    }
                }
            }
            if (bestTop != float.MaxValue)
            {
                py = bestTop - PlayerH;
                vy = 0;
                grounded = true;
                onPlatform = bestPlat;
            }
        }
        else
        {
            int ty = (int)Math.Floor(py / Tile);
            int tyPrev = (int)Math.Floor(prevTop / Tile);
            for (int row = ty; row <= tyPrev; row++)
            {
                bool hit = false;
                for (int x = x0; x <= x1; x++)
                    if (TileAt(room, x, row) == 1) { hit = true; break; }
                if (hit) { py = (row + 1) * Tile + 0.01f; vy = 0; break; }
            }
        }
    }

    private void Hurt(int dmg, int knockDir)
    {
        if (invuln > 0 || state != State.Playing) return;
        hp -= dmg;
        hurtTime = 0.35f;
        invuln = 1.1f;
        shake = Math.Max(shake, 5f);
        PlaySfx("sfx-dano", 0.9f);
        vx = knockDir * 300f;
        vy = -360f;
        Burst(px + PlayerW / 2, py + PlayerH / 2, 10, 0xFF8A7A, 200);
        if (hp <= 0) Die();
    }

    private void Die()
    {
        PlaySfx("sfx-morte", 0.9f);
        hp = 5;
        toast = "A escuridão te devolve ao banco...";
        toastTime = 2.6f;
        fade = 1f; fadePhase = 2;
        EnterRoom(benchRoom, benchSpawnX, benchSpawnY);
    }

    private void TryAttack()
    {
        // buffer: apertar um pouco antes do fim do cooldown ainda ataca
        if (state != State.Playing) return;
        attackBuffer = 0.18f;
    }

    private void DoAttack()
    {
        attackCd = 0.34f;
        attackTime = 0.24f;
        comboStep = (comboStep + 1) % 3;
        PlaySfx("sfx-ataque", 0.75f, comboStep == 2 ? 0.82f : 1f + comboStep * 0.07f);
        if (!grounded) vy = Math.Min(vy, 60f); // ataque aereo segura a queda um instante
        float hx = facing > 0 ? px + PlayerW - 6 : px - 82;
        float hy = py + 4;
        bool hitAny = false;
        foreach (var e in enemies)
        {
            if (e.Dead || e.AiState == 5) continue;
            if (hx < e.X + e.W && hx + 88 > e.X && hy < e.Y + e.H && hy + 92 > e.Y)
            {
                hitAny = true;
                e.Hp--;
                e.Flash = 0.16f;
                float kb = comboStep == 2 ? 1.7f : 1f;
                e.Vx = facing * (e.Kind == 2 ? 110 : 340) * kb;
                if (e.Kind == 1) e.Vy = -170;
                e.AiState = 4; // atordoado (stagger)
                e.AiTime = e.Kind == 2 ? 0.16f : 0.3f;
                Burst(e.X + e.W / 2, e.Y + e.H / 2, 8, 0xFFE9A8, 210);
                if (e.Hp <= 0)
                {
                    e.AiState = 5;
                    e.DeathTime = 0.45f;
                    hitstop = Math.Max(hitstop, 0.045f);
                    shake = Math.Max(shake, 3f);
                    PlaySfx("sfx-inimigo-morre", 0.85f);
                    Burst(e.X + e.W / 2, e.Y + e.H / 2, 22, AreaColors[RoomNow.Area, 2], 280);
                }
                else PlaySfx("sfx-acerto", 0.85f);
                // pogo: acertar de cima devolve o pulo (e o pulo duplo)
                if (!grounded && py + PlayerH < e.Y + e.H * 0.6f)
                {
                    vy = -640f;
                    canDouble = true;
                    canDashAir = true;
                }
            }
        }
        if (hitAny) hitstop = Math.Max(hitstop, 0.028f);
    }

    private void TryDash()
    {
        if (state != State.Playing || !HasDash || dashCd > 0) return;
        if (!grounded && !canDashAir && !InWater()) return;
        dashTime = 0.16f;
        dashCd = 0.55f;
        if (!grounded) canDashAir = false;
        invuln = Math.Max(invuln, 0.22f); // i-frames curtos do dash
        PlaySfx("sfx-dash", 0.8f);
    }

    private void UpdateEnemies(float dt)
    {
        var room = RoomNow;
        float pcx = px + PlayerW / 2, pcy = py + PlayerH / 2;
        foreach (var e in enemies)
        {
            if (e.Dead) continue;
            if (e.Flash > 0) e.Flash -= dt;
            if (e.TouchCd > 0) e.TouchCd -= dt;
            e.AnimT += dt;
            float ecx = e.X + e.W / 2, ecy = e.Y + e.H / 2;
            float distP = (float)Math.Sqrt((pcx - ecx) * (pcx - ecx) + (pcy - ecy) * (pcy - ecy));

            if (e.AiState == 5) // morrendo: animacao de morte antes de sumir
            {
                e.DeathTime -= dt;
                if (e.DeathTime <= 0) e.Dead = true;
                continue;
            }
            if (e.AiTime > 0) e.AiTime -= dt;
            else if (e.AiState == 4 || e.AiState == 3) e.AiState = 0;

            if (e.Kind == 1)
            {
                // voador: ronda a casa, alerta com telegrafo, mergulha, recupera
                if (e.AiState == 0 && distP < 5.2f * Tile && fadePhase == 0)
                {
                    e.AiState = 1; e.AiTime = 0.42f;
                    PlaySfx("sfx-alerta", 0.4f, 1.15f);
                }
                float txv = 0, tyv = 0;
                if (e.AiState == 1)
                {
                    e.Vx *= 0.86f; e.Vy *= 0.86f;
                    e.Dir = pcx >= ecx ? 1 : -1;
                    if (e.AiTime <= 0)
                    {
                        float d = Math.Max(1f, distP);
                        e.DiveVx = (pcx - ecx) / d * 430f;
                        e.DiveVy = (pcy - ecy) / d * 430f;
                        e.AiState = 2; e.AiTime = 0.42f;
                        PlaySfx("sfx-dash", 0.3f, 1.5f);
                    }
                }
                else if (e.AiState == 2)
                {
                    e.Vx = e.DiveVx; e.Vy = e.DiveVy;
                    if (e.AiTime <= 0) { e.AiState = 3; e.AiTime = 0.8f; }
                }
                else if (e.AiState == 4)
                {
                    e.Vy += Gravity * 0.5f * dt;
                }
                else
                {
                    float hx = e.HomeX + e.W / 2 + (float)Math.Sin(time * 0.7 + e.Seed) * 1.6f * Tile;
                    float hy = e.HomeY + e.H / 2 + (float)Math.Sin(time * 1.7 + e.Seed) * 22;
                    txv = Clamp((hx - ecx) * 1.6f, -95, 95);
                    tyv = Clamp((hy - ecy) * 1.6f, -80, 80)
                          + (float)Math.Sin(time * 6 + e.Seed) * 40;
                    e.Vx += (txv - e.Vx) * Math.Min(1f, dt * 2.6f);
                    e.Vy += (tyv - e.Vy) * Math.Min(1f, dt * 2.6f);
                }
                float nx = e.X + e.Vx * dt, ny = e.Y + e.Vy * dt;
                if (!SolidAt(room, nx + e.W / 2, ny + e.H / 2)) { e.X = nx; e.Y = ny; }
                else if (e.AiState == 2) { e.AiState = 3; e.AiTime = 0.7f; e.Vx = -e.Vx * 0.4f; e.Vy = -120; }
                else { e.X -= e.Vx * dt * 0.5f; e.Y -= e.Vy * dt * 0.5f; }
                if (Math.Abs(e.Vx) > 8) e.Dir = e.Vx >= 0 ? 1 : -1;
            }
            else
            {
                // terrestre: patrulha, alerta (para e encara), investida, recupera
                bool sameLevel = Math.Abs((py + PlayerH) - (e.Y + e.H)) < 1.6f * Tile;
                if (e.AiState == 0 && sameLevel && distP < 4.6f * Tile && fadePhase == 0)
                {
                    e.AiState = 1; e.AiTime = 0.45f;
                    e.Dir = pcx >= ecx ? 1 : -1;
                    PlaySfx("sfx-alerta", 0.38f);
                }
                float speed = e.Kind == 2 ? 52f : 88f;
                float want;
                if (e.AiState == 1)
                {
                    want = 0;
                    if (e.AiTime <= 0) { e.AiState = 2; e.AiTime = e.Kind == 2 ? 0.85f : 0.62f; }
                }
                else if (e.AiState == 2)
                {
                    want = e.Dir * (e.Kind == 2 ? 185f : 265f);
                    if (e.AiTime <= 0) { e.AiState = 3; e.AiTime = 0.75f; }
                }
                else if (e.AiState == 4) want = e.Vx; // knockback livre
                else if (e.AiState == 3) want = 0;
                else want = e.Dir * speed;
                if (e.AiState != 4)
                    e.Vx += (want - e.Vx) * Math.Min(1f, dt * (e.AiState == 2 ? 10f : 6f));
                else
                    e.Vx *= Math.Max(0f, 1f - dt * 5f);
                e.Vy += Gravity * dt;
                if (e.Vy > 1050) e.Vy = 1050;
                float nx = e.X + e.Vx * dt;
                float aheadX = e.Dir > 0 ? nx + e.W + 2 : nx - 2;
                bool wall = SolidAt(room, aheadX, e.Y + e.H - 8);
                bool edge = !SolidAt(room, aheadX, e.Y + e.H + 6)
                            && TileAt(room, (int)Math.Floor(aheadX / Tile),
                                      (int)Math.Floor((e.Y + e.H + 6) / Tile)) != 2;
                if ((wall || edge) && e.AiState == 0) { e.Dir = -e.Dir; e.Vx = 0; }
                else if (wall && e.AiState == 2) { e.AiState = 3; e.AiTime = 0.8f; e.Vx = 0; }
                else if (!wall) e.X = nx;
                // Y varrido com plataforma one-way (mesma regra da Nara)
                float prevBottom = e.Y + e.H;
                e.Y += e.Vy * dt;
                if (e.Vy >= 0)
                {
                    int tyFrom = (int)Math.Floor((prevBottom - 10f) / Tile);
                    int tyTo = (int)Math.Floor((e.Y + e.H) / Tile);
                    int ex0 = (int)Math.Floor((e.X + 3) / Tile), ex1 = (int)Math.Floor((e.X + e.W - 3) / Tile);
                    float best = float.MaxValue;
                    for (int ty = tyFrom; ty <= tyTo; ty++)
                    {
                        float top = ty * Tile;
                        if (top < prevBottom - 10f || top > e.Y + e.H) continue;
                        for (int x = ex0; x <= ex1; x++)
                        {
                            byte t = TileAt(room, x, ty);
                            if ((t == 1 || t == 2) && top < best) best = top;
                        }
                    }
                    if (best != float.MaxValue) { e.Y = best - e.H; e.Vy = 0; }
                }
            }
            // contato (nao machuca morrendo/atordoado)
            if (e.TouchCd <= 0 && invuln <= 0 && e.AiState != 4
                && px + 6 < e.X + e.W && px + PlayerW - 6 > e.X
                && py + 8 < e.Y + e.H && py + PlayerH > e.Y)
            {
                e.TouchCd = 0.8f;
                Hurt(1, pcx < ecx ? -1 : 1);
            }
        }
    }

    private void UpdateInteractions(float dt)
    {
        var room = RoomNow;
        float pcx = px + PlayerW / 2;
        // placas
        nearSign = null;
        foreach (var s in room.Signs)
            if (Math.Abs(pcx - s.X) < 1.4f * Tile && Math.Abs(py + PlayerH - s.Y) < 1.6f * Tile)
                nearSign = s;
        if (nearSign != null && prevNearSign == null) PlaySfx("sfx-placa", 0.55f);
        prevNearSign = nearSign;
        // banco: cura + salva
        foreach (var (bx, by) in room.Benches)
        {
            if (Math.Abs(pcx - bx) < 1.3f * Tile && Math.Abs(py + PlayerH - by) < 1.4f * Tile && benchCd <= 0)
            {
                benchCd = 2f;
                bool changed = benchRoom != roomIndex || hp < 5;
                benchRoom = roomIndex;
                benchSpawnX = bx / Tile;
                benchSpawnY = by / Tile;
                hp = 5;
                Save();
                if (changed)
                {
                    PlaySfx("sfx-banco", 0.85f);
                    toast = "Banco de descanso — vida restaurada e progresso salvo.";
                    toastTime = 2.4f;
                    Burst(bx, by - 40, 12, 0x9FE8C8, 140);
                }
            }
        }
        // Brasa
        if (room.BrasaId >= 0 && (brasaMask & (1 << room.BrasaId)) == 0)
        {
            float bx = room.BrasaX, by = room.BrasaY + (float)Math.Sin(time * 2.4) * 7;
            if (Math.Abs(pcx - bx) < 62 && Math.Abs(py + PlayerH / 2 - by) < 86)
            {
                brasaMask |= 1 << room.BrasaId;
                abilityShown = room.BrasaId;
                PlaySfx("sfx-brasa", 0.95f);
                hp = 5;
                Save();
                Burst(bx, by, 34, 0xFFD98A, 320);
                state = State.Ability;
            }
        }
        // altar da Torre
        if (room.HasAltar && BrasaCount() == 4
            && Math.Abs(pcx - room.AltarX) < 70 && Math.Abs(py + PlayerH - room.AltarY) < 130)
        {
            won = true;
            Save();
            PlaySfx("sfx-vitoria", 0.95f);
            state = State.Victory;
        }
        // portas
        if (fadePhase == 0)
        {
            foreach (var d in room.Doors)
            {
                if (pcx > d.X && pcx < d.X + d.W && py + PlayerH > d.Y + 20 && py < d.Y + d.H)
                {
                    if (BrasaCount() < d.NeedBrasas || (d.NeedDash && !HasDash))
                    {
                        if (toastTime <= 0) { toast = d.LockedMsg; toastTime = 2.2f; }
                        // empurra de volta para nao ficar preso no gatilho
                        px += pcx < d.X + d.W / 2 ? -3 : 3;
                        break;
                    }
                    pendingDoor = d;
                    fadePhase = 1;
                    PlaySfx("sfx-porta", 0.6f);
                    break;
                }
            }
        }
    }

    private void SpawnParticle(float x, float y, float vx, float vy, float life, float size, int color)
    {
        foreach (var p in particles)
        {
            if (p.Active) continue;
            p.Active = true; p.X = x; p.Y = y; p.Vx = vx; p.Vy = vy;
            p.Life = life; p.MaxLife = life; p.Size = size; p.Color = color;
            return;
        }
    }

    private void Burst(float x, float y, int count, int color, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            double a = rng.NextDouble() * Math.PI * 2;
            float sp = speed * (0.3f + (float)rng.NextDouble() * 0.7f);
            SpawnParticle(x, y, (float)Math.Cos(a) * sp, (float)Math.Sin(a) * sp - 60,
                0.45f + (float)rng.NextDouble() * 0.5f, 3 + (float)rng.NextDouble() * 4, color);
        }
    }

    private void UpdateParticles(float dt)
    {
        foreach (var p in particles)
        {
            if (!p.Active) continue;
            p.Life -= dt;
            if (p.Life <= 0) { p.Active = false; continue; }
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            p.Vy += 260f * dt;
        }
    }

    // ---------- desenho ----------
    private void Draw(Canvas canvas)
    {
        float scale = Math.Min(surfaceW / ViewW, surfaceH / ViewH);
        float ox = (surfaceW - ViewW * scale) / 2;
        float oy = (surfaceH - ViewH * scale) / 2;
        paint.Color = Color.Black;
        paint.SetStyle(Paint.Style.Fill);
        canvas.DrawRect(0, 0, surfaceW, surfaceH, paint);
        canvas.Save();
        canvas.Translate(ox, oy);
        canvas.Scale(scale, scale);
        canvas.ClipRect(0, 0, ViewW, ViewH);

        if (state == State.Title) DrawTitle(canvas);
        else if (state == State.Intro) DrawIntro(canvas);
        else if (state == State.Victory) DrawVictory(canvas);
        else
        {
            DrawWorld(canvas);
            DrawHud(canvas);
            DrawControls(canvas);
            if (state == State.Ability) DrawAbility(canvas);
            if (state == State.Paused) DrawPause(canvas);
        }
        if (fade > 0)
        {
            paint.Color = Color.Argb((int)(fade * 255), 0, 0, 0);
            canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        }
        canvas.Restore();
    }

    private void DrawWorld(Canvas canvas)
    {
        var room = RoomNow;
        int area = room.Area;
        // fundo pre-renderizado com parallax leve
        var bg = backgrounds[area];
        if (bg != null)
        {
            float off = -(camX * 0.08f % 320);
            rect.Set(off - 320, -90, off - 320 + 1600, 810);
            canvas.DrawBitmap(bg, null, rect, bmpPaint);
            rect.Set(off + 1280, -90, off + 1280 + 1600, 810);
            canvas.DrawBitmap(bg, null, rect, bmpPaint);
        }
        paint.Color = Color.Argb(34, 0, 0, 0);
        canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        if (area == 4) // Torre: luz quente crescendo
        {
            paint.Color = Color.Argb(46, 255, 214, 130);
            canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        }

        canvas.Save();
        float shX = shake > 0 ? (float)(rng.NextDouble() - 0.5) * 2 * shake : 0;
        float shY = shake > 0 ? (float)(rng.NextDouble() - 0.5) * 2 * shake : 0;
        canvas.Translate(-camX + shX, -camY + shY);
        DrawProps(canvas, room);
        DrawTiles(canvas, room);
        DrawFixtures(canvas, room);
        DrawEnemies(canvas, room);
        DrawPlayer(canvas);
        DrawLume(canvas);
        DrawParticles(canvas);
        canvas.Restore();

        // nome da area em letras grandes (primeira entrada)
        if (areaTitleTime > 0 && areaTitleArea >= 0)
        {
            float a = Math.Min(1f, Math.Min(areaTitleTime, 3f - areaTitleTime + 0.6f));
            int alpha = (int)(Clamp(a, 0, 1) * 255);
            DrawText(canvas, AreaNames[areaTitleArea], ViewW / 2, 190, 64,
                Color.Argb(alpha, 255, 240, 210), Paint.Align.Center, true);
            DrawText(canvas, AreaSub[areaTitleArea], ViewW / 2, 238, 27,
                Color.Argb(alpha, 220, 230, 220), Paint.Align.Center, false);
            paint.Color = Color.Argb(alpha, 255, 217, 138);
            canvas.DrawRect(ViewW / 2 - 190, 258, ViewW / 2 + 190, 261, paint);
        }
    }

    private static int Hash(int x, int y)
    {
        int h = x * 374761393 + y * 668265263;
        h = (h ^ (h >> 13)) * 1274126177;
        return h ^ (h >> 16);
    }

    private void DrawTiles(Canvas canvas, Room room)
    {
        // Tiles pixel seamless da grade 32, desenhados x2 nearest, so os visiveis.
        int area = room.Area;
        int x0 = Math.Max(0, (int)(camX / Tile) - 1);
        int x1 = Math.Min(room.W - 1, (int)((camX + ViewW) / Tile) + 1);
        int y0 = Math.Max(0, (int)(camY / Tile) - 1);
        int y1 = Math.Min(room.H - 1, (int)((camY + ViewH) / Tile) + 1);
        int anim = (int)(time * 2.5f) % 2;
        for (int ty = y0; ty <= y1; ty++)
        for (int tx = x0; tx <= x1; tx++)
        {
            byte t = room.Grid[tx, ty];
            if (t == 0) continue;
            int kind = t switch
            {
                2 => 2,
                3 => 3,
                4 => anim == 0 ? 4 : 6,
                5 => anim == 0 ? 5 : 7,
                _ => TileAt(room, tx, ty - 1) != 1 ? 1 : 0
            };
            var bmp = tileBmps[area, kind];
            if (bmp == null) continue;
            rect.Set(tx * Tile, ty * Tile, tx * Tile + Tile, ty * Tile + Tile);
            canvas.DrawBitmap(bmp, null, rect, bmpPaint);
        }
    }

    private void DrawProps(Canvas canvas, Room room)
    {
        // decoracao alinhada ao chao, atras da grade jogavel
        for (int tx = 2; tx < room.W - 2; tx += 5)
        {
            int h = Hash(tx, room.Area * 31 + 7);
            if ((h & 1) == 0) continue;
            for (int ty = 2; ty < room.H - 1; ty++)
            {
                if (room.Grid[tx, ty] == 1 && room.Grid[tx, ty - 1] == 0)
                {
                    var bmp = ((h >> 2) & 1) == 0 ? propA[room.Area] : propB[room.Area];
                    if (bmp != null && tx * Tile > camX - 200 && tx * Tile < camX + ViewW + 200)
                        DrawBmpFeet(canvas, bmp, tx * Tile + Tile / 2, ty * Tile, 1, 225);
                    break;
                }
            }
        }
    }

    private void DrawBmpFeet(Canvas canvas, Bitmap bmp, float cx, float feetY, int dir, int alpha = 255)
    {
        float w = bmp.Width, h = bmp.Height;
        bmpPaint.Alpha = alpha;
        if (dir < 0)
        {
            canvas.Save();
            canvas.Scale(-1, 1, cx, feetY);
            rect.Set(cx - w / 2, feetY - h, cx + w / 2, feetY);
            canvas.DrawBitmap(bmp, null, rect, bmpPaint);
            canvas.Restore();
        }
        else
        {
            rect.Set(cx - w / 2, feetY - h, cx + w / 2, feetY);
            canvas.DrawBitmap(bmp, null, rect, bmpPaint);
        }
        bmpPaint.Alpha = 255;
    }

    private void DrawBmpFeetSize(Canvas canvas, Bitmap bmp, float cx, float feetY, float w, float h)
    {
        rect.Set(cx - w / 2, feetY - h, cx + w / 2, feetY);
        canvas.DrawBitmap(bmp, null, rect, bmpPaint);
    }

    private void DrawFixtures(Canvas canvas, Room room)
    {
        foreach (var d in room.Doors)
        {
            if (d.W > 2 * Tile) continue; // gatilho de queda invisivel
            var bmp = d.Gate ? gateBmp : archBmp;
            float cx = d.X + d.W / 2, feet = d.Y + d.H;
            paint.Color = Color.Argb(190, 0, 0, 0);
            canvas.DrawRect(d.X + 8, d.Y + 14, d.X + d.W - 8, feet, paint);
            if (bmp != null) DrawBmpFeetSize(canvas, bmp, cx, feet, 2 * Tile, 3 * Tile);
            if ((d.NeedBrasas > BrasaCount() || (d.NeedDash && !HasDash)) && d.Gate)
            {
                paint.Color = Color.Argb(120, 255, 120, 60);
                canvas.DrawCircle(cx, d.Y + d.H / 2, 13, paint);
            }
        }
        foreach (var (bx, by) in room.Benches)
        {
            if (glowBmp != null)
            {
                rect.Set(bx - 90, by - 150, bx + 90, by + 30);
                bmpPaint.Alpha = 90;
                canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
                bmpPaint.Alpha = 255;
            }
            var bench = benchBmp[room.Area];
            if (bench != null) DrawBmpFeet(canvas, bench, bx, by, 1);
        }
        foreach (var s in room.Signs)
        {
            var sign = signBmp[room.Area];
            if (sign != null) DrawBmpFeet(canvas, sign, s.X, s.Y, 1);
        }
        if (room.BrasaId >= 0 && (brasaMask & (1 << room.BrasaId)) == 0)
        {
            float by = room.BrasaY + (float)Math.Sin(time * 2.4) * 7;
            if (glowBmp != null)
            {
                rect.Set(room.BrasaX - 110, by - 110, room.BrasaX + 110, by + 110);
                canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
            }
            if (brasaBmp != null) DrawBmpFeet(canvas, brasaBmp, room.BrasaX, by + Tile / 2, 1);
        }
        if (room.HasAltar)
        {
            float ax = room.AltarX, ay = room.AltarY;
            if (glowBmp != null)
            {
                rect.Set(ax - 190, ay - 330, ax + 190, ay + 50);
                canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
            }
            if (archBmp != null) DrawBmpFeetSize(canvas, archBmp, ax, ay, 224, 336);
            paint.Color = new Color(0xC9A84C);
            canvas.DrawRect(ax - 46, ay - 120, ax + 46, ay, paint);
            paint.Color = new Color(0xFFE9A8);
            canvas.DrawCircle(ax, ay - 168, 52, paint);
            paint.Color = Color.White;
            canvas.DrawCircle(ax, ay - 168, 34, paint);
            for (int i = 0; i < BrasaCount(); i++)
            {
                float ang = time * 1.4f + i * (float)(Math.PI / 2);
                float ox = ax + (float)Math.Cos(ang) * 96;
                float oy = ay - 168 + (float)Math.Sin(ang) * 40;
                if (brasaBmp != null)
                {
                    rect.Set(ox - 22, oy - 30, ox + 22, oy + 30);
                    canvas.DrawBitmap(brasaBmp, null, rect, bmpPaint);
                }
            }
        }
    }

    private void DrawEnemies(Canvas canvas, Room room)
    {
        foreach (var e in enemies)
        {
            if (e.Dead) continue;
            int area = room.Area;
            Bitmap? bmp;
            if (e.AiState == 5) bmp = enemyDeath[area];
            else if (e.Flash > 0 && e.AiState == 4) bmp = enemyHurt[area];
            else if (e.AiState == 1 || e.AiState == 2)
                bmp = e.Kind == 1 ? enemyAtkF[area] : enemyAtkG[area];
            else if (e.Kind == 1)
                bmp = enemyFly[area, (int)(e.AnimT * (e.AiState == 3 ? 6f : 10f) + e.Seed) % 4];
            else
            {
                float rate = e.AiState == 2 ? 13f : 7f;
                bmp = enemyGround[area, (int)(e.AnimT * rate + e.Seed) % 4];
            }
            paint.Color = Color.Argb(90, 0, 0, 0);
            rect.Set(e.X + 4, e.Y + e.H - 7, e.X + e.W - 4, e.Y + e.H + 3);
            canvas.DrawOval(rect, paint);
            float bob = e.Kind == 1 && e.AiState != 2 ? (float)Math.Sin(time * 6 + e.Seed) * 4 : 0;
            // telegrafo do alerta: tremida + "!" antes do ataque
            float jx = e.AiState == 1 ? (float)(rng.NextDouble() - 0.5) * 5f : 0;
            if (bmp != null)
            {
                int alpha = e.AiState == 5
                    ? (int)(Clamp(e.DeathTime / 0.45f, 0, 1) * 255) : 255;
                if (e.Kind == 2) DrawBmpFeetSize(canvas, bmp, e.X + e.W / 2 + jx, e.Y + e.H + bob, 2 * Tile, 2 * Tile);
                else DrawBmpFeet(canvas, bmp, e.X + e.W / 2 + jx, e.Y + e.H + bob, e.Dir, alpha);
            }
            else
            {
                paint.Color = Color.Argb(255, 200, 80, 80);
                canvas.DrawRect(e.X, e.Y, e.X + e.W, e.Y + e.H, paint);
            }
            if (e.AiState == 1)
                DrawText(canvas, "!", e.X + e.W / 2, e.Y - 14, 40,
                    Color.Argb(255, 255, 92, 64), Paint.Align.Center, true);
        }
    }

    private void DrawPlayer(Canvas canvas)
    {
        if (invuln > 0 && hurtTime <= 0 && ((int)(time * 14) % 2 == 0) && state == State.Playing)
            bmpPaint.Alpha = 120;
        paint.Color = Color.Argb(100, 0, 0, 0);
        rect.Set(px + 2, py + PlayerH - 8, px + PlayerW - 2, py + PlayerH + 3);
        canvas.DrawOval(rect, paint);
        Bitmap? bmp;
        if (hurtTime > 0) bmp = naraHurt;
        else if (doubleAnim > 0)
            bmp = naraSpin[Math.Min(3, (int)((0.38f - doubleAnim) / 0.38f * 4))];
        else if (attackTime > 0)
            bmp = naraAttackF[attackTime > 0.17f ? 0 : attackTime > 0.07f ? 1 : 2];
        else if (dashTime > 0)
            bmp = naraDashF[dashTime > 0.11f ? 0 : dashTime > 0.05f ? 1 : 2];
        else if (!grounded)
            bmp = gliding ? naraGlide
                : vy < -190 ? naraJump : vy > 230 ? naraFall : naraApex;
        else if (landTime > 0 && Math.Abs(vx) < 190) bmp = naraLand;
        else if (touchMap.ContainsValue(Btn.Down) && Math.Abs(vx) < 60) bmp = naraCrouch;
        else if (Math.Abs(vx) > 30) bmp = naraRun[(int)runAnim % 8];
        else bmp = naraIdle[(int)(time * 2.6) % 4];
        if (dashTime > 0 && naraDashF[1] != null)
        {
            for (int i = 3; i >= 1; i--)
                DrawBmpFeet(canvas, naraDashF[1]!, px + PlayerW / 2 - facing * i * 26,
                    py + PlayerH, facing, 52 + (3 - i) * 42);
        }
        // indicador do pulo duplo: ponto dourado = disponivel
        if (!grounded && canDouble)
        {
            paint.Color = Color.Argb(220, 255, 217, 138);
            canvas.DrawCircle(px + PlayerW / 2, py - 14 + (float)Math.Sin(time * 6) * 3, 5.5f, paint);
        }
        if (bmp != null)
            DrawBmpFeet(canvas, bmp, px + PlayerW / 2, py + PlayerH, facing);
        bmpPaint.Alpha = 255;
        // arco de corte da agulha (sprite pixel)
        var slashNow = slashF[comboStep % 2];
        if (attackTime > 0 && slashNow != null)
        {
            float cx = px + PlayerW / 2 + facing * 44;
            bmpPaint.Alpha = (int)(Clamp(attackTime / 0.22f, 0, 1) * 255);
            if (facing < 0)
            {
                canvas.Save();
                canvas.Scale(-1, 1, cx, py + PlayerH / 2);
            }
            rect.Set(cx - 42, py - 8, cx + 42, py + PlayerH + 16);
            canvas.DrawBitmap(slashNow, null, rect, bmpPaint);
            if (facing < 0) canvas.Restore();
            bmpPaint.Alpha = 255;
        }
    }

    private void DrawLume(Canvas canvas)
    {
        if (glowBmp != null)
        {
            float r = 82 + (float)Math.Sin(time * 4) * 9;
            rect.Set(lumeX - r, lumeY - r, lumeX + r, lumeY + r);
            bmpPaint.Alpha = 200;
            canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
            bmpPaint.Alpha = 255;
        }
        var moth = lumeBmp[(int)(time * (gliding ? 18 : 11)) % 4];
        if (moth != null)
        {
            float bob = (float)Math.Sin(time * 7) * 3;
            rect.Set(lumeX - 38, lumeY - 57 + bob, lumeX + 38, lumeY + 57 + bob);
            canvas.DrawBitmap(moth, null, rect, bmpPaint);
        }
    }

    private void DrawParticles(Canvas canvas)
    {
        foreach (var p in particles)
        {
            if (!p.Active) continue;
            int a = (int)(Clamp(p.Life / p.MaxLife, 0, 1) * 235);
            paint.Color = Color.Argb(a, (p.Color >> 16) & 255, (p.Color >> 8) & 255, p.Color & 255);
            canvas.DrawCircle(p.X, p.Y, p.Size, paint);
        }
    }

    // ---------- HUD / controles / telas ----------
    private void DrawText(Canvas canvas, string text, float x, float y, float size,
        int color, Paint.Align align, bool bold)
    {
        paint.Color = new Color(color);
        paint.TextSize = size;
        paint.TextAlign = align;
        paint.SetTypeface(bold ? Typeface.DefaultBold : Typeface.Default);
        paint.SetStyle(Paint.Style.Fill);
        float ly = y;
        foreach (var line in text.Split('\n'))
        {
            canvas.DrawText(line, x, ly, paint);
            ly += size * 1.28f;
        }
    }

    private void DrawHud(Canvas canvas)
    {
        // coracoes
        for (int i = 0; i < 5; i++)
        {
            float cx = 44 + i * 46, cy = 42;
            var heart = i < hp ? heartFull : heartEmpty;
            if (heart != null)
            {
                rect.Set(cx - 22, cy - 33, cx + 22, cy + 33);
                canvas.DrawBitmap(heart, null, rect, bmpPaint);
            }
        }
        // Brasas + objetivo
        for (int i = 0; i < 4; i++)
        {
            float cx = 44 + i * 46, cy = 96;
            bool got = (brasaMask & (1 << i)) != 0;
            if (brasaBmp != null)
            {
                bmpPaint.Alpha = got ? 255 : 70;
                rect.Set(cx - 15, cy - 21, cx + 15, cy + 21);
                canvas.DrawBitmap(brasaBmp, null, rect, bmpPaint);
                bmpPaint.Alpha = 255;
            }
        }
        string objective = BrasaCount() == 4
            ? "Leve as Brasas à Torre do Amanhecer"
            : "Recolha as Brasas (" + BrasaCount() + "/4)";
        DrawText(canvas, objective, 36, 148, 24, Color.Argb(230, 255, 240, 210), Paint.Align.Left, true);
        DrawText(canvas, RoomNow.Name, ViewW - 96, 44, 23, Color.Argb(200, 230, 240, 235), Paint.Align.Right, false);

        // placa de lore
        if (nearSign != null && state == State.Playing)
        {
            paint.Color = Color.Argb(205, 8, 14, 16);
            rect.Set(190, ViewH - 176, ViewW - 190, ViewH - 28);
            canvas.DrawRoundRect(rect, 18, 18, paint);
            paint.Color = Color.Argb(255, 255, 217, 138);
            canvas.DrawRect(190, ViewH - 176, ViewW - 190, ViewH - 172, paint);
            DrawText(canvas, nearSign.Title, ViewW / 2, ViewH - 136, 27,
                Color.Argb(255, 255, 217, 138), Paint.Align.Center, true);
            DrawText(canvas, nearSign.Text, ViewW / 2, ViewH - 102, 23,
                Color.Argb(255, 238, 244, 238), Paint.Align.Center, false);
        }
        else if (toastTime > 0)
        {
            paint.Color = Color.Argb(190, 8, 14, 16);
            rect.Set(240, ViewH - 108, ViewW - 240, ViewH - 44);
            canvas.DrawRoundRect(rect, 16, 16, paint);
            DrawText(canvas, toast, ViewW / 2, ViewH - 66, 25,
                Color.Argb(255, 255, 240, 210), Paint.Align.Center, true);
        }
    }

    private (float cx, float cy, float r) ButtonGeom(Btn b) => b switch
    {
        Btn.Left => (96, ViewH - 104, 62),
        Btn.Right => (248, ViewH - 104, 62),
        Btn.Jump => (ViewW - 104, ViewH - 104, 66),
        Btn.Attack => (ViewW - 252, ViewH - 88, 56),
        Btn.Dash => (ViewW - 168, ViewH - 216, 52),
        Btn.Down => (172, ViewH - 216, 46),
        Btn.Pause => (ViewW - 48, 42, 34),
        _ => (0, 0, 0)
    };

    private void DrawControls(Canvas canvas)
    {
        if (state != State.Playing) return;
        DrawBtn(canvas, Btn.Left, "◀");
        DrawBtn(canvas, Btn.Right, "▶");
        DrawBtn(canvas, Btn.Down, "▼");
        DrawBtn(canvas, Btn.Jump, "PULAR");
        DrawBtn(canvas, Btn.Attack, "⚔");
        if (HasDash)
        {
            DrawBtn(canvas, Btn.Dash, "DASH");
            if (dashCd > 0) // anel de cooldown do dash
            {
                var (dcx, dcy, dr) = ButtonGeom(Btn.Dash);
                paint.SetStyle(Paint.Style.Stroke);
                paint.Color = Color.Argb(200, 255, 217, 138);
                paint.StrokeWidth = 5f;
                rect.Set(dcx - dr + 4, dcy - dr + 4, dcx + dr - 4, dcy + dr - 4);
                canvas.DrawArc(rect, -90, 360f * (1f - dashCd / 0.55f), false, paint);
                paint.SetStyle(Paint.Style.Fill);
            }
        }
        DrawBtn(canvas, Btn.Pause, "II");
    }

    private void DrawBtn(Canvas canvas, Btn b, string label)
    {
        var (cx, cy, r) = ButtonGeom(b);
        bool active = touchMap.ContainsValue(b);
        paint.Color = Color.Argb(70, 0, 0, 0);
        canvas.DrawCircle(cx, cy + 4, r, paint);
        paint.Color = active ? Color.Argb(165, 23, 126, 122) : Color.Argb(96, 8, 26, 30);
        canvas.DrawCircle(cx, cy, r, paint);
        paint.SetStyle(Paint.Style.Stroke);
        paint.Color = active ? Color.Argb(255, 255, 217, 138) : Color.Argb(190, 127, 232, 200);
        paint.StrokeWidth = 3.5f;
        canvas.DrawCircle(cx, cy, r - 2, paint);
        paint.Color = Color.Argb(120, 255, 240, 200);
        paint.StrokeWidth = 1.6f;
        canvas.DrawCircle(cx, cy, r - 9, paint);
        paint.SetStyle(Paint.Style.Fill);
        DrawText(canvas, label, cx, cy + (label.Length > 2 ? 8 : 13),
            label.Length > 2 ? 22 : 34, Color.Argb(235, 255, 255, 255), Paint.Align.Center, true);
    }

    private void DrawPanel(Canvas canvas, float w, float h)
    {
        paint.Color = Color.Argb(215, 6, 12, 18);
        rect.Set(ViewW / 2 - w / 2, ViewH / 2 - h / 2, ViewW / 2 + w / 2, ViewH / 2 + h / 2);
        canvas.DrawRoundRect(rect, 26, 26, paint);
        paint.Color = Color.Argb(255, 255, 217, 138);
        canvas.DrawRect(ViewW / 2 - w / 2, ViewH / 2 - h / 2, ViewW / 2 + w / 2, ViewH / 2 - h / 2 + 5, paint);
    }

    private void DrawTitle(Canvas canvas)
    {
        var bg = backgrounds[0];
        if (bg != null)
        {
            rect.Set(-160, -90, 1440, 810);
            canvas.DrawBitmap(bg, null, rect, bmpPaint);
        }
        paint.Color = Color.Argb(110, 0, 0, 0);
        canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        var titleNara = naraIdle[(int)(time * 2.6) % 4];
        if (titleNara != null)
            DrawBmpFeetSize(canvas, titleNara, ViewW / 2 + 330, 560, 192, 288);
        DrawText(canvas, "LUMENFALL", ViewW / 2 - 90, 238, 104,
            Color.Argb(255, 255, 240, 205), Paint.Align.Center, true);
        DrawText(canvas, "explore. lute. acenda a luz.", ViewW / 2 - 90, 292, 31,
            Color.Argb(255, 159, 232, 200), Paint.Align.Center, false);
        DrawMenuBtn(canvas, ViewW / 2 - 90, 420, hasSave ? "CONTINUAR" : "JOGAR");
        DrawMenuBtn(canvas, ViewW / 2 - 90, 512, "HISTÓRIA");
        DrawMenuBtn(canvas, ViewW - 150, 86, soundOn ? "SOM: LIGADO" : "SOM: DESLIGADO");
        if (hasSave)
            DrawText(canvas, "Brasas: " + BrasaCount() + "/4", ViewW / 2 - 90, 592, 25,
                Color.Argb(220, 255, 217, 138), Paint.Align.Center, true);
        DrawText(canvas, "v0.5.0 • animações novas • sons • C# sem game engine", 36, ViewH - 30, 21,
            Color.Argb(170, 220, 230, 220), Paint.Align.Left, false);
    }

    private void DrawMenuBtn(Canvas canvas, float cx, float cy, string label)
    {
        paint.Color = Color.Argb(200, 10, 34, 38);
        rect.Set(cx - 190, cy - 38, cx + 190, cy + 38);
        canvas.DrawRoundRect(rect, 20, 20, paint);
        paint.Color = Color.Argb(255, 127, 232, 200);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 3;
        canvas.DrawRoundRect(rect, 20, 20, paint);
        paint.SetStyle(Paint.Style.Fill);
        DrawText(canvas, label, cx, cy + 12, label.Length > 11 ? 27 : 34,
            Color.White, Paint.Align.Center, true);
    }

    private void DrawIntro(Canvas canvas)
    {
        var bg = backgrounds[Math.Min(introPage, 3)];
        if (bg != null)
        {
            rect.Set(-160, -90, 1440, 810);
            canvas.DrawBitmap(bg, null, rect, bmpPaint);
        }
        paint.Color = Color.Argb(165, 0, 0, 0);
        canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        DrawPanel(canvas, 980, 430);
        DrawText(canvas, "A HISTÓRIA DE AURÉLIA", ViewW / 2, 196, 34,
            Color.Argb(255, 255, 217, 138), Paint.Align.Center, true);
        DrawText(canvas, IntroPages[introPage], ViewW / 2, 292, 32,
            Color.Argb(255, 242, 246, 240), Paint.Align.Center, false);
        for (int i = 0; i < IntroPages.Length; i++)
        {
            paint.Color = i == introPage ? Color.Argb(255, 255, 217, 138) : Color.Argb(120, 255, 255, 255);
            canvas.DrawCircle(ViewW / 2 - 54 + i * 36, 540, 8, paint);
        }
        DrawText(canvas, introPage < IntroPages.Length - 1 ? "toque para continuar" : "toque para começar",
            ViewW / 2, 640, 25, Color.Argb(210, 200, 230, 220), Paint.Align.Center, false);
    }

    private void DrawAbility(Canvas canvas)
    {
        paint.Color = Color.Argb(150, 0, 0, 0);
        canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        DrawPanel(canvas, 860, 360);
        if (brasaBmp != null && glowBmp != null)
        {
            rect.Set(ViewW / 2 - 130, 168, ViewW / 2 + 130, 428);
            canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
            rect.Set(ViewW / 2 - 42, 226, ViewW / 2 + 42, 370);
            canvas.DrawBitmap(brasaBmp, null, rect, bmpPaint);
        }
        if (abilityShown >= 0)
        {
            DrawText(canvas, BrasaNames[abilityShown] + " recolhida!", ViewW / 2, 452, 38,
                Color.Argb(255, 255, 240, 205), Paint.Align.Center, true);
            DrawText(canvas, AbilityNames[abilityShown], ViewW / 2, 506, 30,
                Color.Argb(255, 159, 232, 200), Paint.Align.Center, true);
        }
        DrawText(canvas, "toque para continuar", ViewW / 2, 586, 24,
            Color.Argb(210, 220, 230, 220), Paint.Align.Center, false);
    }

    private void DrawPause(Canvas canvas)
    {
        paint.Color = Color.Argb(160, 0, 0, 0);
        canvas.DrawRect(0, 0, ViewW, ViewH, paint);
        DrawPanel(canvas, 640, 470);
        DrawText(canvas, "PAUSA", ViewW / 2, 218, 52, Color.Argb(255, 255, 240, 205), Paint.Align.Center, true);
        DrawText(canvas, "Brasas: " + BrasaCount() + "/4   •   " + RoomNow.Name, ViewW / 2, 272, 26,
            Color.Argb(255, 200, 230, 220), Paint.Align.Center, false);
        DrawMenuBtn(canvas, ViewW / 2, 330, "CONTINUAR");
        DrawMenuBtn(canvas, ViewW / 2, 416, "VOLTAR AO BANCO");
        DrawMenuBtn(canvas, ViewW / 2, 502, soundOn ? "SOM: LIGADO" : "SOM: DESLIGADO");
        DrawMenuBtn(canvas, ViewW / 2, 588, "TÍTULO");
        DrawText(canvas, "quadro médio: " + frameMsAvg.ToString("0.0") + " ms",
            ViewW / 2, 618, 20, Color.Argb(150, 200, 215, 210), Paint.Align.Center, false);
    }

    private void DrawVictory(Canvas canvas)
    {
        // a manha voltando: ceu clareando de baixo para cima
        for (int i = 0; i < 24; i++)
        {
            float t = i / 23f;
            int r = (int)(24 + t * 231), g = (int)(28 + t * 168), b = (int)(52 + t * 96);
            paint.Color = Color.Argb(255, r, g, b);
            canvas.DrawRect(0, ViewH - (i + 1) * ViewH / 24, ViewW, ViewH - i * ViewH / 24, paint);
        }
        if (glowBmp != null)
        {
            rect.Set(ViewW / 2 - 320, 60, ViewW / 2 + 320, 700);
            canvas.DrawBitmap(glowBmp, null, rect, bmpPaint);
        }
        paint.Color = Color.White;
        canvas.DrawCircle(ViewW / 2, 330, 86, paint);
        paint.Color = Color.Argb(255, 255, 226, 150);
        canvas.DrawCircle(ViewW / 2, 330, 118, paint);
        var vicNara = naraVictoryF[(int)(time * 2.2) % 2];
        if (vicNara != null)
            DrawBmpFeetSize(canvas, vicNara, ViewW / 2 - 230, 640, 160, 240);
        DrawText(canvas, "A MANHÃ VOLTOU", ViewW / 2, 128, 72,
            Color.Argb(255, 62, 42, 18), Paint.Align.Center, true);
        DrawText(canvas, "As quatro Brasas reacenderam a Grande Lâmpada.\nAurélia acorda depois de cem anos de noite —\ne Vesper, enfraquecido, foge para as sombras.\n\nObrigado por jogar, Joao!",
            ViewW / 2 + 120, 470, 29, Color.Argb(255, 74, 52, 24), Paint.Align.Center, false);
        int mins = (int)(playTime / 60), secs = (int)(playTime % 60);
        DrawText(canvas, "Tempo: " + mins + "min " + secs + "s   •   toque para o título",
            ViewW / 2, 678, 24, Color.Argb(255, 90, 64, 30), Paint.Align.Center, true);
    }

    // ---------- entrada ----------
    private float ToVirtualX(float x)
    {
        float scale = Math.Min(surfaceW / ViewW, surfaceH / ViewH);
        return (x - (surfaceW - ViewW * scale) / 2) / scale;
    }
    private float ToVirtualY(float y)
    {
        float scale = Math.Min(surfaceW / ViewW, surfaceH / ViewH);
        return (y - (surfaceH - ViewH * scale) / 2) / scale;
    }

    private Btn ButtonAt(float x, float y)
    {
        foreach (var b in new[] { Btn.Left, Btn.Right, Btn.Down, Btn.Jump, Btn.Attack, Btn.Dash, Btn.Pause })
        {
            if (b == Btn.Dash && !HasDash) continue;
            var (cx, cy, r) = ButtonGeom(b);
            float dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy <= (r + 14) * (r + 14)) return b;
        }
        return Btn.None;
    }

    private void PressBtn(Btn b)
    {
        switch (b)
        {
            case Btn.Jump: jumpBuffer = 0.15f; break;
            case Btn.Attack: TryAttack(); break;
            case Btn.Dash: TryDash(); break;
            case Btn.Down: TryDrop(); break;
            case Btn.Pause:
                if (state == State.Playing) state = State.Paused;
                break;
        }
        RefreshMoveBtns();
    }

    private void RefreshMoveBtns()
    {
        btnLeft = touchMap.ContainsValue(Btn.Left);
        btnRight = touchMap.ContainsValue(Btn.Right);
    }

    private void TapScreen(float x, float y)
    {
        switch (state)
        {
            case State.Title:
                if (Math.Abs(x - (ViewW - 150)) < 210 && Math.Abs(y - 86) < 52)
                    SetSoundOn(!soundOn);
                else if (Math.Abs(x - (ViewW / 2 - 90)) < 210 && Math.Abs(y - 512) < 52)
                {
                    introPage = 0;
                    state = State.Intro;
                }
                else if (Math.Abs(x - (ViewW / 2 - 90)) < 210 && Math.Abs(y - 420) < 52)
                {
                    if (!hasSave) { introPage = 0; state = State.Intro; }
                    else StartPlaying();
                }
                break;
            case State.Intro:
                introPage++;
                if (introPage >= IntroPages.Length) StartPlaying();
                break;
            case State.Ability:
                state = State.Playing;
                PlaySfx("sfx-ui", 0.6f);
                break;
            case State.Paused:
                if (Math.Abs(x - ViewW / 2) < 210)
                {
                    if (Math.Abs(y - 330) < 44) { state = State.Playing; PlaySfx("sfx-ui", 0.6f); }
                    else if (Math.Abs(y - 416) < 44)
                    {
                        hp = 5;
                        EnterRoom(benchRoom, benchSpawnX, benchSpawnY);
                        state = State.Playing;
                    }
                    else if (Math.Abs(y - 502) < 44) SetSoundOn(!soundOn);
                    else if (Math.Abs(y - 588) < 44) state = State.Title;
                }
                break;
            case State.Victory:
                state = State.Title;
                break;
        }
    }

    private void StartPlaying()
    {
        PlaySfx("sfx-ui", 0.7f);
        hp = 5;
        EnterRoom(benchRoom, benchSpawnX, benchSpawnY);
        state = State.Playing;
        Save();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return true;
        var action = e.ActionMasked;
        int index = e.ActionIndex;
        if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
        {
            int id = e.GetPointerId(index);
            float x = ToVirtualX(e.GetX(index)), y = ToVirtualY(e.GetY(index));
            if (state == State.Playing)
            {
                var b = ButtonAt(x, y);
                touchMap[id] = b;
                PressBtn(b);
            }
            else TapScreen(x, y);
        }
        else if (action == MotionEventActions.Move)
        {
            for (int i = 0; i < e.PointerCount; i++)
            {
                int id = e.GetPointerId(i);
                if (!touchMap.TryGetValue(id, out var old)) continue;
                var now = ButtonAt(ToVirtualX(e.GetX(i)), ToVirtualY(e.GetY(i)));
                if (now != old)
                {
                    touchMap[id] = now;
                    if (now == Btn.Left || now == Btn.Right) RefreshMoveBtns();
                    else PressBtn(now);
                }
            }
        }
        else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp
                 || action == MotionEventActions.Cancel)
        {
            if (action == MotionEventActions.Cancel) touchMap.Clear();
            else
            {
                int pid = e.GetPointerId(index);
                // pulo variavel no touch: soltar PULAR corta a subida
                if (touchMap.TryGetValue(pid, out var released) && released == Btn.Jump
                    && vy < -340 && !InWater() && doubleAnim <= 0)
                    vy = -340;
                touchMap.Remove(pid);
            }
            RefreshMoveBtns();
        }
        return true;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.DpadLeft || keyCode == Keycode.A) keyLeft = true;
        else if (keyCode == Keycode.DpadRight || keyCode == Keycode.D) keyRight = true;
        else if (keyCode == Keycode.DpadDown || keyCode == Keycode.S) TryDrop();
        else if (e == null || e.RepeatCount == 0)
        {
            if (keyCode == Keycode.DpadUp || keyCode == Keycode.W
                || keyCode == Keycode.Space || keyCode == Keycode.ButtonA)
            {
                keyJump = true;
                if (state == State.Playing) jumpBuffer = 0.15f;
                else TapScreen(ViewW / 2 - 90, 420);
            }
            else if (keyCode == Keycode.J || keyCode == Keycode.X || keyCode == Keycode.ButtonX)
            {
                if (state == State.Playing) TryAttack();
                else TapScreen(ViewW / 2 - 90, 420);
            }
            else if (keyCode == Keycode.K || keyCode == Keycode.ShiftLeft || keyCode == Keycode.ButtonB)
                TryDash();
            else if (keyCode == Keycode.P || keyCode == Keycode.Escape)
            {
                if (state == State.Playing) state = State.Paused;
                else if (state == State.Paused) state = State.Playing;
            }
            else if (keyCode == Keycode.Enter)
                TapScreen(ViewW / 2 - 90, 420);
        }
        return true;
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.DpadLeft || keyCode == Keycode.A) keyLeft = false;
        if (keyCode == Keycode.DpadRight || keyCode == Keycode.D) keyRight = false;
        if (keyCode == Keycode.Space || keyCode == Keycode.W || keyCode == Keycode.DpadUp
            || keyCode == Keycode.ButtonA)
        {
            keyJump = false;
            if (vy < -340 && !InWater() && doubleAnim <= 0)
                vy = -340; // pulo variavel
        }
        return true;
    }
}

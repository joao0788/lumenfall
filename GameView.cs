using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;

namespace Lumenfall;

/// <summary>
/// Motor 2D proprio do LUMENFALL em C#, sem game engine.
/// Renderizacao em Canvas, fisica AABB, sprites recortados de folhas,
/// parallax, particulas, inimigos, checkpoints e controles touch/teclado.
/// </summary>
/**
 * Motor 2D proprio do LUMENFALL, sem game engine.
 * Renderizacao em Canvas, fisica AABB, sprites recortados de folhas,
 * parallax, particulas, inimigos, checkpoints e controles touch/teclado.
 */
public class GameView : SurfaceView, ISurfaceHolderCallback {
    private const float VW = 1280f;
    private const float VH = 720f;
    private const float AREA_W = 3400f;
    private const float WORLD_W = AREA_W * 4f;
    private const float GRAVITY = 2400f;

    private static readonly string[] AREA_NAMES = {
            "BOSQUE DE VIDRO", "CAVERNA DE AMBAR", "CANAIS AFOGADOS", "FORJA DE CINZAS"
    };
    private static readonly string[] AREA_SUBS = {
            "onde a luz aprende a cair", "o coracao quente da montanha",
            "a cidade que o rio guardou", "onde os fragmentos despertam"
    };
    private static readonly int[] AREA_ACCENT = {
            Color.Rgb(64, 224, 196), Color.Rgb(255, 166, 66),
            Color.Rgb(92, 184, 255), Color.Rgb(255, 92, 66)
    };

    private readonly Context context;
    private readonly Paint paint = new Paint(PaintFlags.AntiAlias);
    private readonly Paint bitmapPaint = new Paint(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private readonly Paint textPaint = new Paint(PaintFlags.AntiAlias);
    private readonly Random random = new Random(19092026);

    private Bitmap? naraSheet;
    private Bitmap? enemySheet;
    private Bitmap? tileSheet;
    private readonly Bitmap?[] backgrounds = new Bitmap[4];

    private Thread? thread;
    private volatile bool running;
    private volatile bool pausedByLifecycle;

    private enum State { Title, Playing, Paused, Victory }
    private State state = State.Title;

    private float scale = 1f;
    private float offsetX;
    private float offsetY;

    // Jogadora
    private float px = 240f, py = 470f;
    private float vx, vy;
    private readonly float pw = 54f, ph = 92f;
    private int facing = 1;
    private bool onGround;
    private int jumpsUsed;
    private float coyoteTimer;
    private float jumpBufferTimer;
    private float attackTimer;
    private float attackCooldown;
    private int swingId;
    private float dashTimer;
    private float dashCooldown;
    private float invulnTimer;
    private float hurtTimer;
    private int health = 5;
    private readonly int maxHealth = 5;
    private float animTime;
    private float checkpointX = 240f;
    private int checkpointArea;

    private float cameraX;
    private int currentArea;
    private float areaBannerTimer;
    private float messageTimer;
    private string message = "";
    private float gateOpenAmount;
    private float elapsed;

    private readonly bool[] fragments = new bool[4];
    private readonly List<Platform> platforms = new List<Platform>();
    private readonly List<Enemy> enemies = new List<Enemy>();
    private readonly List<Particle> particles = new List<Particle>();

    private readonly Dictionary<int, string> touchButtons = new Dictionary<int, string>();
    private bool keyLeft, keyRight;

    private readonly RectF btnLeft = new RectF(34, 548, 132, 646);
    private readonly RectF btnRight = new RectF(150, 548, 248, 646);
    private readonly RectF btnJump = new RectF(1146, 548, 1244, 646);
    private readonly RectF btnAttack = new RectF(1032, 548, 1130, 646);
    private readonly RectF btnDash = new RectF(1146, 434, 1244, 532);
    private readonly RectF btnPause = new RectF(1204, 22, 1256, 74);
    private readonly RectF btnContinue = new RectF(440, 500, 840, 566);
    private readonly RectF btnNewGame = new RectF(440, 584, 840, 650);
    private readonly RectF btnResume = new RectF(440, 330, 840, 400);
    private readonly RectF btnRestart = new RectF(440, 424, 840, 494);

    private sealed class Platform {
        public readonly RectF Rect;
        public readonly int Area;
        public readonly bool Floating;
        public Platform(float x, float y, float w, float h, int area, bool floating) {
            Rect = new RectF(x, y, x + w, y + h);
            Area = area;
            Floating = floating;
        }
    }

    private sealed class Enemy {
        public float x, y, vx, vy;
        public readonly float w, h;
        public readonly int area, type;
        public readonly float homeX, range;
        public readonly bool flying;
        public int hp;
        public bool alive = true;
        public float flashTimer;
        public float phase;
        public int lastHitSwing = -1;
        public Enemy(float x, float y, int area, int type, bool flying) {
            this.x = x; this.y = y; this.area = area; this.type = type; this.flying = flying;
            this.homeX = x;
            this.range = flying ? 260f : 210f;
            this.w = flying ? 92f : 104f;
            this.h = flying ? 76f : 82f;
            this.hp = (area >= 2 && type == 0) ? 3 : 2;
            this.vx = (type == 0 ? 72f : -96f) * (1f + area * 0.12f);
            this.phase = x * 0.013f;
        }
        public RectF Bounds() { return new RectF(x, y, x + w, y + h); }
    }

    private sealed class Particle {
        public float x, y, vx, vy, life, maxLife, size;
        public int color;
        public bool gravity;
        public Particle(float x, float y, float vx, float vy, float life, float size, int color, bool gravity) {
            this.x = x; this.y = y; this.vx = vx; this.vy = vy;
            this.life = life; this.maxLife = life; this.size = size;
            this.color = color; this.gravity = gravity;
        }
    }

    public GameView(Context context) : base(context)
    {
        this.context = context;
        Holder?.AddCallback(this);
        Focusable = true;
        FocusableInTouchMode = true;
        LoadAssets();
        BuildWorld();
        LoadProgress();
        ResetPlayerToCheckpoint(false);
    }

    private Bitmap? LoadBitmap(string name)
    {
        try
        {
            using var stream = context.Assets?.Open(name);
            return stream == null ? null : BitmapFactory.DecodeStream(stream);
        }
        catch
        {
            return null;
        }
    }

    private void LoadAssets() {
        naraSheet = LoadBitmap("nara.png");
        enemySheet = LoadBitmap("inimigos.png");
        tileSheet = LoadBitmap("tiles.png");
        backgrounds[0] = LoadBitmap("bg-bosque-de-vidro.jpg");
        backgrounds[1] = LoadBitmap("bg-caverna-de-ambar.jpg");
        backgrounds[2] = LoadBitmap("bg-canais-afogados.jpg");
        backgrounds[3] = LoadBitmap("bg-forja-de-cinzas.jpg");
    }

    private void BuildWorld() {
        platforms.Clear();
        enemies.Clear();
        for (int area = 0; area < 4; area++) {
            float o = area * AREA_W;
            // Chao principal com abismos pulaveis.
            AddPlatform(o, 612, 1480, 108, area, false);
            AddPlatform(o + 1600, 612, 1040, 108, area, false);
            AddPlatform(o + 2760, 612, 640, 108, area, false);
            // Rota baixa e rota alta de exploracao.
            AddPlatform(o + 520, 486, 250, 42, area, true);
            AddPlatform(o + 900, 382, 240, 42, area, true);
            AddPlatform(o + 1260, 486, 230, 42, area, true);
            AddPlatform(o + 1660, 470, 250, 42, area, true);
            AddPlatform(o + 2050, 356, 250, 42, area, true);
            AddPlatform(o + 2420, 470, 230, 42, area, true);
            AddPlatform(o + 2780, 350, 300, 42, area, true);
            AddPlatform(o + 3060, 478, 240, 42, area, true);
            if (area == 1) {
                AddPlatform(o + 700, 250, 220, 38, area, true);
                AddPlatform(o + 2250, 230, 220, 38, area, true);
            }
            if (area == 2) {
                AddPlatform(o + 640, 260, 230, 38, area, true);
                AddPlatform(o + 2180, 238, 230, 38, area, true);
            }
            if (area == 3) {
                AddPlatform(o + 760, 244, 220, 38, area, true);
                AddPlatform(o + 2220, 226, 220, 38, area, true);
            }

            enemies.Add(new Enemy(o + 980, 530, area, 0, false));
            enemies.Add(new Enemy(o + 1780, 300, area, 1, true));
            enemies.Add(new Enemy(o + 2280, 530, area, 0, false));
            enemies.Add(new Enemy(o + 2920, 250, area, 1, true));
        }
    }

    private void AddPlatform(float x, float y, float w, float h, int area, bool floating) {
        platforms.Add(new Platform(x, y, w, h, area, floating));
    }

    private ISharedPreferences Prefs() {
        return context.GetSharedPreferences("lumenfall", FileCreationMode.Private)!;
    }

    private bool HasSave() {
        return Prefs().Contains("checkpointX");
    }

    private void LoadProgress() {
        ISharedPreferences p = Prefs();
        checkpointX = p.GetFloat("checkpointX", 240f);
        checkpointArea = p.GetInt("checkpointArea", 0);
        int mask = p.GetInt("fragments", 0);
        for (int i = 0; i < 4; i++) fragments[i] = (mask & (1 << i)) != 0;
    }

    private void SaveProgress() {
        int mask = 0;
        for (int i = 0; i < 4; i++) if (fragments[i]) mask |= (1 << i);
        Prefs().Edit()!
                .PutFloat("checkpointX", checkpointX)
                .PutInt("checkpointArea", checkpointArea)
                .PutInt("fragments", mask)
                .Apply();
    }

    private void NewGame() {
        for (int i = 0; i < 4; i++) fragments[i] = false;
        checkpointX = 240f;
        checkpointArea = 0;
        gateOpenAmount = 0f;
        elapsed = 0f;
        BuildWorld();
        SaveProgress();
        ResetPlayerToCheckpoint(true);
        state = State.Playing;
        ShowAreaBanner(0);
        ShowMessage("Encontre os 4 fragmentos de luz");
    }

    private void ContinueGame() {
        LoadProgress();
        BuildWorld();
        gateOpenAmount = FragmentCount() == 4 ? 1f : 0f;
        ResetPlayerToCheckpoint(true);
        state = State.Playing;
        ShowAreaBanner(currentArea);
    }

    private void ResetPlayerToCheckpoint(bool fullHealth) {
        px = checkpointX;
        py = 470f;
        vx = 0f; vy = 0f;
        facing = 1;
        if (fullHealth) health = maxHealth;
        invulnTimer = 0.6f;
        attackTimer = 0f;
        dashTimer = 0f;
        currentArea = AreaAt(px + pw / 2f);
        cameraX = Clamp(px + pw / 2f - VW / 2f, 0f, WORLD_W - VW);
    }

    private int AreaAt(float x) {
        int a = (int) (x / AREA_W);
        return Math.Max(0, Math.Min(3, a));
    }

    private int FragmentCount() {
        int n = 0;
        foreach (bool f in fragments) if (f) n++;
        return n;
    }

    private void ShowAreaBanner(int area) {
        currentArea = area;
        areaBannerTimer = 3.2f;
    }

    private void ShowMessage(string text) {
        message = text;
        messageTimer = 3.4f;
    }

    public void SurfaceCreated(ISurfaceHolder holder) {
        running = true;
        thread = new Thread(Run) { Name = "lumenfall-loop" };
        thread.Start();
    }

    public void SurfaceChanged(ISurfaceHolder holder, [GeneratedEnum] Format format, int width, int height) {
        scale = Math.Min(width / VW, height / VH);
        offsetX = (width - VW * scale) / 2f;
        offsetY = (height - VH * scale) / 2f;
    }

    public void SurfaceDestroyed(ISurfaceHolder holder) {
        running = false;
        if (thread != null) {
            try { thread.Join(500); } catch (ThreadInterruptedException) { }
            thread = null;
        }
    }

    public void ResumeGame() {
        pausedByLifecycle = false;
    }

    public void PauseGame() {
        pausedByLifecycle = true;
        touchButtons.Clear();
        keyLeft = keyRight = false;
        if (state == State.Playing) state = State.Paused;
    }

    private void Run() {
        long last = Stopwatch.GetTimestamp();
        while (running) {
            long now = Stopwatch.GetTimestamp();
            float dt = Math.Min(0.033f, (now - last) / (float)Stopwatch.Frequency);
            last = now;
            if (!pausedByLifecycle) Update(dt);
            Canvas? canvas = null;
            try {
                canvas = Holder?.LockCanvas();
                if (canvas != null) DrawGame(canvas);
            } finally {
                if (canvas != null) Holder?.UnlockCanvasAndPost(canvas);
            }
            try { Thread.Sleep(8); } catch (ThreadInterruptedException) { }
        }
    }

    private bool ButtonHeld(string name) {
        if (name == "left" && keyLeft) return true;
        if (name == "right" && keyRight) return true;
        return touchButtons.ContainsValue(name);
    }

    private void Update(float dt) {
        animTime += dt;
        if (areaBannerTimer > 0f) areaBannerTimer -= dt;
        if (messageTimer > 0f) messageTimer -= dt;
        UpdateParticles(dt);
        SpawnAmbient(dt);
        if (state != State.Playing) return;

        elapsed += dt;
        if (attackCooldown > 0f) attackCooldown -= dt;
        if (dashCooldown > 0f) dashCooldown -= dt;
        if (invulnTimer > 0f) invulnTimer -= dt;
        if (hurtTimer > 0f) hurtTimer -= dt;
        if (attackTimer > 0f) attackTimer -= dt;
        if (coyoteTimer > 0f) coyoteTimer -= dt;
        if (jumpBufferTimer > 0f) jumpBufferTimer -= dt;

        bool left = ButtonHeld("left");
        bool right = ButtonHeld("right");
        float accel = onGround ? 3000f : 2100f;
        float maxSpeed = 372f;
        if (dashTimer > 0f) {
            dashTimer -= dt;
            vx = facing * 850f;
            vy = Math.Min(vy, 30f);
            SpawnTrail();
        } else {
            if (left && !right) {
                vx = Math.Max(-maxSpeed, vx - accel * dt);
                facing = -1;
            } else if (right && !left) {
                vx = Math.Min(maxSpeed, vx + accel * dt);
                facing = 1;
            } else {
                float friction = onGround ? 2600f : 260f;
                if (vx > 0f) vx = Math.Max(0f, vx - friction * dt);
                else vx = Math.Min(0f, vx + friction * dt);
            }
            vy += GRAVITY * dt;
            if (vy > 1180f) vy = 1180f;
        }

        if (jumpBufferTimer > 0f) {
            if (onGround || coyoteTimer > 0f) {
                DoJump(false);
            } else if (jumpsUsed < 2) {
                DoJump(true);
            }
        }

        bool wasGround = onGround;
        MoveAndCollide(dt);
        if (onGround) {
            jumpsUsed = 0;
            coyoteTimer = 0.12f;
            if (!wasGround && vy >= 0f) Burst(px + pw / 2f, py + ph, 8, AREA_ACCENT[currentArea], 120f);
        }

        px = Clamp(px, 20f, WORLD_W - pw - 20f);
        if (py > 920f) {
            health--;
            Burst(px + pw / 2f, 700f, 18, Color.White, 220f);
            if (health <= 0) {
                health = maxHealth;
                ShowMessage("A mariposa te trouxe de volta");
            } else {
                ShowMessage("Cuidado com os abismos");
            }
            ResetPlayerToCheckpoint(false);
            return;
        }

        int area = AreaAt(px + pw / 2f);
        if (area != currentArea) ShowAreaBanner(area);

        float targetCamera = Clamp(px + pw / 2f - VW * 0.46f, 0f, WORLD_W - VW);
        cameraX += (targetCamera - cameraX) * Math.Min(1f, dt * 7f);

        UpdateEnemies(dt);
        UpdatePickupsAndGate(dt);
    }

    private void DoJump(bool doubleJump) {
        vy = doubleJump ? -880f : -1010f;
        onGround = false;
        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        jumpsUsed = doubleJump ? 2 : 1;
        Burst(px + pw / 2f, py + ph, doubleJump ? 16 : 8,
                doubleJump ? Color.Rgb(255, 214, 92) : Color.White, doubleJump ? 190f : 120f);
    }

    private void PressJump() {
        if (state == State.Playing) jumpBufferTimer = 0.14f;
    }

    private void PressAttack() {
        if (state != State.Playing || attackCooldown > 0f) return;
        attackTimer = 0.30f;
        attackCooldown = 0.38f;
        swingId++;
    }

    private void PressDash() {
        if (state != State.Playing || dashCooldown > 0f) return;
        dashTimer = 0.18f;
        dashCooldown = 0.72f;
        vy = Math.Min(vy, 0f);
        Burst(px + pw / 2f, py + ph / 2f, 14, Color.Rgb(255, 214, 92), 180f);
    }

    private RectF PlayerRect() {
        return new RectF(px, py, px + pw, py + ph);
    }

    private void MoveAndCollide(float dt) {
        // Eixo X
        px += vx * dt;
        RectF pr = PlayerRect();
        foreach (Platform p in platforms) {
            if (RectF.Intersects(pr, p.Rect)) {
                if (vx > 0f) px = p.Rect.Left - pw;
                else if (vx < 0f) px = p.Rect.Right;
                vx = 0f;
                pr = PlayerRect();
            }
        }
        // Portao final fechado funciona como parede.
        float gateX = WORLD_W - 430f;
        if (FragmentCount() < 4 && px + pw > gateX && px < gateX + 70f && py + ph > 392f) {
            px = gateX - pw;
            if (messageTimer <= 0f) ShowMessage("O portao pede os 4 fragmentos de luz");
        }

        // Eixo Y
        py += vy * dt;
        onGround = false;
        pr = PlayerRect();
        foreach (Platform p in platforms) {
            if (RectF.Intersects(pr, p.Rect)) {
                if (vy > 0f) {
                    py = p.Rect.Top - ph;
                    vy = 0f;
                    onGround = true;
                } else if (vy < 0f) {
                    py = p.Rect.Bottom;
                    vy = 0f;
                }
                pr = PlayerRect();
            }
        }
    }

    private void UpdateEnemies(float dt) {
        RectF pr = PlayerRect();
        RectF? attackRect = null;
        if (attackTimer > 0.08f) {
            float ax = facing > 0 ? px + pw - 8f : px - 92f;
            attackRect = new RectF(ax, py + 8f, ax + 100f, py + ph - 4f);
        }
        foreach (Enemy e in enemies) {
            if (!e.alive) continue;
            if (Math.Abs(e.x - px) > 1500f) continue;
            if (e.flashTimer > 0f) e.flashTimer -= dt;
            e.phase += dt * 4f;
            e.x += e.vx * dt;
            if (e.x < e.homeX - e.range) { e.x = e.homeX - e.range; e.vx = Math.Abs(e.vx); }
            if (e.x > e.homeX + e.range) { e.x = e.homeX + e.range; e.vx = -Math.Abs(e.vx); }
            if (e.flying) {
                float baseY = e.area * 0f + (e.homeX % 2f == 0f ? 300f : 250f);
                e.y += ((baseY + (float) Math.Sin(e.phase) * 34f) - e.y) * Math.Min(1f, dt * 3f);
                if (Math.Abs((e.x + e.w / 2f) - (px + pw / 2f)) < 330f) {
                    e.vx += Math.Sign((px + pw / 2f) - (e.x + e.w / 2f)) * 260f * dt;
                    e.vx = Clamp(e.vx, -175f, 175f);
                }
            }

            RectF er = e.Bounds();
            if (attackRect != null && RectF.Intersects(attackRect, er) && e.lastHitSwing != swingId) {
                e.lastHitSwing = swingId;
                e.hp--;
                e.flashTimer = 0.16f;
                e.x += facing * 34f;
                Burst(e.x + e.w / 2f, e.y + e.h / 2f, 16, AREA_ACCENT[e.area], 240f);
                if (e.hp <= 0) {
                    e.alive = false;
                    Burst(e.x + e.w / 2f, e.y + e.h / 2f, 34, Color.Rgb(255, 214, 92), 320f);
                    ShowMessage("Inimigo derrotado");
                }
                continue;
            }
            if (RectF.Intersects(pr, er) && invulnTimer <= 0f && dashTimer <= 0f) {
                health--;
                invulnTimer = 1.1f;
                hurtTimer = 0.35f;
                vx = (px + pw / 2f < e.x + e.w / 2f ? -1f : 1f) * 330f;
                vy = -430f;
                Burst(px + pw / 2f, py + ph / 2f, 18, Color.Rgb(255, 96, 96), 260f);
                if (health <= 0) {
                    health = maxHealth;
                    ShowMessage("A mariposa te trouxe de volta");
                    ResetPlayerToCheckpoint(false);
                    return;
                }
            }
        }
    }

    private float FragmentX(int area) { return area * AREA_W + 2930f; }
    private float FragmentY(int area) { return 238f + (float) Math.Sin(animTime * 2.4f + area) * 10f; }
    private float BenchX(int area) { return area * AREA_W + 330f; }

    private void UpdatePickupsAndGate(float dt) {
        float cx = px + pw / 2f;
        float cy = py + ph / 2f;
        for (int area = 0; area < 4; area++) {
            if (!fragments[area]) {
                float dx = cx - FragmentX(area);
                float dy = cy - FragmentY(area);
                if (dx * dx + dy * dy < 92f * 92f) {
                    fragments[area] = true;
                    SaveProgress();
                    Burst(FragmentX(area), FragmentY(area), 42, Color.Rgb(255, 214, 92), 360f);
                    ShowMessage("Fragmento de luz " + FragmentCount() + " de 4");
                }
            }
            if (Math.Abs(cx - BenchX(area)) < 92f && py + ph > 540f) {
                if (checkpointArea != area || Math.Abs(checkpointX - BenchX(area)) > 4f || health < maxHealth) {
                    checkpointArea = area;
                    checkpointX = BenchX(area) - pw / 2f;
                    health = maxHealth;
                    SaveProgress();
                    ShowMessage("Checkpoint salvo — vida restaurada");
                    Burst(BenchX(area), 548f, 20, AREA_ACCENT[area], 180f);
                }
            }
        }
        if (FragmentCount() == 4 && gateOpenAmount < 1f) {
            gateOpenAmount = Math.Min(1f, gateOpenAmount + dt * 0.55f);
            if (gateOpenAmount >= 1f) ShowMessage("O portao final esta aberto");
        }
        if (FragmentCount() == 4 && px > WORLD_W - 300f) {
            state = State.Victory;
            Burst(px, py, 70, Color.Rgb(255, 214, 92), 420f);
        }
    }

    private void SpawnAmbient(float dt) {
        if (random.NextSingle() < dt * 18f) {
            float x = cameraX + random.NextSingle() * VW;
            float y = random.NextSingle() * VH;
            int color = state == State.Title ? Color.Rgb(255, 214, 92) : AREA_ACCENT[currentArea];
            particles.Add(new Particle(x, y, -18f + random.NextSingle() * 36f,
                    -12f - random.NextSingle() * 28f, 2.4f + random.NextSingle() * 2f,
                    1.6f + random.NextSingle() * 2.6f, color, false));
        }
    }

    private void SpawnTrail() {
        particles.Add(new Particle(px + pw / 2f - facing * 24f, py + ph * (0.35f + random.NextSingle() * 0.4f),
                -facing * 130f, (random.NextSingle() - 0.5f) * 60f,
                0.34f, 5f + random.NextSingle() * 6f, Color.Rgb(255, 214, 92), false));
    }

    private void Burst(float x, float y, int count, int color, float speed) {
        for (int i = 0; i < count; i++) {
            double a = random.NextDouble() * Math.PI * 2.0;
            float s = speed * (0.25f + random.NextSingle() * 0.85f);
            particles.Add(new Particle(x, y, (float) Math.Cos(a) * s, (float) Math.Sin(a) * s - 70f,
                    0.45f + random.NextSingle() * 0.65f, 2.5f + random.NextSingle() * 5f, color, true));
        }
    }

    private void UpdateParticles(float dt) {
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            Particle p = particles[i];
            p.life -= dt;
            if (p.life <= 0f) { particles.RemoveAt(i); continue; }
            if (p.gravity) p.vy += 760f * dt;
            p.x += p.vx * dt;
            p.y += p.vy * dt;
        }
    }

    private float Clamp(float v, float min, float max) {
        return Math.Max(min, Math.Min(max, v));
    }

    // ---------------- Desenho ----------------

    private void DrawGame(Canvas canvas) {
        canvas.DrawColor(Color.Rgb(5, 10, 18));
        canvas.Save();
        canvas.Translate(offsetX, offsetY);
        canvas.Scale(scale, scale);
        canvas.ClipRect(0, 0, VW, VH);

        if (state == State.Title) {
            DrawBackground(canvas, 0, 0f, 255);
            DrawMidLayer(canvas, 0, 0f);
            DrawTitle(canvas);
        } else {
            DrawWorld(canvas);
            DrawHud(canvas);
            if (state == State.Playing) DrawControls(canvas);
            if (state == State.Paused) DrawPause(canvas);
            if (state == State.Victory) DrawVictory(canvas);
        }
        DrawParticles(canvas, state == State.Title ? 0f : cameraX);
        canvas.Restore();
    }

    private void DrawWorld(Canvas canvas) {
        float boundary = (currentArea + 1) * AREA_W;
        float leftBoundary = currentArea * AREA_W;
        DrawBackground(canvas, currentArea, cameraX, 255);
        if (currentArea < 3 && px > boundary - 620f) {
            int alpha = (int) (255f * Clamp((px - (boundary - 620f)) / 620f, 0f, 1f));
            DrawBackground(canvas, currentArea + 1, cameraX, alpha);
        }
        if (currentArea > 0 && px < leftBoundary + 620f) {
            int alpha = (int) (255f * Clamp(((leftBoundary + 620f) - px) / 620f, 0f, 1f));
            DrawBackground(canvas, currentArea - 1, cameraX, alpha);
        }
        DrawMidLayer(canvas, currentArea, cameraX);
        DrawFog(canvas);

        canvas.Save();
        canvas.Translate(-cameraX, 0f);
        DrawProps(canvas);
        DrawPlatforms(canvas);
        DrawGate(canvas);
        DrawEnemies(canvas);
        DrawPlayer(canvas);
        canvas.Restore();
    }

    private void DrawBackground(Canvas canvas, int area, float cam, int alpha) {
        Bitmap? bg = backgrounds[area];
        if (bg == null) {
            paint.Color = Color.Rgb(10, 30, 42);
            canvas.DrawRect(0, 0, VW, VH, paint);
            return;
        }
        float drawH = VH;
        float drawW = drawH * bg.Width / (float) bg.Height;
        float offset = -((cam * 0.16f) % (drawW * 2f));
        bitmapPaint.Alpha = alpha;
        int index = 0;
        for (float x = offset - drawW; x < VW + drawW; x += drawW, index++) {
            Rect src = new Rect(0, 0, bg.Width, bg.Height);
            RectF dst = new RectF(x, 0, x + drawW, drawH);
            if ((index & 1) == 1) {
                canvas.Save();
                canvas.Scale(-1f, 1f, x + drawW / 2f, 0f);
                canvas.DrawBitmap(bg, src, dst, bitmapPaint);
                canvas.Restore();
            } else {
                canvas.DrawBitmap(bg, src, dst, bitmapPaint);
            }
        }
        bitmapPaint.Alpha = 255;
        paint.Color = Color.Argb(52, 2, 8, 16);
        canvas.DrawRect(0, 0, VW, VH, paint);
    }

    private void DrawMidLayer(Canvas canvas, int area, float cam) {
        int accent = AREA_ACCENT[area];
        paint.Color = Color.Argb(92, Color.GetRedComponent(accent) / 3, Color.GetGreenComponent(accent) / 3, Color.GetBlueComponent(accent) / 3);
        float spacing = 430f;
        float start = -((cam * 0.42f) % spacing) - spacing;
        for (float x = start; x < VW + spacing; x += spacing) {
            if (area == 0) {
                // Arcos e raizes.
                paint.StrokeWidth = 26f;
                paint.SetStyle(Paint.Style.Stroke);
                canvas.DrawArc(new RectF(x, 250, x + 330, 760), 180, 180, false, paint);
                canvas.DrawLine(x + 42, 720, x + 118, 430, paint);
                canvas.DrawLine(x + 292, 720, x + 220, 455, paint);
                paint.SetStyle(Paint.Style.Fill);
            } else if (area == 1) {
                // Colunas e estalactites.
                canvas.DrawRect(x + 40, 120, x + 104, 720, paint);
                canvas.DrawRect(x + 270, 60, x + 326, 720, paint);
                for (int i = 0; i < 5; i++) {
                    float tx = x + 20 + i * 82;
                    Path path = new Path();
                    path.MoveTo(tx, 0); path.LineTo(tx + 46, 0); path.LineTo(tx + 22, 118 + (i % 3) * 42); path.Close();
                    canvas.DrawPath(path, paint);
                }
            } else if (area == 2) {
                // Arcos de canal e pontes.
                paint.StrokeWidth = 30f;
                paint.SetStyle(Paint.Style.Stroke);
                canvas.DrawArc(new RectF(x, 300, x + 360, 760), 180, 180, false, paint);
                canvas.DrawLine(x - 30, 520, x + 430, 520, paint);
                paint.SetStyle(Paint.Style.Fill);
                canvas.DrawRect(x + 28, 500, x + 66, 720, paint);
                canvas.DrawRect(x + 300, 500, x + 338, 720, paint);
            } else {
                // Correntes, tubos e engrenagens.
                paint.StrokeWidth = 13f;
                paint.SetStyle(Paint.Style.Stroke);
                canvas.DrawLine(x + 70, 0, x + 70, 470, paint);
                canvas.DrawLine(x + 330, 0, x + 330, 390, paint);
                canvas.DrawCircle(x + 205, 210, 86, paint);
                canvas.DrawCircle(x + 205, 210, 34, paint);
                paint.SetStyle(Paint.Style.Fill);
                canvas.DrawRect(x - 30, 88, x + 450, 122, paint);
            }
        }
        paint.SetStyle(Paint.Style.Fill);
    }

    private void DrawFog(Canvas canvas) {
        for (int i = 0; i < 4; i++) {
            float y = 470f + i * 58f + (float) Math.Sin(animTime * 0.35f + i) * 10f;
            paint.Color = Color.Argb(24 + i * 7, 210, 240, 255);
            float shift = -((cameraX * (0.22f + i * 0.05f) + animTime * (8f + i * 4f)) % 520f);
            for (float x = shift - 520f; x < VW + 520f; x += 520f) {
                canvas.DrawOval(new RectF(x, y, x + 620f, y + 74f), paint);
            }
        }
    }

    private Rect SheetCell(Bitmap? sheet, int cols, int rows, int col, int row) {
        int cw = sheet.Width / cols;
        int ch = sheet.Height / rows;
        return new Rect(col * cw, row * ch, (col + 1) * cw, (row + 1) * ch);
    }

    private void DrawSheetSprite(Canvas canvas, Bitmap? sheet, int cols, int rows,
                                 int col, int row, RectF dst, bool flip) {
        if (sheet == null) return;
        Rect src = SheetCell(sheet, cols, rows, col, row);
        if (flip) {
            canvas.Save();
            canvas.Scale(-1f, 1f, dst.CenterX(), dst.CenterY());
            canvas.DrawBitmap(sheet, src, dst, bitmapPaint);
            canvas.Restore();
        } else {
            canvas.DrawBitmap(sheet, src, dst, bitmapPaint);
        }
    }

    private void DrawPlatforms(Canvas canvas) {
        foreach (Platform p in platforms) {
            if (p.Rect.Right < cameraX - 80f || p.Rect.Left > cameraX + VW + 80f) continue;
            if (tileSheet == null) {
                paint.Color = Color.Rgb(42, 70, 78);
                canvas.DrawRect(p.Rect, paint);
                continue;
            }
            float tile = 94f;
            if (p.Floating) {
                // Plataforma flutuante esticada com leve repeticao central.
                Rect src = SheetCell(tileSheet, 8, 4, 6, p.Area);
                float h = Math.Max(64f, p.Rect.Height() + 34f);
                canvas.DrawBitmap(tileSheet, src,
                        new RectF(p.Rect.Left - 8f, p.Rect.Top - 10f, p.Rect.Right + 8f, p.Rect.Top - 10f + h),
                        bitmapPaint);
            } else {
                for (float y = p.Rect.Top; y < p.Rect.Bottom; y += tile) {
                    bool topRow = y == p.Rect.Top;
                    for (float x = p.Rect.Left; x < p.Rect.Right; x += tile) {
                        int col = 4;
                        if (topRow) {
                            if (x == p.Rect.Left) col = 0;
                            else if (x + tile >= p.Rect.Right - 2f) col = 2;
                            else col = 1;
                        }
                        Rect src = SheetCell(tileSheet, 8, 4, col, p.Area);
                        float overlap = 2f;
                        canvas.DrawBitmap(tileSheet, src,
                                new RectF(x - overlap, y - (topRow ? 12f : 0f),
                                        Math.Min(p.Rect.Right, x + tile) + overlap, y + tile + overlap),
                                bitmapPaint);
                    }
                }
            }
            // Brilho fino na superficie para leitura de gameplay.
            paint.Color = Color.Argb(72, 255, 255, 255);
            canvas.DrawRect(p.Rect.Left, p.Rect.Top, p.Rect.Right, p.Rect.Top + 3f, paint);
        }
    }

    private void DrawProps(Canvas canvas) {
        for (int area = 0; area < 4; area++) {
            float o = area * AREA_W;
            if (o + AREA_W < cameraX - 100f || o > cameraX + VW + 100f) continue;
            // Banco checkpoint.
            DrawSheetSprite(canvas, enemySheet, 6, 4, 4, area,
                    new RectF(BenchX(area) - 92f, 486f, BenchX(area) + 92f, 626f), false);
            if (checkpointArea == area) {
                paint.Color = Color.Argb(90, 255, 214, 92);
                canvas.DrawCircle(BenchX(area), 500f + (float) Math.Sin(animTime * 3f) * 6f, 18f, paint);
            }
            // Decoracao da area.
            DrawSheetSprite(canvas, enemySheet, 6, 4, 2, area,
                    new RectF(o + 610f, 430f, o + 760f, 620f), false);
            DrawSheetSprite(canvas, enemySheet, 6, 4, 3, area,
                    new RectF(o + 1880f, 452f, o + 2050f, 622f), false);
            DrawSheetSprite(canvas, enemySheet, 6, 4, 2, area,
                    new RectF(o + 2500f, 438f, o + 2640f, 618f), true);
            // Fragmento.
            if (!fragments[area]) {
                float fx = FragmentX(area), fy = FragmentY(area);
                paint.Color = Color.Argb(78, 255, 214, 92);
                canvas.DrawCircle(fx, fy, 58f + (float) Math.Sin(animTime * 4f) * 7f, paint);
                DrawSheetSprite(canvas, enemySheet, 6, 4, 5, area,
                        new RectF(fx - 42f, fy - 58f, fx + 42f, fy + 58f), false);
            }
        }
    }

    private void DrawGate(Canvas canvas) {
        float gateX = WORLD_W - 430f;
        if (gateX > cameraX + VW + 200f) return;
        float lift = gateOpenAmount * 250f;
        DrawSheetSprite(canvas, enemySheet, 6, 4, 2, 3,
                new RectF(gateX - 30f, 372f - lift, gateX + 190f, 622f - lift), false);
        paint.Color = Color.Argb(120, 255, 214, 92);
        canvas.DrawCircle(gateX + 80f, 470f - lift, 16f + FragmentCount() * 3f, paint);
        DrawText(canvas, FragmentCount() + "/4", gateX + 80f, 350f - lift, 30f, Color.White, Paint.Align.Center, true);
    }

    private void DrawEnemies(Canvas canvas) {
        foreach (Enemy e in enemies) {
            if (!e.alive || e.x + e.w < cameraX - 80f || e.x > cameraX + VW + 80f) continue;
            float bob = e.flying ? (float) Math.Sin(e.phase * 1.7f) * 5f : 0f;
            float squash = e.flashTimer > 0f ? 0.92f : 1f;
            RectF dst = new RectF(e.x - 28f, e.y - 34f + bob,
                    e.x + e.w + 28f, e.y + e.h + 12f + bob);
            float cx = dst.CenterX(), cy = dst.CenterY();
            dst.Left = cx + (dst.Left - cx) * squash;
            dst.Right = cx + (dst.Right - cx) * squash;
            DrawSheetSprite(canvas, enemySheet, 6, 4, e.type, e.area, dst, e.vx < 0f);
            if (e.flashTimer > 0f) {
                paint.Color = Color.Argb(110, 255, 255, 255);
                canvas.DrawOval(new RectF(e.x, e.y, e.x + e.w, e.y + e.h), paint);
            }
            if (e.hp < 3) {
                paint.Color = Color.Argb(150, 0, 0, 0);
                canvas.DrawRoundRect(new RectF(e.x, e.y - 18f, e.x + e.w, e.y - 9f), 5f, 5f, paint);
                paint.Color = new Color(AREA_ACCENT[e.area]);
                canvas.DrawRoundRect(new RectF(e.x, e.y - 18f, e.x + e.w * e.hp / 3f, e.y - 9f), 5f, 5f, paint);
            }
        }
    }

    private void DrawPlayer(Canvas canvas) {
        if (invulnTimer > 0f && ((int) (animTime * 14f) % 2 == 0) && hurtTimer > 0f) {
            bitmapPaint.Alpha = 120;
        }
        int row, col;
        if (attackTimer > 0f) {
            row = 3;
            col = Math.Min(3, (int) ((0.30f - attackTimer) / 0.30f * 4f));
        } else if (dashTimer > 0f) {
            row = 2; col = 5;
        } else if (!onGround) {
            row = 2;
            col = vy < -260f ? 1 : (vy < 180f ? 2 : 3);
        } else if (Math.Abs(vx) > 42f) {
            row = 1;
            col = (int) (animTime * 11f) % 6;
        } else {
            row = 0;
            col = (int) (animTime * 2.2f) % 4;
        }
        float drawW = 188f, drawH = 210f;
        float cx = px + pw / 2f;
        float bottom = py + ph + 8f;
        RectF dst = new RectF(cx - drawW / 2f, bottom - drawH, cx + drawW / 2f, bottom);
        // Sombra suave.
        paint.Color = Color.Argb(90, 0, 0, 0);
        canvas.DrawOval(new RectF(px - 8f, py + ph - 8f, px + pw + 8f, py + ph + 10f), paint);
        DrawSheetSprite(canvas, naraSheet, 6, 4, col, row, dst, facing < 0);
        bitmapPaint.Alpha = 255;
    }

    private void DrawParticles(Canvas canvas, float cam) {
        foreach (Particle p in particles) {
            float a = Clamp(p.life / p.maxLife, 0f, 1f);
            paint.Color = Color.Argb((int) (210f * a), Color.GetRedComponent(p.color), Color.GetGreenComponent(p.color), Color.GetBlueComponent(p.color));
            canvas.DrawCircle(p.x - cam, p.y, p.size * a + 0.6f, paint);
        }
    }

    private void DrawHud(Canvas canvas) {
        // Vida.
        for (int i = 0; i < maxHealth; i++) {
            float x = 34f + i * 42f;
            paint.Color = i < health ? Color.Rgb(255, 92, 118) : Color.Argb(90, 255, 255, 255);
            DrawHeart(canvas, x, 34f, 17f);
        }
        // Fragmentos.
        for (int i = 0; i < 4; i++) {
            float x = 34f + i * 44f;
            if (fragments[i]) {
                DrawSheetSprite(canvas, enemySheet, 6, 4, 5, i,
                        new RectF(x, 70f, x + 34f, 116f), false);
            } else {
                paint.Color = Color.Argb(80, 255, 255, 255);
                Path path = new Path();
                path.MoveTo(x + 17f, 72f); path.LineTo(x + 32f, 94f);
                path.LineTo(x + 17f, 116f); path.LineTo(x + 2f, 94f); path.Close();
                canvas.DrawPath(path, paint);
            }
        }
        // Mini-mapa.
        float mapX = 872f, mapY = 28f, mapW = 300f;
        paint.Color = Color.Argb(128, 4, 12, 22);
        canvas.DrawRoundRect(new RectF(mapX, mapY, mapX + mapW, mapY + 42f), 14f, 14f, paint);
        for (int i = 0; i < 4; i++) {
            paint.Color = (Color.Argb(i == currentArea ? 230 : 110,
                    Color.GetRedComponent(AREA_ACCENT[i]), Color.GetGreenComponent(AREA_ACCENT[i]), Color.GetBlueComponent(AREA_ACCENT[i])));
            canvas.DrawRoundRect(new RectF(mapX + 8f + i * (mapW / 4f), mapY + 10f,
                    mapX - 8f + (i + 1) * (mapW / 4f), mapY + 32f), 8f, 8f, paint);
        }
        float dotX = mapX + Clamp(px / WORLD_W, 0f, 1f) * mapW;
        paint.Color = Color.White;
        canvas.DrawCircle(dotX, mapY + 21f, 7f, paint);
        paint.Color = Color.Rgb(255, 214, 92);
        canvas.DrawCircle(dotX, mapY + 21f, 4f, paint);

        if (areaBannerTimer > 0f) {
            float alpha = Clamp(areaBannerTimer / 0.7f, 0f, 1f);
            int a = (int) (255f * Math.Min(1f, alpha));
            DrawText(canvas, AREA_NAMES[currentArea], VW / 2f, 118f, 48f,
                    Color.Argb(a, 255, 255, 255), Paint.Align.Center, true);
            DrawText(canvas, AREA_SUBS[currentArea], VW / 2f, 154f, 24f,
                    Color.Argb(a, 230, 240, 245), Paint.Align.Center, false);
            paint.Color = (Color.Argb(a, Color.GetRedComponent(AREA_ACCENT[currentArea]),
                    Color.GetGreenComponent(AREA_ACCENT[currentArea]), Color.GetBlueComponent(AREA_ACCENT[currentArea])));
            canvas.DrawRect(VW / 2f - 150f, 168f, VW / 2f + 150f, 172f, paint);
        }
        if (messageTimer > 0f) {
            paint.Color = Color.Argb(150, 4, 12, 22);
            canvas.DrawRoundRect(new RectF(340f, 638f, 940f, 690f), 18f, 18f, paint);
            DrawText(canvas, message, VW / 2f, 672f, 25f, Color.White, Paint.Align.Center, true);
        }
    }

    private void DrawHeart(Canvas canvas, float cx, float cy, float s) {
        Path path = new Path();
        path.MoveTo(cx, cy + s);
        path.CubicTo(cx - s * 1.5f, cy - s * 0.2f, cx - s * 0.7f, cy - s * 1.25f, cx, cy - s * 0.45f);
        path.CubicTo(cx + s * 0.7f, cy - s * 1.25f, cx + s * 1.5f, cy - s * 0.2f, cx, cy + s);
        canvas.DrawPath(path, paint);
    }

    private void DrawControls(Canvas canvas) {
        DrawControlButton(canvas, btnLeft, "left");
        DrawControlButton(canvas, btnRight, "right");
        DrawControlButton(canvas, btnJump, "jump");
        DrawControlButton(canvas, btnAttack, "attack");
        DrawControlButton(canvas, btnDash, "dash");
        paint.Color = Color.Argb(105, 4, 12, 22);
        canvas.DrawRoundRect(btnPause, 14f, 14f, paint);
        paint.Color = Color.White;
        canvas.DrawRect(btnPause.Left + 17f, btnPause.Top + 14f, btnPause.Left + 23f, btnPause.Bottom - 14f, paint);
        canvas.DrawRect(btnPause.Left + 30f, btnPause.Top + 14f, btnPause.Left + 36f, btnPause.Bottom - 14f, paint);
    }

    private void DrawControlButton(Canvas canvas, RectF r, string name) {
        bool held = ButtonHeld(name);
        paint.Color = held ? Color.Argb(170, 255, 214, 92) : Color.Argb(92, 4, 12, 22);
        canvas.DrawCircle(r.CenterX(), r.CenterY(), r.Width() / 2f, paint);
        paint.Color = Color.Argb(190, 255, 255, 255);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 3f;
        canvas.DrawCircle(r.CenterX(), r.CenterY(), r.Width() / 2f - 2f, paint);
        paint.SetStyle(Paint.Style.Fill);
        float cx = r.CenterX(), cy = r.CenterY();
        paint.Color = Color.White;
        Path path = new Path();
        if (name == "left") {
            path.MoveTo(cx + 18, cy - 24); path.LineTo(cx - 20, cy); path.LineTo(cx + 18, cy + 24); path.Close();
            canvas.DrawPath(path, paint);
        } else if (name == "right") {
            path.MoveTo(cx - 18, cy - 24); path.LineTo(cx + 20, cy); path.LineTo(cx - 18, cy + 24); path.Close();
            canvas.DrawPath(path, paint);
        } else if (name == "jump") {
            path.MoveTo(cx - 24, cy + 18); path.LineTo(cx, cy - 24); path.LineTo(cx + 24, cy + 18); path.Close();
            canvas.DrawPath(path, paint);
            DrawText(canvas, "PULAR", cx, cy + 40f, 17f, Color.White, Paint.Align.Center, true);
        } else if (name == "attack") {
            paint.StrokeWidth = 8f;
            paint.SetStyle(Paint.Style.Stroke);
            canvas.DrawLine(cx - 22, cy + 24, cx + 24, cy - 26, paint);
            canvas.DrawLine(cx - 8, cy + 8, cx + 8, cy + 24, paint);
            paint.SetStyle(Paint.Style.Fill);
            DrawText(canvas, "ATACAR", cx, cy + 42f, 16f, Color.White, Paint.Align.Center, true);
        } else if (name == "dash") {
            DrawText(canvas, ">>", cx, cy + 8f, 38f, Color.White, Paint.Align.Center, true);
            DrawText(canvas, "DASH", cx, cy + 40f, 17f, Color.White, Paint.Align.Center, true);
        }
    }

    private void DrawButton(Canvas canvas, RectF r, string label, bool primary) {
        paint.Color = primary ? Color.Rgb(14, 116, 112) : Color.Argb(170, 4, 18, 30);
        canvas.DrawRoundRect(r, 22f, 22f, paint);
        paint.Color = Color.Rgb(255, 214, 92);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 3f;
        canvas.DrawRoundRect(r, 22f, 22f, paint);
        paint.SetStyle(Paint.Style.Fill);
        DrawText(canvas, label, r.CenterX(), r.CenterY() + 11f, 30f, Color.White, Paint.Align.Center, true);
    }

    private void DrawTitle(Canvas canvas) {
        paint.Color = Color.Argb(72, 2, 8, 16);
        canvas.DrawRect(0, 0, VW, VH, paint);
        DrawSheetSprite(canvas, naraSheet, 6, 4, 0, 0,
                new RectF(120f, 210f, 430f, 560f), false);
        DrawText(canvas, "LUMENFALL", 760f, 205f, 86f, Color.White, Paint.Align.Center, true);
        DrawText(canvas, "explore. lute. acenda a luz.", 760f, 252f, 29f,
                Color.Rgb(255, 214, 92), Paint.Align.Center, false);
        DrawText(canvas, "4 areas  •  parallax  •  fragmentos de luz", 760f, 302f, 24f,
                Color.Rgb(220, 240, 245), Paint.Align.Center, false);
        DrawText(canvas, "Touch: mover, pular 2x, atacar e dash", 760f, 348f, 23f,
                Color.Rgb(220, 240, 245), Paint.Align.Center, false);
        DrawText(canvas, "Teclado: setas/AD, espaco, J e K", 760f, 382f, 23f,
                Color.Rgb(220, 240, 245), Paint.Align.Center, false);
        if (HasSave()) {
            DrawButton(canvas, btnContinue, "CONTINUAR", true);
            DrawButton(canvas, btnNewGame, "NOVO JOGO", false);
        } else {
            DrawButton(canvas, btnContinue, "JOGAR", true);
        }
        DrawText(canvas, "por Joao • @b13_coringadas", 760f, 700f, 20f,
                Color.Argb(210, 255, 255, 255), Paint.Align.Center, false);
    }

    private void DrawPause(Canvas canvas) {
        paint.Color = Color.Argb(168, 2, 8, 16);
        canvas.DrawRect(0, 0, VW, VH, paint);
        DrawText(canvas, "PAUSADO", VW / 2f, 250f, 58f, Color.White, Paint.Align.Center, true);
        DrawButton(canvas, btnResume, "CONTINUAR", true);
        DrawButton(canvas, btnRestart, "VOLTAR AO CHECKPOINT", false);
    }

    private void DrawVictory(Canvas canvas) {
        paint.Color = Color.Argb(150, 2, 8, 16);
        canvas.DrawRect(0, 0, VW, VH, paint);
        DrawSheetSprite(canvas, naraSheet, 6, 4, 5, 3,
                new RectF(510f, 92f, 770f, 390f), false);
        DrawText(canvas, "A LUZ VOLTOU", VW / 2f, 462f, 58f, Color.White, Paint.Align.Center, true);
        int seconds = (int) elapsed;
        DrawText(canvas, "Tempo: " + (seconds / 60) + "m " + (seconds % 60) + "s  •  Fragmentos: 4/4",
                VW / 2f, 508f, 27f, Color.Rgb(255, 214, 92), Paint.Align.Center, false);
        DrawButton(canvas, btnResume, "JOGAR DE NOVO", true);
    }

    private void DrawText(Canvas canvas, string text, float x, float y, float size,
                          int color, Paint.Align align, bool bold) {
        textPaint.TextSize = size;
        textPaint.Color = new Color(color);
        textPaint.TextAlign = align;
        textPaint.FakeBoldText = bold;
        textPaint.SetShadowLayer(5f, 0f, 2f, Color.Argb(180, 0, 0, 0));
        canvas.DrawText(text, x, y, textPaint);
        textPaint.ClearShadowLayer();
    }

    // ---------------- Entrada ----------------

    private float ToVirtualX(float x) { return (x - offsetX) / scale; }
    private float ToVirtualY(float y) { return (y - offsetY) / scale; }

    private string? ButtonAt(float x, float y) {
        if (btnLeft.Contains(x, y)) return "left";
        if (btnRight.Contains(x, y)) return "right";
        if (btnJump.Contains(x, y)) return "jump";
        if (btnAttack.Contains(x, y)) return "attack";
        if (btnDash.Contains(x, y)) return "dash";
        if (btnPause.Contains(x, y)) return "pause";
        return null;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return true;
        MotionEventActions action = e.ActionMasked;
        int index = e.ActionIndex;
        int pointerId = e.GetPointerId(index);
        float x = ToVirtualX(e.GetX(index));
        float y = ToVirtualY(e.GetY(index));

        if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown) {
            if (state == State.Title) {
                if (btnContinue.Contains(x, y)) {
                    if (HasSave()) ContinueGame(); else NewGame();
                } else if (HasSave() && btnNewGame.Contains(x, y)) {
                    NewGame();
                }
                return true;
            }
            if (state == State.Paused) {
                if (btnResume.Contains(x, y)) state = State.Playing;
                else if (btnRestart.Contains(x, y)) {
                    ResetPlayerToCheckpoint(true);
                    state = State.Playing;
                }
                return true;
            }
            if (state == State.Victory) {
                if (btnResume.Contains(x, y)) NewGame();
                return true;
            }
            string? button = ButtonAt(x, y);
            if (button != null) {
                touchButtons[pointerId] = button;
                if (button == "jump") PressJump();
                else if (button == "attack") PressAttack();
                else if (button == "dash") PressDash();
                else if (button == "pause") state = State.Paused;
            }
            return true;
        }
        if (action == MotionEventActions.Move) {
            for (int i = 0; i < e.PointerCount; i++) {
                int id = e.GetPointerId(i);
                touchButtons.TryGetValue(id, out string? old);
                if (old == "left" || old == "right") {
                    string? now = ButtonAt(ToVirtualX(e.GetX(i)), ToVirtualY(e.GetY(i)));
                    if (now == "left" || now == "right") touchButtons[id] = now;
                    else touchButtons.Remove(id);
                }
            }
            return true;
        }
        if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp
                || action == MotionEventActions.Cancel) {
            touchButtons.Remove(pointerId);
            if (action == MotionEventActions.Cancel) touchButtons.Clear();
            return true;
        }
        return true;
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e) {
        if (keyCode == Keycode.DpadLeft || keyCode == Keycode.A) keyLeft = true;
        else if (keyCode == Keycode.DpadRight || keyCode == Keycode.D) keyRight = true;
        else if ((e?.RepeatCount ?? 0) == 0) {
            if (keyCode == Keycode.DpadUp || keyCode == Keycode.W
                    || keyCode == Keycode.Space || keyCode == Keycode.ButtonA) {
                if (state == State.Title) { if (HasSave()) ContinueGame(); else NewGame(); }
                else PressJump();
            } else if (keyCode == Keycode.J || keyCode == Keycode.X
                    || keyCode == Keycode.ButtonX) {
                PressAttack();
            } else if (keyCode == Keycode.K || keyCode == Keycode.ShiftLeft
                    || keyCode == Keycode.ButtonB) {
                PressDash();
            } else if (keyCode == Keycode.P || keyCode == Keycode.Escape) {
                if (state == State.Playing) state = State.Paused;
                else if (state == State.Paused) state = State.Playing;
            }
        }
        return true;
    }

    public override bool OnKeyUp(Keycode keyCode, KeyEvent? e) {
        if (keyCode == Keycode.DpadLeft || keyCode == Keycode.A) keyLeft = false;
        if (keyCode == Keycode.DpadRight || keyCode == Keycode.D) keyRight = false;
        return true;
    }
}

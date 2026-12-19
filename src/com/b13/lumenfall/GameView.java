package com.b13.lumenfall;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.RectF;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.SurfaceHolder;
import android.view.SurfaceView;

import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.Iterator;
import java.util.Random;

/**
 * Motor 2D proprio do LUMENFALL, sem game engine.
 * Renderizacao em Canvas, fisica AABB, sprites recortados de folhas,
 * parallax, particulas, inimigos, checkpoints e controles touch/teclado.
 */
public class GameView extends SurfaceView implements SurfaceHolder.Callback, Runnable {
    private static final float VW = 1280f;
    private static final float VH = 720f;
    private static final float AREA_W = 3400f;
    private static final float WORLD_W = AREA_W * 4f;
    private static final float GRAVITY = 2400f;

    private static final String[] AREA_NAMES = {
            "BOSQUE DE VIDRO", "CAVERNA DE AMBAR", "CANAIS AFOGADOS", "FORJA DE CINZAS"
    };
    private static final String[] AREA_SUBS = {
            "onde a luz aprende a cair", "o coracao quente da montanha",
            "a cidade que o rio guardou", "onde os fragmentos despertam"
    };
    private static final int[] AREA_ACCENT = {
            Color.rgb(64, 224, 196), Color.rgb(255, 166, 66),
            Color.rgb(92, 184, 255), Color.rgb(255, 92, 66)
    };

    private final Context context;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint bitmapPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Paint textPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Random random = new Random(19092026L);

    private Bitmap naraSheet;
    private Bitmap enemySheet;
    private Bitmap tileSheet;
    private final Bitmap[] backgrounds = new Bitmap[4];

    private Thread thread;
    private volatile boolean running;
    private volatile boolean pausedByLifecycle;

    private enum State { TITLE, PLAYING, PAUSED, VICTORY }
    private State state = State.TITLE;

    private float scale = 1f;
    private float offsetX;
    private float offsetY;

    // Jogadora
    private float px = 240f, py = 470f;
    private float vx, vy;
    private final float pw = 54f, ph = 92f;
    private int facing = 1;
    private boolean onGround;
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
    private final int maxHealth = 5;
    private float animTime;
    private float checkpointX = 240f;
    private int checkpointArea;

    private float cameraX;
    private int currentArea;
    private float areaBannerTimer;
    private float messageTimer;
    private String message = "";
    private float gateOpenAmount;
    private float elapsed;

    private final boolean[] fragments = new boolean[4];
    private final ArrayList<Platform> platforms = new ArrayList<Platform>();
    private final ArrayList<Enemy> enemies = new ArrayList<Enemy>();
    private final ArrayList<Particle> particles = new ArrayList<Particle>();

    private final HashMap<Integer, String> touchButtons = new HashMap<Integer, String>();
    private boolean keyLeft, keyRight;

    private final RectF btnLeft = new RectF(34, 548, 132, 646);
    private final RectF btnRight = new RectF(150, 548, 248, 646);
    private final RectF btnJump = new RectF(1146, 548, 1244, 646);
    private final RectF btnAttack = new RectF(1032, 548, 1130, 646);
    private final RectF btnDash = new RectF(1146, 434, 1244, 532);
    private final RectF btnPause = new RectF(1204, 22, 1256, 74);
    private final RectF btnContinue = new RectF(440, 500, 840, 566);
    private final RectF btnNewGame = new RectF(440, 584, 840, 650);
    private final RectF btnResume = new RectF(440, 330, 840, 400);
    private final RectF btnRestart = new RectF(440, 424, 840, 494);

    private static class Platform {
        final RectF rect;
        final int area;
        final boolean floating;
        Platform(float x, float y, float w, float h, int area, boolean floating) {
            rect = new RectF(x, y, x + w, y + h);
            this.area = area;
            this.floating = floating;
        }
    }

    private static class Enemy {
        float x, y, vx, vy;
        final float w, h;
        final int area, type;
        final float homeX, range;
        final boolean flying;
        int hp;
        boolean alive = true;
        float flashTimer;
        float phase;
        int lastHitSwing = -1;
        Enemy(float x, float y, int area, int type, boolean flying) {
            this.x = x; this.y = y; this.area = area; this.type = type; this.flying = flying;
            this.homeX = x;
            this.range = flying ? 260f : 210f;
            this.w = flying ? 92f : 104f;
            this.h = flying ? 76f : 82f;
            this.hp = (area >= 2 && type == 0) ? 3 : 2;
            this.vx = (type == 0 ? 72f : -96f) * (1f + area * 0.12f);
            this.phase = x * 0.013f;
        }
        RectF rect() { return new RectF(x, y, x + w, y + h); }
    }

    private static class Particle {
        float x, y, vx, vy, life, maxLife, size;
        int color;
        boolean gravity;
        Particle(float x, float y, float vx, float vy, float life, float size, int color, boolean gravity) {
            this.x = x; this.y = y; this.vx = vx; this.vy = vy;
            this.life = life; this.maxLife = life; this.size = size;
            this.color = color; this.gravity = gravity;
        }
    }

    public GameView(Context context) {
        super(context);
        this.context = context;
        getHolder().addCallback(this);
        setFocusable(true);
        setFocusableInTouchMode(true);
        loadAssets();
        buildWorld();
        loadProgress();
        resetPlayerToCheckpoint(false);
    }

    private Bitmap loadBitmap(String name) {
        InputStream in = null;
        try {
            in = context.getAssets().open(name);
            return BitmapFactory.decodeStream(in);
        } catch (IOException e) {
            return null;
        } finally {
            if (in != null) {
                try { in.close(); } catch (IOException ignored) { }
            }
        }
    }

    private void loadAssets() {
        naraSheet = loadBitmap("nara.png");
        enemySheet = loadBitmap("inimigos.png");
        tileSheet = loadBitmap("tiles.png");
        backgrounds[0] = loadBitmap("bg-bosque-de-vidro.jpg");
        backgrounds[1] = loadBitmap("bg-caverna-de-ambar.jpg");
        backgrounds[2] = loadBitmap("bg-canais-afogados.jpg");
        backgrounds[3] = loadBitmap("bg-forja-de-cinzas.jpg");
    }

    private void buildWorld() {
        platforms.clear();
        enemies.clear();
        for (int area = 0; area < 4; area++) {
            float o = area * AREA_W;
            // Chao principal com abismos pulaveis.
            addPlatform(o, 612, 1480, 108, area, false);
            addPlatform(o + 1600, 612, 1040, 108, area, false);
            addPlatform(o + 2760, 612, 640, 108, area, false);
            // Rota baixa e rota alta de exploracao.
            addPlatform(o + 520, 486, 250, 42, area, true);
            addPlatform(o + 900, 382, 240, 42, area, true);
            addPlatform(o + 1260, 486, 230, 42, area, true);
            addPlatform(o + 1660, 470, 250, 42, area, true);
            addPlatform(o + 2050, 356, 250, 42, area, true);
            addPlatform(o + 2420, 470, 230, 42, area, true);
            addPlatform(o + 2780, 350, 300, 42, area, true);
            addPlatform(o + 3060, 478, 240, 42, area, true);
            if (area == 1) {
                addPlatform(o + 700, 250, 220, 38, area, true);
                addPlatform(o + 2250, 230, 220, 38, area, true);
            }
            if (area == 2) {
                addPlatform(o + 640, 260, 230, 38, area, true);
                addPlatform(o + 2180, 238, 230, 38, area, true);
            }
            if (area == 3) {
                addPlatform(o + 760, 244, 220, 38, area, true);
                addPlatform(o + 2220, 226, 220, 38, area, true);
            }

            enemies.add(new Enemy(o + 980, 530, area, 0, false));
            enemies.add(new Enemy(o + 1780, 300, area, 1, true));
            enemies.add(new Enemy(o + 2280, 530, area, 0, false));
            enemies.add(new Enemy(o + 2920, 250, area, 1, true));
        }
    }

    private void addPlatform(float x, float y, float w, float h, int area, boolean floating) {
        platforms.add(new Platform(x, y, w, h, area, floating));
    }

    private SharedPreferences prefs() {
        return context.getSharedPreferences("lumenfall", Context.MODE_PRIVATE);
    }

    private boolean hasSave() {
        return prefs().contains("checkpointX");
    }

    private void loadProgress() {
        SharedPreferences p = prefs();
        checkpointX = p.getFloat("checkpointX", 240f);
        checkpointArea = p.getInt("checkpointArea", 0);
        int mask = p.getInt("fragments", 0);
        for (int i = 0; i < 4; i++) fragments[i] = (mask & (1 << i)) != 0;
    }

    private void saveProgress() {
        int mask = 0;
        for (int i = 0; i < 4; i++) if (fragments[i]) mask |= (1 << i);
        prefs().edit()
                .putFloat("checkpointX", checkpointX)
                .putInt("checkpointArea", checkpointArea)
                .putInt("fragments", mask)
                .apply();
    }

    private void newGame() {
        for (int i = 0; i < 4; i++) fragments[i] = false;
        checkpointX = 240f;
        checkpointArea = 0;
        gateOpenAmount = 0f;
        elapsed = 0f;
        buildWorld();
        saveProgress();
        resetPlayerToCheckpoint(true);
        state = State.PLAYING;
        showAreaBanner(0);
        showMessage("Encontre os 4 fragmentos de luz");
    }

    private void continueGame() {
        loadProgress();
        buildWorld();
        gateOpenAmount = fragmentCount() == 4 ? 1f : 0f;
        resetPlayerToCheckpoint(true);
        state = State.PLAYING;
        showAreaBanner(currentArea);
    }

    private void resetPlayerToCheckpoint(boolean fullHealth) {
        px = checkpointX;
        py = 470f;
        vx = 0f; vy = 0f;
        facing = 1;
        if (fullHealth) health = maxHealth;
        invulnTimer = 0.6f;
        attackTimer = 0f;
        dashTimer = 0f;
        currentArea = areaAt(px + pw / 2f);
        cameraX = clamp(px + pw / 2f - VW / 2f, 0f, WORLD_W - VW);
    }

    private int areaAt(float x) {
        int a = (int) (x / AREA_W);
        return Math.max(0, Math.min(3, a));
    }

    private int fragmentCount() {
        int n = 0;
        for (boolean f : fragments) if (f) n++;
        return n;
    }

    private void showAreaBanner(int area) {
        currentArea = area;
        areaBannerTimer = 3.2f;
    }

    private void showMessage(String text) {
        message = text;
        messageTimer = 3.4f;
    }

    @Override
    public void surfaceCreated(SurfaceHolder holder) {
        running = true;
        thread = new Thread(this, "lumenfall-loop");
        thread.start();
    }

    @Override
    public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
        scale = Math.min(width / VW, height / VH);
        offsetX = (width - VW * scale) / 2f;
        offsetY = (height - VH * scale) / 2f;
    }

    @Override
    public void surfaceDestroyed(SurfaceHolder holder) {
        running = false;
        if (thread != null) {
            try { thread.join(500); } catch (InterruptedException ignored) { }
            thread = null;
        }
    }

    public void resumeGame() {
        pausedByLifecycle = false;
    }

    public void pauseGame() {
        pausedByLifecycle = true;
        touchButtons.clear();
        keyLeft = keyRight = false;
        if (state == State.PLAYING) state = State.PAUSED;
    }

    @Override
    public void run() {
        long last = System.nanoTime();
        while (running) {
            long now = System.nanoTime();
            float dt = Math.min(0.033f, (now - last) / 1000000000f);
            last = now;
            if (!pausedByLifecycle) update(dt);
            Canvas canvas = null;
            try {
                canvas = getHolder().lockCanvas();
                if (canvas != null) drawGame(canvas);
            } finally {
                if (canvas != null) getHolder().unlockCanvasAndPost(canvas);
            }
            try { Thread.sleep(8); } catch (InterruptedException ignored) { }
        }
    }

    private boolean buttonHeld(String name) {
        if ("left".equals(name) && keyLeft) return true;
        if ("right".equals(name) && keyRight) return true;
        return touchButtons.containsValue(name);
    }

    private void update(float dt) {
        animTime += dt;
        if (areaBannerTimer > 0f) areaBannerTimer -= dt;
        if (messageTimer > 0f) messageTimer -= dt;
        updateParticles(dt);
        spawnAmbient(dt);
        if (state != State.PLAYING) return;

        elapsed += dt;
        if (attackCooldown > 0f) attackCooldown -= dt;
        if (dashCooldown > 0f) dashCooldown -= dt;
        if (invulnTimer > 0f) invulnTimer -= dt;
        if (hurtTimer > 0f) hurtTimer -= dt;
        if (attackTimer > 0f) attackTimer -= dt;
        if (coyoteTimer > 0f) coyoteTimer -= dt;
        if (jumpBufferTimer > 0f) jumpBufferTimer -= dt;

        boolean left = buttonHeld("left");
        boolean right = buttonHeld("right");
        float accel = onGround ? 3000f : 2100f;
        float maxSpeed = 372f;
        if (dashTimer > 0f) {
            dashTimer -= dt;
            vx = facing * 850f;
            vy = Math.min(vy, 30f);
            spawnTrail();
        } else {
            if (left && !right) {
                vx = Math.max(-maxSpeed, vx - accel * dt);
                facing = -1;
            } else if (right && !left) {
                vx = Math.min(maxSpeed, vx + accel * dt);
                facing = 1;
            } else {
                float friction = onGround ? 2600f : 260f;
                if (vx > 0f) vx = Math.max(0f, vx - friction * dt);
                else vx = Math.min(0f, vx + friction * dt);
            }
            vy += GRAVITY * dt;
            if (vy > 1180f) vy = 1180f;
        }

        if (jumpBufferTimer > 0f) {
            if (onGround || coyoteTimer > 0f) {
                doJump(false);
            } else if (jumpsUsed < 2) {
                doJump(true);
            }
        }

        boolean wasGround = onGround;
        moveAndCollide(dt);
        if (onGround) {
            jumpsUsed = 0;
            coyoteTimer = 0.12f;
            if (!wasGround && vy >= 0f) burst(px + pw / 2f, py + ph, 8, AREA_ACCENT[currentArea], 120f);
        }

        px = clamp(px, 20f, WORLD_W - pw - 20f);
        if (py > 920f) {
            health--;
            burst(px + pw / 2f, 700f, 18, Color.WHITE, 220f);
            if (health <= 0) {
                health = maxHealth;
                showMessage("A mariposa te trouxe de volta");
            } else {
                showMessage("Cuidado com os abismos");
            }
            resetPlayerToCheckpoint(false);
            return;
        }

        int area = areaAt(px + pw / 2f);
        if (area != currentArea) showAreaBanner(area);

        float targetCamera = clamp(px + pw / 2f - VW * 0.46f, 0f, WORLD_W - VW);
        cameraX += (targetCamera - cameraX) * Math.min(1f, dt * 7f);

        updateEnemies(dt);
        updatePickupsAndGate(dt);
    }

    private void doJump(boolean doubleJump) {
        vy = doubleJump ? -880f : -1010f;
        onGround = false;
        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        jumpsUsed = doubleJump ? 2 : 1;
        burst(px + pw / 2f, py + ph, doubleJump ? 16 : 8,
                doubleJump ? Color.rgb(255, 214, 92) : Color.WHITE, doubleJump ? 190f : 120f);
    }

    private void pressJump() {
        if (state == State.PLAYING) jumpBufferTimer = 0.14f;
    }

    private void pressAttack() {
        if (state != State.PLAYING || attackCooldown > 0f) return;
        attackTimer = 0.30f;
        attackCooldown = 0.38f;
        swingId++;
    }

    private void pressDash() {
        if (state != State.PLAYING || dashCooldown > 0f) return;
        dashTimer = 0.18f;
        dashCooldown = 0.72f;
        vy = Math.min(vy, 0f);
        burst(px + pw / 2f, py + ph / 2f, 14, Color.rgb(255, 214, 92), 180f);
    }

    private RectF playerRect() {
        return new RectF(px, py, px + pw, py + ph);
    }

    private void moveAndCollide(float dt) {
        // Eixo X
        px += vx * dt;
        RectF pr = playerRect();
        for (Platform p : platforms) {
            if (RectF.intersects(pr, p.rect)) {
                if (vx > 0f) px = p.rect.left - pw;
                else if (vx < 0f) px = p.rect.right;
                vx = 0f;
                pr = playerRect();
            }
        }
        // Portao final fechado funciona como parede.
        float gateX = WORLD_W - 430f;
        if (fragmentCount() < 4 && px + pw > gateX && px < gateX + 70f && py + ph > 392f) {
            px = gateX - pw;
            if (messageTimer <= 0f) showMessage("O portao pede os 4 fragmentos de luz");
        }

        // Eixo Y
        py += vy * dt;
        onGround = false;
        pr = playerRect();
        for (Platform p : platforms) {
            if (RectF.intersects(pr, p.rect)) {
                if (vy > 0f) {
                    py = p.rect.top - ph;
                    vy = 0f;
                    onGround = true;
                } else if (vy < 0f) {
                    py = p.rect.bottom;
                    vy = 0f;
                }
                pr = playerRect();
            }
        }
    }

    private void updateEnemies(float dt) {
        RectF pr = playerRect();
        RectF attackRect = null;
        if (attackTimer > 0.08f) {
            float ax = facing > 0 ? px + pw - 8f : px - 92f;
            attackRect = new RectF(ax, py + 8f, ax + 100f, py + ph - 4f);
        }
        for (Enemy e : enemies) {
            if (!e.alive) continue;
            if (Math.abs(e.x - px) > 1500f) continue;
            if (e.flashTimer > 0f) e.flashTimer -= dt;
            e.phase += dt * 4f;
            e.x += e.vx * dt;
            if (e.x < e.homeX - e.range) { e.x = e.homeX - e.range; e.vx = Math.abs(e.vx); }
            if (e.x > e.homeX + e.range) { e.x = e.homeX + e.range; e.vx = -Math.abs(e.vx); }
            if (e.flying) {
                float baseY = e.area * 0f + (e.homeX % 2f == 0f ? 300f : 250f);
                e.y += ((baseY + (float) Math.sin(e.phase) * 34f) - e.y) * Math.min(1f, dt * 3f);
                if (Math.abs((e.x + e.w / 2f) - (px + pw / 2f)) < 330f) {
                    e.vx += Math.signum((px + pw / 2f) - (e.x + e.w / 2f)) * 260f * dt;
                    e.vx = clamp(e.vx, -175f, 175f);
                }
            }

            RectF er = e.rect();
            if (attackRect != null && RectF.intersects(attackRect, er) && e.lastHitSwing != swingId) {
                e.lastHitSwing = swingId;
                e.hp--;
                e.flashTimer = 0.16f;
                e.x += facing * 34f;
                burst(e.x + e.w / 2f, e.y + e.h / 2f, 16, AREA_ACCENT[e.area], 240f);
                if (e.hp <= 0) {
                    e.alive = false;
                    burst(e.x + e.w / 2f, e.y + e.h / 2f, 34, Color.rgb(255, 214, 92), 320f);
                    showMessage("Inimigo derrotado");
                }
                continue;
            }
            if (RectF.intersects(pr, er) && invulnTimer <= 0f && dashTimer <= 0f) {
                health--;
                invulnTimer = 1.1f;
                hurtTimer = 0.35f;
                vx = (px + pw / 2f < e.x + e.w / 2f ? -1f : 1f) * 330f;
                vy = -430f;
                burst(px + pw / 2f, py + ph / 2f, 18, Color.rgb(255, 96, 96), 260f);
                if (health <= 0) {
                    health = maxHealth;
                    showMessage("A mariposa te trouxe de volta");
                    resetPlayerToCheckpoint(false);
                    return;
                }
            }
        }
    }

    private float fragmentX(int area) { return area * AREA_W + 2930f; }
    private float fragmentY(int area) { return 238f + (float) Math.sin(animTime * 2.4f + area) * 10f; }
    private float benchX(int area) { return area * AREA_W + 330f; }

    private void updatePickupsAndGate(float dt) {
        float cx = px + pw / 2f;
        float cy = py + ph / 2f;
        for (int area = 0; area < 4; area++) {
            if (!fragments[area]) {
                float dx = cx - fragmentX(area);
                float dy = cy - fragmentY(area);
                if (dx * dx + dy * dy < 92f * 92f) {
                    fragments[area] = true;
                    saveProgress();
                    burst(fragmentX(area), fragmentY(area), 42, Color.rgb(255, 214, 92), 360f);
                    showMessage("Fragmento de luz " + fragmentCount() + " de 4");
                }
            }
            if (Math.abs(cx - benchX(area)) < 92f && py + ph > 540f) {
                if (checkpointArea != area || Math.abs(checkpointX - benchX(area)) > 4f || health < maxHealth) {
                    checkpointArea = area;
                    checkpointX = benchX(area) - pw / 2f;
                    health = maxHealth;
                    saveProgress();
                    showMessage("Checkpoint salvo — vida restaurada");
                    burst(benchX(area), 548f, 20, AREA_ACCENT[area], 180f);
                }
            }
        }
        if (fragmentCount() == 4 && gateOpenAmount < 1f) {
            gateOpenAmount = Math.min(1f, gateOpenAmount + dt * 0.55f);
            if (gateOpenAmount >= 1f) showMessage("O portao final esta aberto");
        }
        if (fragmentCount() == 4 && px > WORLD_W - 300f) {
            state = State.VICTORY;
            burst(px, py, 70, Color.rgb(255, 214, 92), 420f);
        }
    }

    private void spawnAmbient(float dt) {
        if (random.nextFloat() < dt * 18f) {
            float x = cameraX + random.nextFloat() * VW;
            float y = random.nextFloat() * VH;
            int color = state == State.TITLE ? Color.rgb(255, 214, 92) : AREA_ACCENT[currentArea];
            particles.add(new Particle(x, y, -18f + random.nextFloat() * 36f,
                    -12f - random.nextFloat() * 28f, 2.4f + random.nextFloat() * 2f,
                    1.6f + random.nextFloat() * 2.6f, color, false));
        }
    }

    private void spawnTrail() {
        particles.add(new Particle(px + pw / 2f - facing * 24f, py + ph * (0.35f + random.nextFloat() * 0.4f),
                -facing * 130f, (random.nextFloat() - 0.5f) * 60f,
                0.34f, 5f + random.nextFloat() * 6f, Color.rgb(255, 214, 92), false));
    }

    private void burst(float x, float y, int count, int color, float speed) {
        for (int i = 0; i < count; i++) {
            double a = random.nextDouble() * Math.PI * 2.0;
            float s = speed * (0.25f + random.nextFloat() * 0.85f);
            particles.add(new Particle(x, y, (float) Math.cos(a) * s, (float) Math.sin(a) * s - 70f,
                    0.45f + random.nextFloat() * 0.65f, 2.5f + random.nextFloat() * 5f, color, true));
        }
    }

    private void updateParticles(float dt) {
        Iterator<Particle> it = particles.iterator();
        while (it.hasNext()) {
            Particle p = it.next();
            p.life -= dt;
            if (p.life <= 0f) { it.remove(); continue; }
            if (p.gravity) p.vy += 760f * dt;
            p.x += p.vx * dt;
            p.y += p.vy * dt;
        }
    }

    private float clamp(float v, float min, float max) {
        return Math.max(min, Math.min(max, v));
    }

    // ---------------- Desenho ----------------

    private void drawGame(Canvas canvas) {
        canvas.drawColor(Color.rgb(5, 10, 18));
        canvas.save();
        canvas.translate(offsetX, offsetY);
        canvas.scale(scale, scale);
        canvas.clipRect(0, 0, VW, VH);

        if (state == State.TITLE) {
            drawBackground(canvas, 0, 0f, 255);
            drawMidLayer(canvas, 0, 0f);
            drawTitle(canvas);
        } else {
            drawWorld(canvas);
            drawHud(canvas);
            if (state == State.PLAYING) drawControls(canvas);
            if (state == State.PAUSED) drawPause(canvas);
            if (state == State.VICTORY) drawVictory(canvas);
        }
        drawParticles(canvas, state == State.TITLE ? 0f : cameraX);
        canvas.restore();
    }

    private void drawWorld(Canvas canvas) {
        float boundary = (currentArea + 1) * AREA_W;
        float leftBoundary = currentArea * AREA_W;
        drawBackground(canvas, currentArea, cameraX, 255);
        if (currentArea < 3 && px > boundary - 620f) {
            int alpha = (int) (255f * clamp((px - (boundary - 620f)) / 620f, 0f, 1f));
            drawBackground(canvas, currentArea + 1, cameraX, alpha);
        }
        if (currentArea > 0 && px < leftBoundary + 620f) {
            int alpha = (int) (255f * clamp(((leftBoundary + 620f) - px) / 620f, 0f, 1f));
            drawBackground(canvas, currentArea - 1, cameraX, alpha);
        }
        drawMidLayer(canvas, currentArea, cameraX);
        drawFog(canvas);

        canvas.save();
        canvas.translate(-cameraX, 0f);
        drawProps(canvas);
        drawPlatforms(canvas);
        drawGate(canvas);
        drawEnemies(canvas);
        drawPlayer(canvas);
        canvas.restore();
    }

    private void drawBackground(Canvas canvas, int area, float cam, int alpha) {
        Bitmap bg = backgrounds[area];
        if (bg == null) {
            paint.setColor(Color.rgb(10, 30, 42));
            canvas.drawRect(0, 0, VW, VH, paint);
            return;
        }
        float drawH = VH;
        float drawW = drawH * bg.getWidth() / (float) bg.getHeight();
        float offset = -((cam * 0.16f) % (drawW * 2f));
        bitmapPaint.setAlpha(alpha);
        int index = 0;
        for (float x = offset - drawW; x < VW + drawW; x += drawW, index++) {
            Rect src = new Rect(0, 0, bg.getWidth(), bg.getHeight());
            RectF dst = new RectF(x, 0, x + drawW, drawH);
            if ((index & 1) == 1) {
                canvas.save();
                canvas.scale(-1f, 1f, x + drawW / 2f, 0f);
                canvas.drawBitmap(bg, src, dst, bitmapPaint);
                canvas.restore();
            } else {
                canvas.drawBitmap(bg, src, dst, bitmapPaint);
            }
        }
        bitmapPaint.setAlpha(255);
        paint.setColor(Color.argb(52, 2, 8, 16));
        canvas.drawRect(0, 0, VW, VH, paint);
    }

    private void drawMidLayer(Canvas canvas, int area, float cam) {
        int accent = AREA_ACCENT[area];
        paint.setColor(Color.argb(92, Color.red(accent) / 3, Color.green(accent) / 3, Color.blue(accent) / 3));
        float spacing = 430f;
        float start = -((cam * 0.42f) % spacing) - spacing;
        for (float x = start; x < VW + spacing; x += spacing) {
            if (area == 0) {
                // Arcos e raizes.
                paint.setStrokeWidth(26f);
                paint.setStyle(Paint.Style.STROKE);
                canvas.drawArc(new RectF(x, 250, x + 330, 760), 180, 180, false, paint);
                canvas.drawLine(x + 42, 720, x + 118, 430, paint);
                canvas.drawLine(x + 292, 720, x + 220, 455, paint);
                paint.setStyle(Paint.Style.FILL);
            } else if (area == 1) {
                // Colunas e estalactites.
                canvas.drawRect(x + 40, 120, x + 104, 720, paint);
                canvas.drawRect(x + 270, 60, x + 326, 720, paint);
                for (int i = 0; i < 5; i++) {
                    float tx = x + 20 + i * 82;
                    android.graphics.Path path = new android.graphics.Path();
                    path.moveTo(tx, 0); path.lineTo(tx + 46, 0); path.lineTo(tx + 22, 118 + (i % 3) * 42); path.close();
                    canvas.drawPath(path, paint);
                }
            } else if (area == 2) {
                // Arcos de canal e pontes.
                paint.setStrokeWidth(30f);
                paint.setStyle(Paint.Style.STROKE);
                canvas.drawArc(new RectF(x, 300, x + 360, 760), 180, 180, false, paint);
                canvas.drawLine(x - 30, 520, x + 430, 520, paint);
                paint.setStyle(Paint.Style.FILL);
                canvas.drawRect(x + 28, 500, x + 66, 720, paint);
                canvas.drawRect(x + 300, 500, x + 338, 720, paint);
            } else {
                // Correntes, tubos e engrenagens.
                paint.setStrokeWidth(13f);
                paint.setStyle(Paint.Style.STROKE);
                canvas.drawLine(x + 70, 0, x + 70, 470, paint);
                canvas.drawLine(x + 330, 0, x + 330, 390, paint);
                canvas.drawCircle(x + 205, 210, 86, paint);
                canvas.drawCircle(x + 205, 210, 34, paint);
                paint.setStyle(Paint.Style.FILL);
                canvas.drawRect(x - 30, 88, x + 450, 122, paint);
            }
        }
        paint.setStyle(Paint.Style.FILL);
    }

    private void drawFog(Canvas canvas) {
        for (int i = 0; i < 4; i++) {
            float y = 470f + i * 58f + (float) Math.sin(animTime * 0.35f + i) * 10f;
            paint.setColor(Color.argb(24 + i * 7, 210, 240, 255));
            float shift = -((cameraX * (0.22f + i * 0.05f) + animTime * (8f + i * 4f)) % 520f);
            for (float x = shift - 520f; x < VW + 520f; x += 520f) {
                canvas.drawOval(new RectF(x, y, x + 620f, y + 74f), paint);
            }
        }
    }

    private Rect sheetCell(Bitmap sheet, int cols, int rows, int col, int row) {
        int cw = sheet.getWidth() / cols;
        int ch = sheet.getHeight() / rows;
        return new Rect(col * cw, row * ch, (col + 1) * cw, (row + 1) * ch);
    }

    private void drawSheetSprite(Canvas canvas, Bitmap sheet, int cols, int rows,
                                 int col, int row, RectF dst, boolean flip) {
        if (sheet == null) return;
        Rect src = sheetCell(sheet, cols, rows, col, row);
        if (flip) {
            canvas.save();
            canvas.scale(-1f, 1f, dst.centerX(), dst.centerY());
            canvas.drawBitmap(sheet, src, dst, bitmapPaint);
            canvas.restore();
        } else {
            canvas.drawBitmap(sheet, src, dst, bitmapPaint);
        }
    }

    private void drawPlatforms(Canvas canvas) {
        for (Platform p : platforms) {
            if (p.rect.right < cameraX - 80f || p.rect.left > cameraX + VW + 80f) continue;
            if (tileSheet == null) {
                paint.setColor(Color.rgb(42, 70, 78));
                canvas.drawRect(p.rect, paint);
                continue;
            }
            float tile = 94f;
            if (p.floating) {
                // Plataforma flutuante esticada com leve repeticao central.
                Rect src = sheetCell(tileSheet, 8, 4, 6, p.area);
                float h = Math.max(64f, p.rect.height() + 34f);
                canvas.drawBitmap(tileSheet, src,
                        new RectF(p.rect.left - 8f, p.rect.top - 10f, p.rect.right + 8f, p.rect.top - 10f + h),
                        bitmapPaint);
            } else {
                for (float y = p.rect.top; y < p.rect.bottom; y += tile) {
                    boolean topRow = y == p.rect.top;
                    for (float x = p.rect.left; x < p.rect.right; x += tile) {
                        int col = 4;
                        if (topRow) {
                            if (x == p.rect.left) col = 0;
                            else if (x + tile >= p.rect.right - 2f) col = 2;
                            else col = 1;
                        }
                        Rect src = sheetCell(tileSheet, 8, 4, col, p.area);
                        float overlap = 2f;
                        canvas.drawBitmap(tileSheet, src,
                                new RectF(x - overlap, y - (topRow ? 12f : 0f),
                                        Math.min(p.rect.right, x + tile) + overlap, y + tile + overlap),
                                bitmapPaint);
                    }
                }
            }
            // Brilho fino na superficie para leitura de gameplay.
            paint.setColor(Color.argb(72, 255, 255, 255));
            canvas.drawRect(p.rect.left, p.rect.top, p.rect.right, p.rect.top + 3f, paint);
        }
    }

    private void drawProps(Canvas canvas) {
        for (int area = 0; area < 4; area++) {
            float o = area * AREA_W;
            if (o + AREA_W < cameraX - 100f || o > cameraX + VW + 100f) continue;
            // Banco checkpoint.
            drawSheetSprite(canvas, enemySheet, 6, 4, 4, area,
                    new RectF(benchX(area) - 92f, 486f, benchX(area) + 92f, 626f), false);
            if (checkpointArea == area) {
                paint.setColor(Color.argb(90, 255, 214, 92));
                canvas.drawCircle(benchX(area), 500f + (float) Math.sin(animTime * 3f) * 6f, 18f, paint);
            }
            // Decoracao da area.
            drawSheetSprite(canvas, enemySheet, 6, 4, 2, area,
                    new RectF(o + 610f, 430f, o + 760f, 620f), false);
            drawSheetSprite(canvas, enemySheet, 6, 4, 3, area,
                    new RectF(o + 1880f, 452f, o + 2050f, 622f), false);
            drawSheetSprite(canvas, enemySheet, 6, 4, 2, area,
                    new RectF(o + 2500f, 438f, o + 2640f, 618f), true);
            // Fragmento.
            if (!fragments[area]) {
                float fx = fragmentX(area), fy = fragmentY(area);
                paint.setColor(Color.argb(78, 255, 214, 92));
                canvas.drawCircle(fx, fy, 58f + (float) Math.sin(animTime * 4f) * 7f, paint);
                drawSheetSprite(canvas, enemySheet, 6, 4, 5, area,
                        new RectF(fx - 42f, fy - 58f, fx + 42f, fy + 58f), false);
            }
        }
    }

    private void drawGate(Canvas canvas) {
        float gateX = WORLD_W - 430f;
        if (gateX > cameraX + VW + 200f) return;
        float lift = gateOpenAmount * 250f;
        drawSheetSprite(canvas, enemySheet, 6, 4, 2, 3,
                new RectF(gateX - 30f, 372f - lift, gateX + 190f, 622f - lift), false);
        paint.setColor(Color.argb(120, 255, 214, 92));
        canvas.drawCircle(gateX + 80f, 470f - lift, 16f + fragmentCount() * 3f, paint);
        drawText(canvas, fragmentCount() + "/4", gateX + 80f, 350f - lift, 30f, Color.WHITE, Paint.Align.CENTER, true);
    }

    private void drawEnemies(Canvas canvas) {
        for (Enemy e : enemies) {
            if (!e.alive || e.x + e.w < cameraX - 80f || e.x > cameraX + VW + 80f) continue;
            float bob = e.flying ? (float) Math.sin(e.phase * 1.7f) * 5f : 0f;
            float squash = e.flashTimer > 0f ? 0.92f : 1f;
            RectF dst = new RectF(e.x - 28f, e.y - 34f + bob,
                    e.x + e.w + 28f, e.y + e.h + 12f + bob);
            float cx = dst.centerX(), cy = dst.centerY();
            dst.left = cx + (dst.left - cx) * squash;
            dst.right = cx + (dst.right - cx) * squash;
            drawSheetSprite(canvas, enemySheet, 6, 4, e.type, e.area, dst, e.vx < 0f);
            if (e.flashTimer > 0f) {
                paint.setColor(Color.argb(110, 255, 255, 255));
                canvas.drawOval(new RectF(e.x, e.y, e.x + e.w, e.y + e.h), paint);
            }
            if (e.hp < 3) {
                paint.setColor(Color.argb(150, 0, 0, 0));
                canvas.drawRoundRect(new RectF(e.x, e.y - 18f, e.x + e.w, e.y - 9f), 5f, 5f, paint);
                paint.setColor(AREA_ACCENT[e.area]);
                canvas.drawRoundRect(new RectF(e.x, e.y - 18f, e.x + e.w * e.hp / 3f, e.y - 9f), 5f, 5f, paint);
            }
        }
    }

    private void drawPlayer(Canvas canvas) {
        if (invulnTimer > 0f && ((int) (animTime * 14f) % 2 == 0) && hurtTimer > 0f) {
            bitmapPaint.setAlpha(120);
        }
        int row, col;
        if (attackTimer > 0f) {
            row = 3;
            col = Math.min(3, (int) ((0.30f - attackTimer) / 0.30f * 4f));
        } else if (dashTimer > 0f) {
            row = 2; col = 5;
        } else if (!onGround) {
            row = 2;
            col = vy < -260f ? 1 : (vy < 180f ? 2 : 3);
        } else if (Math.abs(vx) > 42f) {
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
        paint.setColor(Color.argb(90, 0, 0, 0));
        canvas.drawOval(new RectF(px - 8f, py + ph - 8f, px + pw + 8f, py + ph + 10f), paint);
        drawSheetSprite(canvas, naraSheet, 6, 4, col, row, dst, facing < 0);
        bitmapPaint.setAlpha(255);
    }

    private void drawParticles(Canvas canvas, float cam) {
        for (Particle p : particles) {
            float a = clamp(p.life / p.maxLife, 0f, 1f);
            paint.setColor(Color.argb((int) (210f * a), Color.red(p.color), Color.green(p.color), Color.blue(p.color)));
            canvas.drawCircle(p.x - cam, p.y, p.size * a + 0.6f, paint);
        }
    }

    private void drawHud(Canvas canvas) {
        // Vida.
        for (int i = 0; i < maxHealth; i++) {
            float x = 34f + i * 42f;
            paint.setColor(i < health ? Color.rgb(255, 92, 118) : Color.argb(90, 255, 255, 255));
            drawHeart(canvas, x, 34f, 17f);
        }
        // Fragmentos.
        for (int i = 0; i < 4; i++) {
            float x = 34f + i * 44f;
            if (fragments[i]) {
                drawSheetSprite(canvas, enemySheet, 6, 4, 5, i,
                        new RectF(x, 70f, x + 34f, 116f), false);
            } else {
                paint.setColor(Color.argb(80, 255, 255, 255));
                android.graphics.Path path = new android.graphics.Path();
                path.moveTo(x + 17f, 72f); path.lineTo(x + 32f, 94f);
                path.lineTo(x + 17f, 116f); path.lineTo(x + 2f, 94f); path.close();
                canvas.drawPath(path, paint);
            }
        }
        // Mini-mapa.
        float mapX = 872f, mapY = 28f, mapW = 300f;
        paint.setColor(Color.argb(128, 4, 12, 22));
        canvas.drawRoundRect(new RectF(mapX, mapY, mapX + mapW, mapY + 42f), 14f, 14f, paint);
        for (int i = 0; i < 4; i++) {
            paint.setColor(Color.argb(i == currentArea ? 230 : 110,
                    Color.red(AREA_ACCENT[i]), Color.green(AREA_ACCENT[i]), Color.blue(AREA_ACCENT[i])));
            canvas.drawRoundRect(new RectF(mapX + 8f + i * (mapW / 4f), mapY + 10f,
                    mapX - 8f + (i + 1) * (mapW / 4f), mapY + 32f), 8f, 8f, paint);
        }
        float dotX = mapX + clamp(px / WORLD_W, 0f, 1f) * mapW;
        paint.setColor(Color.WHITE);
        canvas.drawCircle(dotX, mapY + 21f, 7f, paint);
        paint.setColor(Color.rgb(255, 214, 92));
        canvas.drawCircle(dotX, mapY + 21f, 4f, paint);

        if (areaBannerTimer > 0f) {
            float alpha = clamp(areaBannerTimer / 0.7f, 0f, 1f);
            int a = (int) (255f * Math.min(1f, alpha));
            drawText(canvas, AREA_NAMES[currentArea], VW / 2f, 118f, 48f,
                    Color.argb(a, 255, 255, 255), Paint.Align.CENTER, true);
            drawText(canvas, AREA_SUBS[currentArea], VW / 2f, 154f, 24f,
                    Color.argb(a, 230, 240, 245), Paint.Align.CENTER, false);
            paint.setColor(Color.argb(a, Color.red(AREA_ACCENT[currentArea]),
                    Color.green(AREA_ACCENT[currentArea]), Color.blue(AREA_ACCENT[currentArea])));
            canvas.drawRect(VW / 2f - 150f, 168f, VW / 2f + 150f, 172f, paint);
        }
        if (messageTimer > 0f) {
            paint.setColor(Color.argb(150, 4, 12, 22));
            canvas.drawRoundRect(new RectF(340f, 638f, 940f, 690f), 18f, 18f, paint);
            drawText(canvas, message, VW / 2f, 672f, 25f, Color.WHITE, Paint.Align.CENTER, true);
        }
    }

    private void drawHeart(Canvas canvas, float cx, float cy, float s) {
        android.graphics.Path path = new android.graphics.Path();
        path.moveTo(cx, cy + s);
        path.cubicTo(cx - s * 1.5f, cy - s * 0.2f, cx - s * 0.7f, cy - s * 1.25f, cx, cy - s * 0.45f);
        path.cubicTo(cx + s * 0.7f, cy - s * 1.25f, cx + s * 1.5f, cy - s * 0.2f, cx, cy + s);
        canvas.drawPath(path, paint);
    }

    private void drawControls(Canvas canvas) {
        drawControlButton(canvas, btnLeft, "left");
        drawControlButton(canvas, btnRight, "right");
        drawControlButton(canvas, btnJump, "jump");
        drawControlButton(canvas, btnAttack, "attack");
        drawControlButton(canvas, btnDash, "dash");
        paint.setColor(Color.argb(105, 4, 12, 22));
        canvas.drawRoundRect(btnPause, 14f, 14f, paint);
        paint.setColor(Color.WHITE);
        canvas.drawRect(btnPause.left + 17f, btnPause.top + 14f, btnPause.left + 23f, btnPause.bottom - 14f, paint);
        canvas.drawRect(btnPause.left + 30f, btnPause.top + 14f, btnPause.left + 36f, btnPause.bottom - 14f, paint);
    }

    private void drawControlButton(Canvas canvas, RectF r, String name) {
        boolean held = buttonHeld(name);
        paint.setColor(held ? Color.argb(170, 255, 214, 92) : Color.argb(92, 4, 12, 22));
        canvas.drawCircle(r.centerX(), r.centerY(), r.width() / 2f, paint);
        paint.setColor(Color.argb(190, 255, 255, 255));
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(3f);
        canvas.drawCircle(r.centerX(), r.centerY(), r.width() / 2f - 2f, paint);
        paint.setStyle(Paint.Style.FILL);
        float cx = r.centerX(), cy = r.centerY();
        paint.setColor(Color.WHITE);
        android.graphics.Path path = new android.graphics.Path();
        if ("left".equals(name)) {
            path.moveTo(cx + 18, cy - 24); path.lineTo(cx - 20, cy); path.lineTo(cx + 18, cy + 24); path.close();
            canvas.drawPath(path, paint);
        } else if ("right".equals(name)) {
            path.moveTo(cx - 18, cy - 24); path.lineTo(cx + 20, cy); path.lineTo(cx - 18, cy + 24); path.close();
            canvas.drawPath(path, paint);
        } else if ("jump".equals(name)) {
            path.moveTo(cx - 24, cy + 18); path.lineTo(cx, cy - 24); path.lineTo(cx + 24, cy + 18); path.close();
            canvas.drawPath(path, paint);
            drawText(canvas, "PULAR", cx, cy + 40f, 17f, Color.WHITE, Paint.Align.CENTER, true);
        } else if ("attack".equals(name)) {
            paint.setStrokeWidth(8f);
            paint.setStyle(Paint.Style.STROKE);
            canvas.drawLine(cx - 22, cy + 24, cx + 24, cy - 26, paint);
            canvas.drawLine(cx - 8, cy + 8, cx + 8, cy + 24, paint);
            paint.setStyle(Paint.Style.FILL);
            drawText(canvas, "ATACAR", cx, cy + 42f, 16f, Color.WHITE, Paint.Align.CENTER, true);
        } else if ("dash".equals(name)) {
            drawText(canvas, ">>", cx, cy + 8f, 38f, Color.WHITE, Paint.Align.CENTER, true);
            drawText(canvas, "DASH", cx, cy + 40f, 17f, Color.WHITE, Paint.Align.CENTER, true);
        }
    }

    private void drawButton(Canvas canvas, RectF r, String label, boolean primary) {
        paint.setColor(primary ? Color.rgb(14, 116, 112) : Color.argb(170, 4, 18, 30));
        canvas.drawRoundRect(r, 22f, 22f, paint);
        paint.setColor(Color.rgb(255, 214, 92));
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(3f);
        canvas.drawRoundRect(r, 22f, 22f, paint);
        paint.setStyle(Paint.Style.FILL);
        drawText(canvas, label, r.centerX(), r.centerY() + 11f, 30f, Color.WHITE, Paint.Align.CENTER, true);
    }

    private void drawTitle(Canvas canvas) {
        paint.setColor(Color.argb(72, 2, 8, 16));
        canvas.drawRect(0, 0, VW, VH, paint);
        drawSheetSprite(canvas, naraSheet, 6, 4, 0, 0,
                new RectF(120f, 210f, 430f, 560f), false);
        drawText(canvas, "LUMENFALL", 760f, 205f, 86f, Color.WHITE, Paint.Align.CENTER, true);
        drawText(canvas, "explore. lute. acenda a luz.", 760f, 252f, 29f,
                Color.rgb(255, 214, 92), Paint.Align.CENTER, false);
        drawText(canvas, "4 areas  •  parallax  •  fragmentos de luz", 760f, 302f, 24f,
                Color.rgb(220, 240, 245), Paint.Align.CENTER, false);
        drawText(canvas, "Touch: mover, pular 2x, atacar e dash", 760f, 348f, 23f,
                Color.rgb(220, 240, 245), Paint.Align.CENTER, false);
        drawText(canvas, "Teclado: setas/AD, espaco, J e K", 760f, 382f, 23f,
                Color.rgb(220, 240, 245), Paint.Align.CENTER, false);
        if (hasSave()) {
            drawButton(canvas, btnContinue, "CONTINUAR", true);
            drawButton(canvas, btnNewGame, "NOVO JOGO", false);
        } else {
            drawButton(canvas, btnContinue, "JOGAR", true);
        }
        drawText(canvas, "por Joao • @b13_coringadas", 760f, 700f, 20f,
                Color.argb(210, 255, 255, 255), Paint.Align.CENTER, false);
    }

    private void drawPause(Canvas canvas) {
        paint.setColor(Color.argb(168, 2, 8, 16));
        canvas.drawRect(0, 0, VW, VH, paint);
        drawText(canvas, "PAUSADO", VW / 2f, 250f, 58f, Color.WHITE, Paint.Align.CENTER, true);
        drawButton(canvas, btnResume, "CONTINUAR", true);
        drawButton(canvas, btnRestart, "VOLTAR AO CHECKPOINT", false);
    }

    private void drawVictory(Canvas canvas) {
        paint.setColor(Color.argb(150, 2, 8, 16));
        canvas.drawRect(0, 0, VW, VH, paint);
        drawSheetSprite(canvas, naraSheet, 6, 4, 5, 3,
                new RectF(510f, 92f, 770f, 390f), false);
        drawText(canvas, "A LUZ VOLTOU", VW / 2f, 462f, 58f, Color.WHITE, Paint.Align.CENTER, true);
        int seconds = (int) elapsed;
        drawText(canvas, "Tempo: " + (seconds / 60) + "m " + (seconds % 60) + "s  •  Fragmentos: 4/4",
                VW / 2f, 508f, 27f, Color.rgb(255, 214, 92), Paint.Align.CENTER, false);
        drawButton(canvas, btnResume, "JOGAR DE NOVO", true);
    }

    private void drawText(Canvas canvas, String text, float x, float y, float size,
                          int color, Paint.Align align, boolean bold) {
        textPaint.setTextSize(size);
        textPaint.setColor(color);
        textPaint.setTextAlign(align);
        textPaint.setFakeBoldText(bold);
        textPaint.setShadowLayer(5f, 0f, 2f, Color.argb(180, 0, 0, 0));
        canvas.drawText(text, x, y, textPaint);
        textPaint.clearShadowLayer();
    }

    // ---------------- Entrada ----------------

    private float toVirtualX(float x) { return (x - offsetX) / scale; }
    private float toVirtualY(float y) { return (y - offsetY) / scale; }

    private String buttonAt(float x, float y) {
        if (btnLeft.contains(x, y)) return "left";
        if (btnRight.contains(x, y)) return "right";
        if (btnJump.contains(x, y)) return "jump";
        if (btnAttack.contains(x, y)) return "attack";
        if (btnDash.contains(x, y)) return "dash";
        if (btnPause.contains(x, y)) return "pause";
        return null;
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        int index = event.getActionIndex();
        int pointerId = event.getPointerId(index);
        float x = toVirtualX(event.getX(index));
        float y = toVirtualY(event.getY(index));

        if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_POINTER_DOWN) {
            if (state == State.TITLE) {
                if (btnContinue.contains(x, y)) {
                    if (hasSave()) continueGame(); else newGame();
                } else if (hasSave() && btnNewGame.contains(x, y)) {
                    newGame();
                }
                return true;
            }
            if (state == State.PAUSED) {
                if (btnResume.contains(x, y)) state = State.PLAYING;
                else if (btnRestart.contains(x, y)) {
                    resetPlayerToCheckpoint(true);
                    state = State.PLAYING;
                }
                return true;
            }
            if (state == State.VICTORY) {
                if (btnResume.contains(x, y)) newGame();
                return true;
            }
            String button = buttonAt(x, y);
            if (button != null) {
                touchButtons.put(pointerId, button);
                if ("jump".equals(button)) pressJump();
                else if ("attack".equals(button)) pressAttack();
                else if ("dash".equals(button)) pressDash();
                else if ("pause".equals(button)) state = State.PAUSED;
            }
            return true;
        }
        if (action == MotionEvent.ACTION_MOVE) {
            for (int i = 0; i < event.getPointerCount(); i++) {
                int id = event.getPointerId(i);
                String old = touchButtons.get(id);
                if ("left".equals(old) || "right".equals(old)) {
                    String now = buttonAt(toVirtualX(event.getX(i)), toVirtualY(event.getY(i)));
                    if ("left".equals(now) || "right".equals(now)) touchButtons.put(id, now);
                    else touchButtons.remove(id);
                }
            }
            return true;
        }
        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP
                || action == MotionEvent.ACTION_CANCEL) {
            touchButtons.remove(pointerId);
            if (action == MotionEvent.ACTION_CANCEL) touchButtons.clear();
            return true;
        }
        return true;
    }

    @Override
    public boolean onKeyDown(int keyCode, KeyEvent event) {
        if (keyCode == KeyEvent.KEYCODE_DPAD_LEFT || keyCode == KeyEvent.KEYCODE_A) keyLeft = true;
        else if (keyCode == KeyEvent.KEYCODE_DPAD_RIGHT || keyCode == KeyEvent.KEYCODE_D) keyRight = true;
        else if (event.getRepeatCount() == 0) {
            if (keyCode == KeyEvent.KEYCODE_DPAD_UP || keyCode == KeyEvent.KEYCODE_W
                    || keyCode == KeyEvent.KEYCODE_SPACE || keyCode == KeyEvent.KEYCODE_BUTTON_A) {
                if (state == State.TITLE) { if (hasSave()) continueGame(); else newGame(); }
                else pressJump();
            } else if (keyCode == KeyEvent.KEYCODE_J || keyCode == KeyEvent.KEYCODE_X
                    || keyCode == KeyEvent.KEYCODE_BUTTON_X) {
                pressAttack();
            } else if (keyCode == KeyEvent.KEYCODE_K || keyCode == KeyEvent.KEYCODE_SHIFT_LEFT
                    || keyCode == KeyEvent.KEYCODE_BUTTON_B) {
                pressDash();
            } else if (keyCode == KeyEvent.KEYCODE_P || keyCode == KeyEvent.KEYCODE_ESCAPE) {
                if (state == State.PLAYING) state = State.PAUSED;
                else if (state == State.PAUSED) state = State.PLAYING;
            }
        }
        return true;
    }

    @Override
    public boolean onKeyUp(int keyCode, KeyEvent event) {
        if (keyCode == KeyEvent.KEYCODE_DPAD_LEFT || keyCode == KeyEvent.KEYCODE_A) keyLeft = false;
        if (keyCode == KeyEvent.KEYCODE_DPAD_RIGHT || keyCode == KeyEvent.KEYCODE_D) keyRight = false;
        return true;
    }
}

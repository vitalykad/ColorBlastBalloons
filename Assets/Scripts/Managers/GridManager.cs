// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Managers/GridManager.cs                         │
// │                                                                      │
// │ ДОБАВИТЬ НА: пустой GameObject «GridManager» на сцене               │
// │                                                                      │
// │ НАСТРОЙКА В ИНСПЕКТОРЕ:                                              │
// │   Grid Origin     — пустой GameObject в левом верхнем углу сетки   │
// │   Ball Prefab     — Assets/Prefabs/BallPrefab.prefab                │
// │   Block Prefab    — Assets/Prefabs/BlockPrefab.prefab               │
// │   Ball World Size — размер шарика в мировых юнитах                  │
// │   Ball Spacing    — отступ между шариками                           │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public class GridManager : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("References")]
    [SerializeField] private Transform  _gridOrigin;
    [SerializeField] private GameObject _ballPrefab;
    [SerializeField] private GameObject _blockPrefab;

    [Header("Grid Sizing")]
    [SerializeField] private float _ballWorldSize = 1f;
    [SerializeField] private float _ballSpacing   = 0.05f;

    [Header("Debug")]
    [SerializeField] private bool _debugLog = false;

    // ─────────────────────────────────────────
    // СОБЫТИЯ
    // ─────────────────────────────────────────
    public event System.Action<List<BallCell>>      OnGroupDestroyed;
    public event System.Action<int, int, BoostType> OnBoostSpawn;
    public event System.Action                      OnGravityComplete;
    /// <summary>Звёздочка целевого шарика долетела до иконки цели. Аргумент — colorIndex.</summary>
    public event System.Action<int>                 OnTargetStarArrived;
    /// <summary>Птичка вылетела за верхний край экрана — засчитывается в цель «птички».</summary>
    public event System.Action                      OnBirdFreed;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private BallCell[,]            _grid;
    private int                    _cols;
    private int                    _rows;
    private LevelData              _levelData;
    private GameConfig             _config;
    private GravityDirection       _gravity;
    private IndestructibleFillMode _fillMode;

    private bool _isAnimating = false;
    private bool _skipRefill  = false;
    private int  _flyingStarsInFlight = 0;
    private System.Func<int, Vector3> _getGoalPos; // мировая позиция иконки цели (из GameManager при игле)
    private int _levelToken;

    // ── Туман: клетки поля, где шарики серые и недоступны (см. LevelData.fogMask) ──
    private bool[,]       _fog;
    private bool[,]       _fogVisual;   // что нарисовано (снимается с задержкой волны, логика — сразу)
    private SpriteRenderer _fogSr;       // текущая масса тумана — одна текстура на всё поле
    private Texture2D      _fogTex;
    private readonly List<(SpriteRenderer sr, Texture2D tex, float t0)> _fogFading = new List<(SpriteRenderer, Texture2D, float)>();
    private bool           _fogDirty;
    private float          _fogLastBuild = -1f;
    private Vector3        _fogBasePos;
    internal const int     FogPx     = 32;   // пикселей текстуры на клетку
    private const int      FogMargin = 2;    // клеток вокруг поля: клубы у края поля выходят за него круглыми
    private const float    FogFadeTime = 0.3f;

    /// <summary>Клетка в тумане: шарик в ней серый, в группы не входит, не красится и не лопается.</summary>
    public bool IsFogged(int col, int row) => _fog != null && InBounds(col, row) && _fog[col, row];                       // растёт при каждом Init — отсекает колбэки прошлого уровня

    public bool  IsAnimating    => _isAnimating;
    public bool  HasFlyingStars => _flyingStarsInFlight > 0;
    public int   Columns       => _cols;
    public int   Rows          => _rows;
    public float BallWorldSize => _ballWorldSize;
    public float Step          => _ballWorldSize + _ballSpacing;

    public void SetSkipRefill(bool skip) => _skipRefill = skip;

    // ─────────────────────────────────────────
    // ИНИЦИАЛИЗАЦИЯ
    // ─────────────────────────────────────────

    public void Init(LevelData levelData, HashSet<int> targetColorIndices)
    {
        _levelData  = levelData;
        _config     = GameConfig.Instance;
        _gravity    = levelData.GetGravity(_config);
        _fillMode   = levelData.GetFillMode(_config);
        _skipRefill = false;

        _cols = levelData.columns > 0 ? levelData.columns : _config.targetColumns;
        _rows = levelData.rows    > 0 ? levelData.rows    : _config.rows;

        _levelToken++;
        // Уровень могли перезапустить посреди анимации (рестарт, отладочные стрелки) — гасим старые корутины,
        // иначе гравитация прошлого уровня продолжит работать на новом поле
        StopAllCoroutines();
        _isAnimating = false;
        ClearGrid();
        BuildGrid(targetColorIndices);

        if (_debugLog)
            Debug.Log($"[GridManager] Init {_cols}×{_rows} gravity={_gravity} fill={_fillMode}");
    }

    private void ClearGrid()
    {
        if (_gridOrigin != null)
            foreach (Transform child in _gridOrigin)
                Destroy(child.gameObject);
        _grid = new BallCell[_cols, _rows];
    }

    private void BuildGrid(HashSet<int> targetColorIndices)
    {
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            int code = _levelData.GetCell(c, r);
            var cell = BallCell.FromCode(code);

            if ((cell.IsBall || cell.IsBoost) && targetColorIndices != null &&
                targetColorIndices.Contains(cell.colorIndex))
                cell.isTarget = true;

            _grid[c, r] = cell;
            SpawnView(cell, c, r);
        }
        BuildFog();
    }

    // ─────────────────────────────────────────
    // ТУМАН
    // ─────────────────────────────────────────

    private void BuildFog()
    {
        _fog       = new bool[_cols, _rows];
        _fogVisual = new bool[_cols, _rows];
        DestroyFogVisuals();
        bool any = false;
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            if (!_levelData.IsFogged(c, r)) continue;
            _fog[c, r] = _fogVisual[c, r] = true;
            any = true;
        }
        if (!any) return;
        RebuildFogVisual(crossfade: false);
        RefreshFogTint();
    }

    private void DestroyFogVisuals()
    {
        if (_fogSr != null) Destroy(_fogSr.gameObject);
        if (_fogTex != null) Destroy(_fogTex);
        foreach (var f in _fogFading) { if (f.sr != null) Destroy(f.sr.gameObject); if (f.tex != null) Destroy(f.tex); }
        _fogFading.Clear();
        _fogSr = null; _fogTex = null; _fogDirty = false;
    }

    /// <summary>
    /// Перерисовать массу тумана по _fogVisual. Новая картинка встаёт снизу, старая плавно гаснет поверх —
    /// туман «тает» там, где его сняли, а остальная гряда не дёргается.
    /// </summary>
    private void RebuildFogVisual(bool crossfade)
    {
        _fogLastBuild = Time.time;
        _fogDirty = false;
        if (crossfade && _fogSr != null) { _fogSr.sortingOrder = 5; _fogFading.Add((_fogSr, _fogTex, Time.time)); }
        else if (_fogSr != null) { Destroy(_fogSr.gameObject); Destroy(_fogTex); }
        _fogSr = null; _fogTex = null;

        bool any = false;
        foreach (bool f in _fogVisual) if (f) { any = true; break; }
        if (!any) return;

        _fogTex = MakeFogTexture();
        var go = new GameObject("Fog");
        go.transform.SetParent(_gridOrigin, false);
        float step = Step;
        float ppu  = FogPx / step;
        _fogBasePos = (_gridOrigin != null ? _gridOrigin.position : Vector3.zero) +
            new Vector3(_ballWorldSize * 0.5f + (_cols * 0.5f - 0.5f) * step,
                        -(_ballWorldSize * 0.5f + (_rows * 0.5f - 0.5f) * step), -0.05f);
        go.transform.position = _fogBasePos;
        float ls = _gridOrigin != null ? _gridOrigin.lossyScale.x : 1f;
        go.transform.localScale = Vector3.one / Mathf.Max(0.0001f, ls);
        _fogSr = go.AddComponent<SpriteRenderer>();
        _fogSr.sprite = Sprite.Create(_fogTex, new Rect(0, 0, _fogTex.width, _fogTex.height), new Vector2(0.5f, 0.5f), ppu);
        _fogSr.sortingOrder = 4; // поверх шариков (0..1), под эффектами (20)
    }

    /// <summary>Туман чуть колышется; снятые куски тают; перерисовка — не чаще раза в 0.08 с (волна снимает клетки по очереди).</summary>
    private void Update()
    {
        if (_fogDirty && Time.time - _fogLastBuild > 0.08f) RebuildFogVisual(crossfade: true);

        for (int i = _fogFading.Count - 1; i >= 0; i--)
        {
            var f = _fogFading[i];
            float p = (Time.time - f.t0) / FogFadeTime;
            if (f.sr == null || p >= 1f)
            {
                if (f.sr != null) Destroy(f.sr.gameObject);
                if (f.tex != null) Destroy(f.tex);
                _fogFading.RemoveAt(i);
                continue;
            }
            f.sr.color = new Color(1f, 1f, 1f, 1f - p * p);
        }

        if (_fogSr != null)
        {
            float tm = Time.time;
            _fogSr.transform.position = _fogBasePos +
                new Vector3(Mathf.Sin(tm * 0.31f) * Step * 0.03f, Mathf.Sin(tm * 0.47f) * Step * 0.025f, 0f);
        }
    }

    /// <summary>Шарики в туманных клетках — серые (без звёздочки цели), остальные — обычные.</summary>
    private void RefreshFogTint()
    {
        if (_fog == null) return;
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            var cell = _grid[c, r];
            if (cell?.view == null) continue;
            cell.view.SetFogged(_fog[c, r] && (cell.IsBall || cell.IsBoost));
        }
    }

    /// <summary>Снять туман с клетки навсегда: логика — сразу, картинка — когда до клетки дойдёт волна.</summary>
    private void RevealFog(int col, int row, float delay)
    {
        if (!IsFogged(col, row)) return;
        _fog[col, row] = false;
        StartCoroutine(FogRevealRoutine(col, row, delay, _levelToken));
    }

    private IEnumerator FogRevealRoutine(int col, int row, float delay, int token)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        if (token != _levelToken || _fogVisual == null) yield break;
        var cell = InBounds(col, row) ? _grid[col, row] : null;
        if (cell?.view != null && !IsFogged(col, row)) cell.view.SetFogged(false);
        if (_config.bombVfxEnabled) BoostVfx.Instance.PlayFogPuff(CellWorldPos(col, row), _ballWorldSize);
        _fogVisual[col, row] = false;
        _fogDirty = true;
    }

    /// <summary>Перекраска группы снимает туман с соседних клеток (4 стороны).</summary>
    private void RevealFogAround(List<(int col, int row)> group, Dictionary<(int, int), int> dist, float stepDelay)
    {
        if (_fog == null) return;
        foreach (var (c, r) in group)
        {
            int d = dist != null && dist.TryGetValue((c, r), out int dv) ? dv : 0;
            foreach (var (nc, nr) in new[] { (c - 1, r), (c + 1, r), (c, r - 1), (c, r + 1) })
                if (IsFogged(nc, nr)) RevealFog(nc, nr, (d + 1) * stepDelay);
        }
    }

    private static float FogHash(int a, int b, int c)
    {
        uint h = (uint)(a * 374761393 + b * 668265263 + c * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
    }

    /// <summary>Сглаживание квадратным окном радиуса rad (бегущая сумма) — по строкам и по столбцам.</summary>
    internal static void FogBoxBlur(float[] src, float[] dst, float[] tmp, int w, int h, int rad)
    {
        float inv = 1f / (2 * rad + 1);
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            float sum = 0f;
            for (int k = -rad; k <= rad; k++) sum += src[row + Mathf.Clamp(k, 0, w - 1)];
            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = sum * inv;
                sum += src[row + Mathf.Min(x + rad + 1, w - 1)] - src[row + Mathf.Max(x - rad, 0)];
            }
        }
        for (int x = 0; x < w; x++)
        {
            float sum = 0f;
            for (int k = -rad; k <= rad; k++) sum += tmp[Mathf.Clamp(k, 0, h - 1) * w + x];
            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = sum * inv;
                sum += tmp[Mathf.Min(y + rad + 1, h - 1) * w + x] - tmp[Mathf.Max(y - rad, 0) * w + x];
            }
        }
    }

    /// <summary>
    /// Туман — облака в стиле облаков панели целей: в каждой туманной клетке базовый клуб (шарик гарантированно
    /// закрыт) + через одну-две клетки клубы разного размера. Клубы приплюснутые почти одной высоты (плоский верх, спад к краю) и сливаются
    /// в одну массу без швов (максимум высот), масса слегка выпуклая к середине, освещение считается по сглаженной поверхности — внутри большие мягкие облака, а не россыпь шариков;
    /// силуэт — по несглаженной: край чёткий и круглый. Свет сверху-слева, голубая тень снизу, светлая кромка.
    /// У края тумана клубы мелкие (силуэт идёт по клеткам), в открытые клетки заходят не дальше 0.12 клетки.
    /// </summary>
    private Texture2D MakeFogTexture()
    {
        int W = (_cols + 2 * FogMargin) * FogPx, H = (_rows + 2 * FogMargin) * FogPx, N = W * H;
        float cell = FogPx;
        int seed = _levelData != null ? _levelData.levelNumber : 0;

        var open = new List<(int c, int r)>();
        for (int c = 0; c < _cols; c++)
            for (int r = 0; r < _rows; r++)
                if (!_fogVisual[c, r]) open.Add((c, r));

        var acc = new float[N];
        void AddPuff(int c, int r, float jit, float r0, int salt)
        {
            float rad = r0 + (salt == 0 ? 0f : 0.1f) * FogHash(c, r, seed * 7 + 2 + salt);
            float ux = c + 0.5f + jit * (2f * FogHash(c, r, seed * 7 + salt) - 1f);     // центр в клетках, x вправо
            float uy = r + 0.5f + jit * (2f * FogHash(c, r, seed * 7 + 1 + salt) - 1f); // y вниз (строки)
            foreach (var (oc, or) in open)
            {
                float ddx = Mathf.Max(Mathf.Abs(ux - (oc + 0.5f)) - 0.5f, 0f);
                float ddy = Mathf.Max(Mathf.Abs(uy - (or + 0.5f)) - 0.5f, 0f);
                rad = Mathf.Min(rad, Mathf.Sqrt(ddx * ddx + ddy * ddy) + 0.12f);
            }
            if (salt == 0) rad = Mathf.Max(rad, 0.54f);   // базовый клуб всегда закрывает свой шарик
            else if (rad < 0.5f) return;                  // доп. клуб у края сжат слишком сильно — не ставим
            rad *= cell;
            float cx = (FogMargin + ux) * cell, cy = (FogMargin + _rows - uy) * cell;
            int x0 = Mathf.Max(0, (int)(cx - rad)), x1 = Mathf.Min(W - 1, (int)(cx + rad) + 1);
            int y0 = Mathf.Max(0, (int)(cy - rad)), y1 = Mathf.Min(H - 1, (int)(cy + rad) + 1);
            float invR2 = 1f / (rad * rad);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                float dd2 = (dx * dx + dy * dy) * invR2;
                if (dd2 >= 1f) continue;
                float prof = Mathf.Pow(1f - dd2 * dd2 * dd2, 1f / 6f);          // приплюснутый клуб: плоский верх, спад у края
                int i = y * W + x;
                acc[i] = Mathf.Max(acc[i], prof * (0.32f * cell + 0.10f * rad)); // плоские верхи почти одной высоты — без заметных швов
            }
        }

        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            if (!_fogVisual[c, r]) continue;
            AddPuff(c, r, 0.06f, 0.74f, 0);                                       // базовый клуб клетки
            if (FogHash(c, r, seed * 13 + 4) < 0.65f)                              // клубы разного размера (0.62–1.22) через
                AddPuff(c, r, 0.38f, 0.62f + 0.5f * FogHash(c, r, seed * 17 + 6), 5); // одну-две клетки, центры смещены
        }

        return ShadeFogHeights(acc, W, H);
    }

    /// <summary>
    /// Освещение тумана по полю высот (пиксели, FogPx на клетку): масса слегка выпуклая к середине, свет по сглаженной
    /// поверхности, силуэт по несглаженной. Общая для тумана на поле и облачков эффекта снятия — вид одинаковый.
    /// </summary>
    internal static Texture2D ShadeFogHeights(float[] acc, int W, int H)
    {
        int N = W * H; float cell = FogPx;
        var h  = new float[N];
        var cov = new float[N]; var inward = new float[N]; var tmp0 = new float[N];
        for (int i = 0; i < N; i++) cov[i] = acc[i] > 0f ? 1f : 0f;
        FogBoxBlur(cov, inward, tmp0, W, H, FogPx / 2);   // насколько точка глубоко в массе (0..1)
        FogBoxBlur(inward, inward, tmp0, W, H, FogPx / 2);
        for (int i = 0; i < N; i++) h[i] = acc[i] * (0.55f + 0.45f * inward[i]); // масса слегка выпуклая к середине
        var hs = new float[N]; var ao = new float[N]; var tmp = new float[N];
        FogBoxBlur(h, hs, tmp, W, H, 4);                 // освещение — по сглаженной поверхности
        FogBoxBlur(hs, ao, tmp, W, H, FogPx / 3);
        FogBoxBlur(ao, ao, tmp, W, H, FogPx / 3);

        Vector3 L  = new Vector3(-0.45f, 0.65f, 0.62f).normalized; // свет сверху-слева (y вверх)
        Vector3 Hh = (L + Vector3.forward).normalized;
        var dark = new Vector3(0.58f, 0.72f, 0.89f);
        var rimC = new Vector3(0.80f, 0.90f, 0.99f);
        const float bump = 2.6f;
        var px = new Color32[N];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            int i = y * W + x;
            float a = Mathf.Clamp01(h[i] / 1.5f); // чёткий сглаженный край
            if (a <= 0f) { px[i] = new Color32(255, 255, 255, 0); continue; }
            float gx = (hs[y * W + Mathf.Min(x + 1, W - 1)] - hs[y * W + Mathf.Max(x - 1, 0)]) * 0.5f;
            float gy = (hs[Mathf.Min(y + 1, H - 1) * W + x] - hs[Mathf.Max(y - 1, 0) * W + x]) * 0.5f;
            Vector3 n = new Vector3(-gx * bump, -gy * bump, 1f).normalized;
            float lam   = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(n, L) * 0.5f + 0.5f), 1.15f);
            float occ   = Mathf.Clamp01(1f - Mathf.Max(0f, ao[i] - hs[i]) / (cell * 0.3f));
            float shade = Mathf.Clamp01(lam * (0.6f + 0.4f * occ) * 1.08f);
            Vector3 col = Vector3.Lerp(dark, Vector3.one, shade);
            col = Vector3.Lerp(col, Vector3.one, Mathf.Pow(Mathf.Clamp01(Vector3.Dot(n, Hh)), 16f) * 0.25f);
            float rim = (1f - Mathf.Clamp01(h[i] / (cell * 0.15f))) * Mathf.Clamp01(-n.y * 2f + 0.2f);
            col = Vector3.Lerp(col, rimC, rim * 0.6f);
            px[i] = new Color32((byte)(Mathf.Clamp01(col.x) * 255f), (byte)(Mathf.Clamp01(col.y) * 255f),
                                (byte)(Mathf.Clamp01(col.z) * 255f), (byte)(a * 255f));
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    /// <summary>
    /// Маленькое облачко для эффекта снятия тумана — тем же рисованием, что и туман (FogPx на клетку), чтобы
    /// облачка выглядели кусочками тумана. variant: 0 — один клуб, 1 — два, 2 — три. Размер текстуры 2×2 клетки.
    /// </summary>
    internal static Texture2D MakeFogPuffTexture(int variant)
    {
        int W = FogPx * 2, H = FogPx * 2; float cell = FogPx;
        var acc = new float[W * H];
        void Lump(float ux, float uy, float r)   // центр и радиус в клетках от центра текстуры (y вверх)
        {
            float cx = W * 0.5f + ux * cell, cy = H * 0.5f + uy * cell, rad = r * cell, invR2 = 1f / (rad * rad);
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy, dd2 = (dx * dx + dy * dy) * invR2;
                if (dd2 >= 1f) continue;
                float prof = Mathf.Pow(1f - dd2 * dd2 * dd2, 1f / 6f);
                int i = y * W + x;
                acc[i] = Mathf.Max(acc[i], prof * (0.32f * cell + 0.10f * rad));
            }
        }
        switch (variant)
        {
            case 0: Lump(0f, 0f, 0.55f); break;
            case 1: Lump(-0.18f, 0.05f, 0.5f); Lump(0.32f, -0.08f, 0.38f); break;
            default: Lump(0f, 0.12f, 0.48f); Lump(-0.4f, -0.1f, 0.36f); Lump(0.4f, -0.12f, 0.4f); break;
        }
        return ShadeFogHeights(acc, W, H);
    }

    // ─────────────────────────────────────────
    // FLOOD-FILL
    // ─────────────────────────────────────────

    public List<(int col, int row)> FloodFill(int col, int row)
    {
        var result = new List<(int, int)>();
        if (!InBounds(col, row)) return result;

        var origin = _grid[col, row];
        if (!origin.IsFloodFillable || IsFogged(col, row)) return result;

        var visited = new bool[_cols, _rows];
        var queue   = new Queue<(int, int)>();
        queue.Enqueue((col, row));
        visited[col, row] = true;

        while (queue.Count > 0)
        {
            var (c, r) = queue.Dequeue();
            result.Add((c, r));
            TryEnqueue(c-1, r, origin, visited, queue);
            TryEnqueue(c+1, r, origin, visited, queue);
            TryEnqueue(c, r-1, origin, visited, queue);
            TryEnqueue(c, r+1, origin, visited, queue);
        }
        return result;
    }

    private void TryEnqueue(int c, int r, BallCell origin,
                             bool[,] visited, Queue<(int,int)> queue)
    {
        if (!InBounds(c, r) || visited[c, r]) return;
        var n = _grid[c, r];
        if (n == null || n.IsIndestructible || n.IsEmpty || IsFogged(c, r)) return;
        if (!n.SameColor(origin)) return;
        visited[c, r] = true;
        queue.Enqueue((c, r));
    }

    // ─────────────────────────────────────────
    // МЕХАНИКА КРАСКИ
    // ─────────────────────────────────────────

    public int ApplyPaint(int col, int row, int newColorIndex,
                          HashSet<int> targetColorIndices)
    {
        var group = FloodFill(col, row);
        if (group.Count == 0) return 0;

        // BFS-волна: считаем расстояние каждой ячейки от точки клика
        var groupSet = new HashSet<(int, int)>(group);
        var dist     = new Dictionary<(int, int), int> { [(col, row)] = 0 };
        var bfsQ     = new Queue<(int, int)>();
        bfsQ.Enqueue((col, row));

        while (bfsQ.Count > 0)
        {
            var (c, r) = bfsQ.Dequeue();
            int d = dist[(c, r)];
            foreach (var nb in new[] { (c-1,r),(c+1,r),(c,r-1),(c,r+1) })
            {
                if (groupSet.Contains(nb) && !dist.ContainsKey(nb))
                {
                    dist[nb] = d + 1;
                    bfsQ.Enqueue(nb);
                }
            }
        }

        float stepDelay    = _config.paintWaveStepDelay;
        var   activationMode = _config.boostActivationMode;

        // Запоминаем бусты ДО того как конвертируем их в шарики
        // originalColor нужен для PaintSameColor — цвет меняется в paint-loop ниже
        var pendingBoosts = new List<(int c, int r, BoostType type, int boostDist, int originalColor)>();
        foreach (var (c, r) in group)
        {
            var cell = _grid[c, r];
            if (cell == null || !cell.IsBoost) continue;
            bool activate = activationMode == BoostActivationMode.GroupRepaint
                         || (activationMode == BoostActivationMode.DirectClick && c == col && r == row);
            if (!activate) continue;
            int bd = dist.TryGetValue((c, r), out int d) ? d : 0;
            pendingBoosts.Add((c, r, cell.boostType, bd, cell.colorIndex));
        }

        // Красим группу: бусты конвертируем в шарики прямо здесь
        var painted = new HashSet<(int, int)>(group);
        foreach (var (c, r) in group)
        {
            var cell = _grid[c, r];
            if (cell == null || cell.IsIndestructible || (!cell.IsBall && !cell.IsBoost)) continue;
            if (cell.IsBoost) { cell.cellType = CellType.Ball; cell.boostType = BoostType.None; }
            cell.colorIndex = newColorIndex;
            cell.isTarget   = targetColorIndices != null && targetColorIndices.Contains(newColorIndex);
            float delay = dist.TryGetValue((c, r), out int dv) ? dv * stepDelay : 0f;
            cell.view?.PlayPaintWave(newColorIndex, delay, cell.isTarget);
        }

        // Туман с клеток, соседних с перекрашенной группой, уходит навсегда
        RevealFogAround(group, dist, stepDelay);

        // Продолжаем волну в зону действия каждого буста
        foreach (var (bCol, bRow, boostType, boostDist, origColor) in pendingBoosts)
        {
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBoost(boostType);
            PaintBoostArea(boostType, bCol, bRow, boostDist, origColor, newColorIndex, targetColorIndices, painted, stepDelay);
        }

        return group.Count;
    }

    // ─────────────────────────────────────────
    // МЕХАНИКА ИГОЛКИ
    // ─────────────────────────────────────────

    /// <param name="getGoalPos">Опционально: функция colorIndex → мировая позиция иконки цели.
    /// Используется для анимации полёта звёздочки.</param>
    public void ApplyNeedle(int col, int row, HashSet<int> targetColorIndices,
                             System.Func<int, Vector3> getGoalPos = null)
    {
        if (_isAnimating) return;
        if (getGoalPos != null) _getGoalPos = getGoalPos; // нужен и птичкам, вылетающим после этой иглы

        var group = FloodFill(col, row);
        group.RemoveAll(cr =>
        {
            var cell = _grid[cr.col, cr.row];
            return cell == null || !cell.IsDestructible;
        });
        if (group.Count == 0) return;

        _isAnimating = true;

        // Копируем данные ДО удаления
        var destroyedCells = new List<BallCell>();
        foreach (var (c, r) in group)
        {
            var cell = _grid[c, r];
            destroyedCells.Add(new BallCell(cell.cellType, cell.colorIndex, cell.boostType)
                { isTarget = cell.isTarget });
        }

        // Детерминированно: читаем следующий тип из предрассчитанной в редакторе очереди уровня
        // (LevelData.boostSpawnQueues), а не бросаем кубик в рантайме.
        BoostType boostToSpawn = _levelData.DequeueBoostType(group.Count, _levelData.levelNumber, _config);
        // Буст всегда появляется в клетке клика. Птичку под ним он не запрёт: новый буст
        // птичка проходит насквозь (см. BallCell.freshBoost, LetBirdsPassFreshBoosts).
        int bc = col, br = row;
        // Резервный цвет, если не найдётся сосед подходящего цвета (см. GetBoostColorFromNeighbors)
        int fallbackColorIndex = destroyedCells[0].colorIndex;

        // BFS-расстояния от точки клика по группе — для волнового эффекта взрыва
        var groupSet = new HashSet<(int, int)>(group);
        var dist     = new Dictionary<(int, int), int> { [(col, row)] = 0 };
        var bfsQ     = new Queue<(int, int)>();
        bfsQ.Enqueue((col, row));
        while (bfsQ.Count > 0)
        {
            var (c, r) = bfsQ.Dequeue();
            int d = dist[(c, r)];
            foreach (var nb in new[] { (c-1,r),(c+1,r),(c,r-1),(c,r+1) })
            {
                if (groupSet.Contains(nb) && !dist.ContainsKey(nb))
                {
                    dist[nb] = d + 1;
                    bfsQ.Enqueue(nb);
                }
            }
        }
        float stepDelay = _config.paintWaveStepDelay;

        // Лопнутая группа тоже разгоняет туман с соседних клеток
        RevealFogAround(group, dist, stepDelay);

        // Быстрый lookup (col,row) → destroyedCell для передачи isTarget/colorIndex в PlayDestroy
        var cellByPos = new Dictionary<(int, int), BallCell>();
        for (int i = 0; i < group.Count; i++)
            cellByPos[(group[i].col, group[i].row)] = destroyedCells[i];

        // Дедупликация view — сохраняем isTarget, colorIndex и задержку первой ячейки view
        var seenViews      = new HashSet<BallView>();
        var viewsToDestroy = new List<(BallView view, bool isTarget, int colorIndex, float delay)>();

        foreach (var (c, r) in group)
        {
            var view = _grid[c, r].view;
            if (view != null && seenViews.Add(view))
            {
                var dc    = cellByPos[(c, r)];
                float del = dist.TryGetValue((c, r), out int dv) ? dv * stepDelay : 0f;
                viewsToDestroy.Add((view, dc.isTarget, dc.colorIndex, del));
            }
            _grid[c, r] = BallCell.Empty();
        }

        if (viewsToDestroy.Count == 0)
        {
            AfterDestroy(destroyedCells, boostToSpawn, bc, br, fallbackColorIndex, targetColorIndices);
            return;
        }

        int pending = viewsToDestroy.Count;
        foreach (var (view, isTarget, colorIndex, delay) in viewsToDestroy)
        {
            bool flyingStar    = isTarget && getGoalPos != null;
            int  capturedColor = colorIndex;
            float capturedDelay = delay;

            if (flyingStar) _flyingStarsInFlight++;

            view.PlayDestroy(
                onComplete:      () => { if (--pending == 0) AfterDestroy(destroyedCells, boostToSpawn, bc, br, fallbackColorIndex, targetColorIndices); },
                isTarget:        flyingStar,
                starWorldTarget: flyingStar ? getGoalPos(capturedColor) : default,
                onStarArrived:   flyingStar ? () => {
                    _flyingStarsInFlight--;
                    OnTargetStarArrived?.Invoke(capturedColor);
                } : null,
                delay:           capturedDelay
            );
        }
    }

    /// <summary>
    /// Порядок предметов секции/столбца сверху вниз (как они встанут после всплытия): птичка, стоящая
    /// сразу под НОВЫМ бустом, проходит его насквозь — меняется с ним местами (может пройти несколько
    /// новых бустов подряд). Шарики и старые бусты птичку держат.
    /// </summary>
    private static void LetBirdsPassFreshBoosts<T>(List<T> items, System.Func<T, BallCell> cellOf)
    {
        for (int i = 1; i < items.Count; i++)
        {
            int j = i;
            while (j > 0 && cellOf(items[j]).IsBird && cellOf(items[j - 1]).IsBoost && cellOf(items[j - 1]).freshBoost)
            {
                (items[j - 1], items[j]) = (items[j], items[j - 1]);
                j--;
            }
        }
    }

    private void ClearFreshBoosts()
    {
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
            if (_grid[c, r] != null) _grid[c, r].freshBoost = false;
    }

    private void AfterDestroy(List<BallCell> destroyed, BoostType boostToSpawn,
                               int bc, int br, int fallbackColorIndex, HashSet<int> targetColorIndices)
    {
        OnGroupDestroyed?.Invoke(destroyed);
        if (boostToSpawn != BoostType.None)
        {
            // К этому моменту вся уничтоженная группа уже очищена из _grid (Empty),
            // поэтому сканирование соседей даёт реальную «итоговую» картину, а не старые цвета группы.
            int boostColorIndex = GetBoostColorFromNeighbors(bc, br, fallbackColorIndex);
            SpawnBoostAt(bc, br, boostToSpawn, boostColorIndex, targetColorIndices);
            OnBoostSpawn?.Invoke(bc, br, boostToSpawn);
        }
        StartCoroutine(ApplyGravityAndRefill(targetColorIndices));
    }

    /// <summary>
    /// Цвет для нового буста: цвет шарика СНИЗУ по той же колонке — первый шарик/буст ниже,
    /// пропуская опустевшие клетки и птичек (если под местом взрыва птичка — берём шарик под ней).
    /// Снизу шарики есть почти всегда; если всё же нет (нижняя строка / блок снизу), запасной
    /// вариант — шарик сверху, затем сосед справа, слева, затем цвет уничтоженной группы.
    /// </summary>
    private int GetBoostColorFromNeighbors(int col, int row, int fallbackColorIndex)
    {
        for (int r = row + 1; r < _rows; r++)
        {
            var cell = _grid[col, r];
            if (cell == null) break;
            if (cell.IsIndestructible && _fillMode != IndestructibleFillMode.FlowThrough) break;
            if (cell.IsBall || cell.IsBoost) return cell.colorIndex;
            // Empty / птичка / блок в FlowThrough — смотрим ниже
        }

        for (int r = row - 1; r >= 0; r--)
        {
            var cell = _grid[col, r];
            if (cell == null || cell.IsIndestructible) break;
            if (cell.IsBall || cell.IsBoost) return cell.colorIndex;
            // Empty — поднимаемся выше в поисках следующего реального шарика
        }

        if (InBounds(col + 1, row))
        {
            var right = _grid[col + 1, row];
            if (right != null && (right.IsBall || right.IsBoost)) return right.colorIndex;
        }
        if (InBounds(col - 1, row))
        {
            var left = _grid[col - 1, row];
            if (left != null && (left.IsBall || left.IsBoost)) return left.colorIndex;
        }

        return fallbackColorIndex;
    }

    /// <summary>Помещает буст-ячейку в сетку и создаёт её визуал. Вызывается после уничтожения большой группы иголкой.</summary>
    private void SpawnBoostAt(int col, int row, BoostType boostType, int colorIndex, HashSet<int> targetColorIndices)
    {
        if (!InBounds(col, row) || _grid[col, row] == null || !_grid[col, row].IsEmpty)
        {
            Debug.LogWarning($"[GridManager] Не удалось заспавнить буст {boostType} в ({col},{row}) — ячейка занята.");
            return;
        }

        var boostCell = BallCell.Boost(boostType);
        boostCell.colorIndex = colorIndex;
        boostCell.isTarget   = targetColorIndices != null && targetColorIndices.Contains(colorIndex);
        boostCell.freshBoost = true; // птичка под ним пройдёт насквозь при ближайшем всплытии
        _grid[col, row] = boostCell;
        SpawnView(boostCell, col, row);
    }

    // ─────────────────────────────────────────
    // АКТИВАЦИЯ БУСТОВ
    // ─────────────────────────────────────────

    /// <summary>
    /// Продолжает волну покраски в зону действия буста.
    /// Задержка каждой ячейки = (расстояние до буста + расстояние от буста до ячейки) × stepDelay,
    /// поэтому волна плавно перетекает из группы в зону буста без разрыва.
    /// </summary>
    private void PaintBoostArea(BoostType boostType, int bCol, int bRow, int boostDist,
                                 int originalColor, int newColorIndex, HashSet<int> targetColorIndices,
                                 HashSet<(int, int)> painted, float stepDelay)
    {
        IEnumerable<(int c, int r, int d)> AffectedCells()
        {
            switch (boostType)
            {
                case BoostType.Bomb:
                    for (int dc = -1; dc <= 1; dc++)
                    for (int dr = -1; dr <= 1; dr++)
                        if (dc != 0 || dr != 0)
                            yield return (bCol + dc, bRow + dr, 1);
                    // Расширение радиуса: ещё по одной клетке вверх/вниз/влево/вправо (итого «ромб» из 12 клеток)
                    yield return (bCol,     bRow + 2, 2);
                    yield return (bCol,     bRow - 2, 2);
                    yield return (bCol - 2, bRow,     2);
                    yield return (bCol + 2, bRow,     2);
                    break;

                case BoostType.PaintRow:
                    for (int c = 0; c < _cols; c++)
                        yield return (c, bRow, Mathf.Abs(c - bCol));
                    break;

                case BoostType.PaintColumn:
                    for (int r = 0; r < _rows; r++)
                        yield return (bCol, r, Mathf.Abs(r - bRow));
                    break;

                case BoostType.PaintCross:
                    for (int c = 0; c < _cols; c++)
                        yield return (c, bRow, Mathf.Abs(c - bCol));
                    for (int r = 0; r < _rows; r++)
                        if (r != bRow) yield return (bCol, r, Mathf.Abs(r - bRow));
                    break;

                case BoostType.PaintDiagonal:
                    // Обе диагонали до краёв поля; расстояние волны = шаг по диагонали
                    int maxK = Mathf.Max(_cols, _rows);
                    for (int k = 1; k < maxK; k++)
                    {
                        yield return (bCol + k, bRow + k, k);
                        yield return (bCol - k, bRow - k, k);
                        yield return (bCol + k, bRow - k, k);
                        yield return (bCol - k, bRow + k, k);
                    }
                    break;

                case BoostType.PaintSameColor:
                    for (int c = 0; c < _cols; c++)
                    for (int r = 0; r < _rows; r++)
                    {
                        var cell = _grid[c, r];
                        if (cell == null || (!cell.IsBall && !cell.IsBoost)) continue;
                        if (cell.colorIndex != originalColor) continue;
                        yield return (c, r, Mathf.Abs(c - bCol) + Mathf.Abs(r - bRow));
                    }
                    break;
            }
        }

        // Эффект взрыва — в момент, когда волна краски доходит до самой бомбы
        if (boostType == BoostType.Bomb && _config.bombVfxEnabled)
        {
            var bombView = _grid[bCol, bRow]?.view;
            Color col = bombView != null ? bombView.ResolveColor(newColorIndex) : Color.white;
            BoostVfx.Instance.PlayBomb(CellWorldPos(bCol, bRow), col, 2f * Step, _ballWorldSize,
                                       boostDist * stepDelay);
        }

        // Эффекты строки / столбца / всего цвета
        bool otherVfx = boostType != BoostType.Bomb && _config.boostVfxEnabled;
        Color vfxColor = Color.white;
        List<(Vector3 pos, float delay)> sameColorTargets = null;
        if (otherVfx)
        {
            var bv = _grid[bCol, bRow]?.view;
            if (bv != null) vfxColor = bv.ResolveColor(newColorIndex);
            float boostDelay = boostDist * stepDelay;
            float speed      = stepDelay > 0.0001f ? Step / stepDelay : 1000f;

            if (boostType == BoostType.PaintRow)
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(0, bRow), CellWorldPos(_cols - 1, bRow),
                                           vfxColor, speed, _ballWorldSize, boostDelay);
            else if (boostType == BoostType.PaintColumn)
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(bCol, 0), CellWorldPos(bCol, _rows - 1),
                                           vfxColor, speed, _ballWorldSize, boostDelay);
            else if (boostType == BoostType.PaintCross)
            {
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(0, bRow), CellWorldPos(_cols - 1, bRow),
                                           vfxColor, speed, _ballWorldSize, boostDelay);
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(bCol, 0), CellWorldPos(bCol, _rows - 1),
                                           vfxColor, speed, _ballWorldSize, boostDelay);
            }
            else if (boostType == BoostType.PaintDiagonal)
            {
                // Концы каждой диагонали — последние клетки внутри поля
                (int, int) DiagEnd(int dc, int dr)
                {
                    int k = 0;
                    while (InBounds(bCol + (k + 1) * dc, bRow + (k + 1) * dr)) k++;
                    return (bCol + k * dc, bRow + k * dr);
                }
                float diagSpeed = speed * 1.41421f; // за шаг волны — клетка по диагонали
                var (a1c, a1r) = DiagEnd(-1, -1); var (b1c, b1r) = DiagEnd(1, 1);
                var (a2c, a2r) = DiagEnd(-1, 1);  var (b2c, b2r) = DiagEnd(1, -1);
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(a1c, a1r), CellWorldPos(b1c, b1r),
                                           vfxColor, diagSpeed, _ballWorldSize, boostDelay);
                BoostVfx.Instance.PlayLine(CellWorldPos(bCol, bRow), CellWorldPos(a2c, a2r), CellWorldPos(b2c, b2r),
                                           vfxColor, diagSpeed, _ballWorldSize, boostDelay);
            }
            else if (boostType == BoostType.PaintSameColor)
                sameColorTargets = new List<(Vector3, float)>();
        }

        foreach (var (c, r, distFromBoost) in AffectedCells())
        {
            if (!InBounds(c, r) || painted.Contains((c, r))) continue;
            // Буст разгоняет туман во всей своей зоне (шарики в ней дальше перекрашиваются как обычно)
            if (IsFogged(c, r)) RevealFog(c, r, (boostDist + distFromBoost) * stepDelay);
            var cell = _grid[c, r];
            if (cell == null || cell.IsEmpty || cell.IsBird) continue; // птичек бусты не трогают

            // Бомба превращает блок-преграду в обычный шарик цвета краски
            if (cell.IsIndestructible)
            {
                if (boostType != BoostType.Bomb) continue;
                painted.Add((c, r));
                ConvertBlockToBall(cell, c, r, newColorIndex, targetColorIndices,
                                   (boostDist + distFromBoost) * stepDelay);
                continue;
            }

            painted.Add((c, r));
            if (cell.IsBoost) { cell.cellType = CellType.Ball; cell.boostType = BoostType.None; }
            cell.colorIndex = newColorIndex;
            cell.isTarget   = targetColorIndices != null && targetColorIndices.Contains(newColorIndex);
            float delay     = (boostDist + distFromBoost) * stepDelay;
            cell.view?.PlayPaintWave(newColorIndex, delay, cell.isTarget);

            if (otherVfx)
            {
                if (sameColorTargets != null) sameColorTargets.Add((CellWorldPos(c, r), delay));
                BoostVfx.Instance.PlayCellBurst(CellWorldPos(c, r), vfxColor, _ballWorldSize, delay);
            }
        }

        if (sameColorTargets != null)
            BoostVfx.Instance.PlaySameColor(CellWorldPos(bCol, bRow), sameColorTargets, vfxColor,
                                            _ballWorldSize, boostDist * stepDelay);
    }

    // ─────────────────────────────────────────
    // ГРАВИТАЦИЯ + ПОПОЛНЕНИЕ — диспетчер
    // ─────────────────────────────────────────

    private IEnumerator ApplyGravityAndRefill(HashSet<int> targetColorIndices)
    {
        yield return GravityPass(targetColorIndices);

        // Птички, поднявшиеся до верхней строки, улетают за экран; на их место всплывает
        // остальное — повторяем, пока на верхней строке не останется птичек.
        while (ReleaseBirdsAtTop())
            yield return GravityPass(targetColorIndices);

        ClearFreshBoosts(); // дальше новый буст — обычный: птичек больше не пропускает

        _isAnimating = false;
        OnGravityComplete?.Invoke();
    }

    private IEnumerator GravityPass(HashSet<int> targetColorIndices)
    {
        if (_fillMode == IndestructibleFillMode.FlowThrough)
            yield return FlowThroughPass(targetColorIndices);
        else
            yield return StandardPass(targetColorIndices);
        RefreshFogTint();
    }

    /// <summary>Строка, с которой птичка улетает: верхняя (птички летят только вверх).</summary>
    private int BirdExitRow => 0;

    /// <summary>
    /// Все птички в верхней строке улетают: ячейка освобождается сразу (данные), а визуал
    /// улетает за верх экрана; цель засчитывается, когда птичка скрылась (OnBirdFreed).
    /// Пока птичка летит, она учитывается как «летящая звезда» — проигрыш не наступит раньше времени.
    /// </summary>
    private bool ReleaseBirdsAtTop()
    {
        if (_skipRefill) return false; // уровень уже выигран
        bool any = false;
        int row = BirdExitRow;
        for (int c = 0; c < _cols; c++)
        {
            var cell = _grid[c, row];
            if (cell == null || !cell.IsBird) continue;
            any = true;
            _grid[c, row] = BallCell.Empty();

            var view = cell.view;
            _flyingStarsInFlight++;
            if (view == null) { _flyingStarsInFlight--; OnBirdFreed?.Invoke(); continue; }

            // Летит в иконку цели «птички» (GoalPanel); если её нет — zero, птичка улетит за верх экрана
            Vector3 goal = _getGoalPos != null ? _getGoalPos(GameConfig.GOAL_BIRD) : Vector3.zero;
            int token = _levelToken;
            view.PlayBirdFlyAway(goal, _ballWorldSize, () =>
            {
                if (view != null) Destroy(view.gameObject);
                _flyingStarsInFlight--;
                if (token != _levelToken) return; // уровень перезапущен, пока птичка летела — не засчитываем
                OnBirdFreed?.Invoke();
            });
        }
        return any;
    }

    // ═════════════════════════════════════════
    // СТАНДАРТНЫЙ РЕЖИМ (SplitColumn / LeaveGaps)
    // ═════════════════════════════════════════

    private IEnumerator StandardPass(HashSet<int> targetColorIndices)
    {
        // 1. Уплотнение: собираем движения существующих шариков
        var moves = new List<FallMove>();
        for (int c = 0; c < _cols; c++)
        {
            var sections = GetColumnSections(c);
            foreach (var (s, e) in sections)
                CollectFallsInSection(c, s, e, moves);
        }

        // 2. Запоминаем стартовые позиции view ДО переноса данных
        var allStart = CaptureMoveStartPositions(moves);

        // 3. Переносим данные в гриде
        ApplyMovesToGrid(moves);

        var allMoves = new List<FallMove>(moves);

        // 4. Спавним новые шарики ДО начала анимации.
        //    Каждый шарик помещается на расстоянии (emptyRows.Count * step) от своей
        //    целевой ячейки — так все новые шарики в секции проходят одинаковый путь
        //    и при движении с одной скоростью прибывают одновременно (стопкой).
        if (!_skipRefill)
        {
            float step = Step;
            for (int c = 0; c < _cols; c++)
            {
                var sections = GetColumnSections(c);
                foreach (var (secStart, secEnd) in sections)
                {
                    var emptyRows = CollectEmptyRows(c, secStart, secEnd);

                    // LeaveGaps: не пополняем клетку, непосредственно примыкающую к блоку
                    // (локальная «дырка» у препятствия) — остальная секция пополняется как обычно.
                    if (_fillMode == IndestructibleFillMode.LeaveGaps)
                        emptyRows = ExcludeRowsAdjacentToBlock(c, secStart, secEnd, emptyRows);

                    if (emptyRows.Count == 0) continue;

                    float offset = step * emptyRows.Count;

                    for (int i = 0; i < emptyRows.Count; i++)
                    {
                        int emptyRow = emptyRows[i];
                        var newCell  = MakeNewCell(c, targetColorIndices);
                        _grid[c, emptyRow] = newCell;
                        var view = SpawnView(newCell, c, emptyRow);
                        if (view == null) continue;

                        Vector3 targetPos = CellWorldPos(c, emptyRow);
                        Vector3 spawnPos  = _gravity == GravityDirection.Down
                            ? targetPos + Vector3.up   * offset
                            : targetPos + Vector3.down * offset;

                        view.SetPosition(spawnPos);
                        allMoves.Add(new FallMove(c, emptyRow, c, emptyRow, newCell));
                        allStart[view] = spawnPos;
                    }
                }
            }
        }

        // 5. Все шарики (существующие + новые) движутся одновременно с одной скоростью
        if (allMoves.Count > 0)
            yield return AnimateFlowThrough(allMoves, allStart);
    }

    private void CollectFallsInSection(int col, int rowA, int rowB, List<FallMove> moves)
    {
        if (_gravity == GravityDirection.Down)
        {
            var balls = new List<(int row, BallCell cell)>();
            for (int r = rowB; r >= rowA; r--)
            {
                var cell = _grid[col, r];
                if (!cell.IsEmpty && !cell.IsIndestructible)
                    balls.Add((r, cell));
            }
            int target = rowB;
            foreach (var (origRow, cell) in balls)
            {
                if (origRow != target)
                    moves.Add(new FallMove(col, origRow, col, target, cell));
                target--;
            }
        }
        else
        {
            var balls = new List<(int row, BallCell cell)>();
            for (int r = rowA; r <= rowB; r++)
            {
                var cell = _grid[col, r];
                if (!cell.IsEmpty && !cell.IsIndestructible)
                    balls.Add((r, cell));
            }
            LetBirdsPassFreshBoosts(balls, x => x.cell);
            int target = rowA;
            foreach (var (origRow, cell) in balls)
            {
                if (origRow != target)
                    moves.Add(new FallMove(col, origRow, col, target, cell));
                target++;
            }
        }
    }

    // ═════════════════════════════════════════
    // FLOWTHROUGH РЕЖИМ
    // ═════════════════════════════════════════

    /// <summary>
    /// FlowThrough: шарики снизу поднимаются сквозь блок на пустые места.
    ///
    /// Алгоритм единого движения:
    /// 1. Считаем сколько пустых мест в каждом столбце.
    /// 2. Спавним новые шарики прямо снизу экрана (уже в гриде, но невидимы).
    /// 3. Все шарики уплотняются — данные переносятся в гриде.
    /// 4. Все view (старые + новые) одновременно анимируются в новые позиции.
    ///    Длительность анимации = расстояние / скорость (у каждого своя).
    /// </summary>
    private IEnumerator FlowThroughPass(HashSet<int> targetColorIndices)
    {
        // ── Шаг 1: уплотняем существующие шарики ──────────────────────────
        // Сначала двигаем только то что уже есть на экране.
        // Это даст нам финальное состояние грида и покажет где пустые места.

        var existingMoves = CollectFlowThroughMoves();
        var existingStart = CaptureMoveStartPositions(existingMoves);
        ApplyMovesToGrid(existingMoves);

        // ── Шаг 2: спавним новые шарики в пустые места ─────────────────────
        // После уплотнения пустые места сосредоточены у "дальнего" края:
        // Up   → пустоты снизу (большой row, маленький Y)
        // Down → пустоты сверху (малый row, большой Y)
        // Спавним новые шарики ЗА экраном с той же стороны откуда они "приходят".

        if (!_skipRefill)
        {
            for (int c = 0; c < _cols; c++)
            {
                float step = Step;

                if (_gravity == GravityDirection.Up)
                {
                    // Считаем сколько пустых ячеек снизу
                    int emptyCount = 0;
                    for (int r = _rows - 1; r >= 0; r--)
                    {
                        var cell = _grid[c, r];
                        if (cell.IsIndestructible) continue;
                        if (!cell.IsEmpty) break;
                        emptyCount++;
                    }
                    float offset = step * emptyCount;

                    for (int r = _rows - 1; r >= 0; r--)
                    {
                        var cell = _grid[c, r];
                        if (cell.IsIndestructible) continue;
                        if (!cell.IsEmpty) break;

                        var newCell = MakeNewCell(c, targetColorIndices);
                        _grid[c, r] = newCell;

                        var view = SpawnView(newCell, c, r);
                        if (view != null)
                        {
                            // Каждый шарик на одинаковом расстоянии от своей цели,
                            // поэтому все проходят один путь и не пересекаются
                            Vector3 targetPos = CellWorldPos(c, r);
                            view.SetPosition(new Vector3(targetPos.x, targetPos.y - offset, 0f));
                        }
                    }
                }
                else // Down
                {
                    int emptyCount = 0;
                    for (int r = 0; r < _rows; r++)
                    {
                        var cell = _grid[c, r];
                        if (cell.IsIndestructible) continue;
                        if (!cell.IsEmpty) break;
                        emptyCount++;
                    }
                    float offset = step * emptyCount;

                    for (int r = 0; r < _rows; r++)
                    {
                        var cell = _grid[c, r];
                        if (cell.IsIndestructible) continue;
                        if (!cell.IsEmpty) break;

                        var newCell = MakeNewCell(c, targetColorIndices);
                        _grid[c, r] = newCell;

                        var view = SpawnView(newCell, c, r);
                        if (view != null)
                        {
                            Vector3 targetPos = CellWorldPos(c, r);
                            view.SetPosition(new Vector3(targetPos.x, targetPos.y + offset, 0f));
                        }
                    }
                }
            }
        }

        // ── Шаг 3: запоминаем стартовые позиции ВСЕХ view ─────────────────
        // Старые шарики — из existingStart (позиции до уплотнения)
        // Новые шарики  — уже стоят за экраном, их позиция = view.transform.position

        // Строим итоговый список всех движений включая новые шарики
        // Новые шарики нужно двигать от позиции за экраном до позиции в сетке.
        // Для этого добавляем их в список вручную:
        var allMoves = new List<FallMove>(existingMoves);
        var allStart = new Dictionary<BallView, Vector3>(existingStart);

        // Добавляем новые шарики — их view стоит за экраном, target = CellWorldPos
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            var cell = _grid[c, r];
            if (cell == null || cell.IsEmpty || cell.IsIndestructible) continue;
            if (cell.view == null) continue;

            // Если view уже есть в allStart — это старый шарик, пропускаем
            if (allStart.ContainsKey(cell.view)) continue;

            // Это новый шарик — добавляем движение от текущей позиции (за экраном) к ячейке
            Vector3 currentPos = cell.view.transform.position;
            Vector3 targetPos  = CellWorldPos(c, r);

            // Только если реально нужно двигаться
            if (Vector3.Distance(currentPos, targetPos) > 0.01f)
            {
                allMoves.Add(new FallMove(c, r, c, r, cell));
                allStart[cell.view] = currentPos;
            }
        }

        if (allMoves.Count == 0) yield break;

        // ── Шаг 4: анимируем всё одновременно ─────────────────────────────
        yield return AnimateFlowThrough(allMoves, allStart, checkBlocks: true);
    }

    /// <summary>Собрать движения FlowThrough — уплотнение игнорируя блоки.</summary>
    private List<FallMove> CollectFlowThroughMoves()
    {
        var moves = new List<FallMove>();

        for (int c = 0; c < _cols; c++)
        {
            if (_gravity == GravityDirection.Down)
            {
                // Уплотняем вниз: собираем снизу вверх, расставляем снизу пропуская блоки
                var balls = new List<(int row, BallCell cell)>();
                for (int r = _rows - 1; r >= 0; r--)
                {
                    var cell = _grid[c, r];
                    if (!cell.IsEmpty && !cell.IsIndestructible)
                        balls.Add((r, cell));
                }
                int idx = 0;
                for (int r = _rows - 1; r >= 0 && idx < balls.Count; r--)
                {
                    if (_grid[c, r].IsIndestructible) continue;
                    var (origRow, cell) = balls[idx++];
                    if (origRow != r)
                        moves.Add(new FallMove(c, origRow, c, r, cell));
                }
            }
            else // Up — уплотняем вверх
            {
                var balls = new List<(int row, BallCell cell)>();
                for (int r = 0; r < _rows; r++)
                {
                    var cell = _grid[c, r];
                    if (!cell.IsEmpty && !cell.IsIndestructible)
                        balls.Add((r, cell));
                }
                LetBirdsPassFreshBoosts(balls, x => x.cell);
                int idx = 0;
                for (int r = 0; r < _rows && idx < balls.Count; r++)
                {
                    if (_grid[c, r].IsIndestructible) continue;
                    var (origRow, cell) = balls[idx++];
                    if (origRow != r)
                        moves.Add(new FallMove(c, origRow, c, r, cell));
                }
            }
        }

        return moves;
    }

    /// <summary>
    /// Анимируем FlowThrough — каждый шарик движется со скоростью GameConfig.flowThroughSpeed.
    /// Длительность = расстояние / скорость → все шарики движутся с одинаковой скоростью
    /// но разное время в зависимости от пройденного пути.
    /// Ждём пока ВСЕ завершат движение.
    /// </summary>
    private IEnumerator AnimateFlowThrough(List<FallMove> moves,
                                            Dictionary<BallView, Vector3> startPositions,
                                            bool checkBlocks = false)
    {
        if (moves.Count == 0) yield break;

        int  pending  = 0;
        bool done     = false;
        float speed   = Mathf.Max(_config.flowThroughSpeed, 0.1f);

        foreach (var m in moves)
        {
            var view = m.cell.view;
            if (view == null) continue;

            Vector3 from = startPositions.TryGetValue(view, out var sp)
                           ? sp : CellWorldPos(m.fromCol, m.fromRow);
            Vector3 to   = CellWorldPos(m.toCol, m.toRow);

            float dist     = Vector3.Distance(from, to);
            float duration = dist / speed;

            if (duration < 0.01f)
            {
                view.SetPosition(to);
                continue;
            }

            Vector2[] blockZones = checkBlocks ? GetBlockZones(m) : null;

            view.SetPosition(from);
            pending++;
            view.PlayMove(to, duration, () => { if (--pending == 0) done = true; }, blockZones);
        }

        if (pending > 0)
            yield return new WaitUntil(() => done);
    }

    /// <summary>
    /// Возвращает Y-зоны блоков (minY, maxY) на пути шарика — по одной зоне на каждый блок.
    /// Зона: от ряда на 1 ниже блока до ряда на 1 выше блока в мировых координатах.
    /// </summary>
    private Vector2[] GetBlockZones(FallMove m)
    {
        int col = m.toCol;
        int minRow, maxRow;

        if (m.fromRow == m.toRow)
        {
            if (_gravity == GravityDirection.Up)
                (minRow, maxRow) = (m.toRow, _rows - 1);
            else
                (minRow, maxRow) = (0, m.toRow);
        }
        else
        {
            minRow = Mathf.Min(m.fromRow, m.toRow);
            maxRow = Mathf.Max(m.fromRow, m.toRow);
        }

        float step = Step;
        var zones = new System.Collections.Generic.List<Vector2>();
        for (int r = minRow; r <= maxRow; r++)
        {
            if (!InBounds(col, r) || !_grid[col, r].IsIndestructible) continue;
            float blockY = CellWorldPos(col, r).y;
            // зона ±1 ряд вокруг блока
            zones.Add(new Vector2(blockY - step, blockY + step));
        }
        return zones.Count > 0 ? zones.ToArray() : null;
    }

    // ═════════════════════════════════════════
    // ОБЩИЕ ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ
    // ═════════════════════════════════════════

    /// <summary>Запомнить позиции view всех шариков которые будут двигаться.</summary>
    private Dictionary<BallView, Vector3> CaptureMoveStartPositions(List<FallMove> moves)
    {
        var dict = new Dictionary<BallView, Vector3>();
        foreach (var m in moves)
        {
            var view = m.cell.view;
            if (view != null && !dict.ContainsKey(view))
                dict[view] = view.transform.position;
        }
        return dict;
    }

    /// <summary>Анимация стандартного падения с фиксированной длительностью.</summary>
    private IEnumerator AnimateMoves(List<FallMove> moves,
                                      Dictionary<BallView, Vector3> startPositions,
                                      float duration)
    {
        int  pending = 0;
        bool done    = false;

        foreach (var m in moves)
        {
            var view = m.cell.view;
            if (view == null) continue;

            Vector3 from = startPositions.TryGetValue(view, out var sp)
                           ? sp : CellWorldPos(m.fromCol, m.fromRow);
            Vector3 to   = CellWorldPos(m.toCol, m.toRow);

            view.SetPosition(from);
            pending++;
            view.PlayMove(to, duration, () => { if (--pending == 0) done = true; });
        }

        if (pending > 0)
            yield return new WaitUntil(() => done);
    }

    private void ApplyMovesToGrid(List<FallMove> moves)
    {
        // Сначала освобождаем исходные позиции (не трогая блоки)
        foreach (var m in moves)
            if (!_grid[m.fromCol, m.fromRow].IsIndestructible)
                _grid[m.fromCol, m.fromRow] = BallCell.Empty();

        // Затем занимаем целевые (не трогая блоки)
        foreach (var m in moves)
            if (!_grid[m.toCol, m.toRow].IsIndestructible)
                _grid[m.toCol, m.toRow] = m.cell;
    }

    private BallCell MakeNewCell(int col, HashSet<int> targetColorIndices)
    {
        int code = _levelData.DequeueRefill(col);
        if (code == -1) code = _config.GetRandomColorIndex();
        var cell = BallCell.FromCode(code);
        if (cell.IsBall && targetColorIndices != null &&
            targetColorIndices.Contains(cell.colorIndex))
            cell.isTarget = true;
        return cell;
    }

    private List<int> CollectEmptyRows(int col, int rowA, int rowB)
    {
        var result = new List<int>();
        if (_gravity == GravityDirection.Down)
        {
            for (int r = rowA; r <= rowB; r++)
            {
                var cell = _grid[col, r];
                if (!cell.IsIndestructible && cell.IsEmpty) result.Add(r);
            }
        }
        else
        {
            for (int r = rowB; r >= rowA; r--)
            {
                var cell = _grid[col, r];
                if (!cell.IsIndestructible && cell.IsEmpty) result.Add(r);
            }
        }
        return result;
    }

    private List<(int start, int end)> GetColumnSections(int col)
    {
        var sections = new List<(int, int)>();
        int secStart = 0;
        for (int r = 0; r < _rows; r++)
        {
            if (_grid[col, r].IsIndestructible)
            {
                if (r > secStart) sections.Add((secStart, r - 1));
                secStart = r + 1;
            }
        }
        if (secStart < _rows) sections.Add((secStart, _rows - 1));
        return sections;
    }

    /// <summary>
    /// Убирает из списка пустых клеток те, что непосредственно примыкают к блоку —
    /// это и есть «дырка» режима LeaveGaps. Не более одной исключённой клетки с каждой
    /// стороны секции (там, где секция реально граничит с блоком), остальное пополняется как обычно.
    /// </summary>
    private List<int> ExcludeRowsAdjacentToBlock(int col, int secStart, int secEnd, List<int> emptyRows)
    {
        bool aboveBlock = secStart > 0         && _grid[col, secStart - 1].IsIndestructible;
        bool belowBlock = secEnd   < _rows - 1 && _grid[col, secEnd   + 1].IsIndestructible;
        if (!aboveBlock && !belowBlock) return emptyRows;

        var result = new List<int>(emptyRows.Count);
        foreach (int r in emptyRows)
        {
            if (aboveBlock && r == secStart) continue;
            if (belowBlock && r == secEnd)   continue;
            result.Add(r);
        }
        return result;
    }

    /// <summary>
    /// Блок-преграда → обычный шарик: меняем данные ячейки и заменяем визуал блока на визуал шарика.
    /// Сетка секций (SplitColumn/FlowThrough) пересчитывается по текущим блокам при каждой гравитации,
    /// так что после превращения колонка просто перестаёт делиться в этом месте.
    /// </summary>
    private void ConvertBlockToBall(BallCell cell, int col, int row, int newColorIndex,
                                    HashSet<int> targetColorIndices, float visualDelay)
    {
        // Данные меняем сразу (логика игры не ждёт анимацию), а визуал блока — когда до него дойдёт волна
        cell.cellType   = CellType.Ball;
        cell.boostType  = BoostType.None;
        cell.colorIndex = newColorIndex;
        cell.isTarget   = targetColorIndices != null && targetColorIndices.Contains(newColorIndex);
        StartCoroutine(SwapBlockViewRoutine(cell, cell.view, visualDelay));
    }

    private IEnumerator SwapBlockViewRoutine(BallCell cell, BallView blockView, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);

        // За время задержки игрок мог уже лопнуть клетку или она могла сдвинуться — ищем её текущее место
        if (cell.view != blockView) yield break;
        int col = -1, row = -1;
        for (int c = 0; c < _cols && col < 0; c++)
        for (int r = 0; r < _rows; r++)
            if (_grid[c, r] == cell) { col = c; row = r; break; }
        if (col < 0) yield break;

        if (_config.bombVfxEnabled)
            BoostVfx.Instance.PlayBlockShatter(CellWorldPos(col, row), _ballWorldSize, 0f);
        if (blockView != null) Destroy(blockView.gameObject);
        cell.view = SpawnView(cell, col, row);
        cell.view?.Flash();
    }

    // ─────────────────────────────────────────
    // СПАВН ВИЗУАЛА
    // ─────────────────────────────────────────

    private BallView SpawnView(BallCell cell, int col, int row)
    {
        if (cell.IsEmpty) return null;

        // Не перезаписываем существующий блок
        var existing = _grid[col, row];
        if (existing != null && existing.IsIndestructible && existing.view != null)
            return null;

        GameObject prefab = cell.IsIndestructible ? _blockPrefab : _ballPrefab;
        if (prefab == null)
        {
            Debug.LogError($"[GridManager] Префаб не назначен! IsBlock={cell.IsIndestructible}");
            return null;
        }

        var go   = Instantiate(prefab, _gridOrigin);
        var view = go.GetComponent<BallView>();
        if (view == null) return null;

        view.SetSize(_ballWorldSize);
        view.SetPosition(CellWorldPos(col, row));
        view.Init(cell);
        return view;
    }

    // ─────────────────────────────────────────
    // КООРДИНАТЫ
    // ─────────────────────────────────────────

    /// <summary>Сдвинуть всё поле по вертикали (подгонка под вытянутый экран; вызывать до Init).</summary>
    public void ShiftOrigin(float dy)
    {
        if (_gridOrigin != null) _gridOrigin.position += Vector3.up * dy;
    }

    /// <summary>Размер поля cols×rows в мире (от края крайнего шарика до края противоположного).</summary>
    public Vector2 GridWorldSize(int cols, int rows) =>
        new Vector2((cols - 1) * Step + _ballWorldSize, (rows - 1) * Step + _ballWorldSize);

    /// <summary>Верхний край поля в мире (клетки идут от него вниз).</summary>
    public float GridTopWorld => _gridOrigin != null ? _gridOrigin.position.y : 0f;

    public Vector3 CellWorldPos(int col, int row)
    {
        if (_gridOrigin == null) return Vector3.zero;
        float step = Step;
        float x    =  col * step + _ballWorldSize * 0.5f;
        float y    = -row * step - _ballWorldSize * 0.5f;
        return _gridOrigin.position + new Vector3(x, y, 0f);
    }

    public (int col, int row) WorldToCell(Vector3 worldPos)
    {
        if (_gridOrigin == null) return (-1, -1);
        Vector3 local = worldPos - _gridOrigin.position;
        float   step  = Step;
        int col = Mathf.FloorToInt( local.x / step);
        int row = Mathf.FloorToInt(-local.y / step);
        if (!InBounds(col, row)) return (-1, -1);
        return (col, row);
    }

    // ─────────────────────────────────────────
    // ПУБЛИЧНЫЕ ГЕТТЕРЫ
    // ─────────────────────────────────────────

    public BallCell GetCell(int col, int row) =>
        InBounds(col, row) ? _grid[col, row] : null;

    /// <summary>Снять флаг isTarget и скрыть звёздочку у всех шариков данного цвета.</summary>
    public void ClearTargetsForColor(int colorIndex)
    {
        for (int c = 0; c < _cols; c++)
        for (int r = 0; r < _rows; r++)
        {
            var cell = _grid[c, r];
            if (cell == null || !cell.isTarget || cell.colorIndex != colorIndex) continue;
            cell.isTarget = false;
            if (cell.view != null) cell.view.SetTarget(false);
        }
    }

    public bool InBounds(int col, int row) =>
        col >= 0 && col < _cols && row >= 0 && row < _rows;
}

// ─────────────────────────────────────────────────────────────────────────────
// СТРУКТУРА
// ─────────────────────────────────────────────────────────────────────────────

public struct FallMove
{
    public int      fromCol, fromRow;
    public int      toCol,   toRow;
    public BallCell cell;

    public FallMove(int fc, int fr, int tc, int tr, BallCell cell)
    {
        fromCol   = fc; fromRow = fr;
        toCol     = tc; toRow   = tr;
        this.cell = cell;
    }
}
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Эффекты срабатывания бустов (сейчас — взрыв бомбы): вспышка, ударная волна, искры,
/// осколки блоков и тряска камеры. Создаётся сам при первом обращении (Instance),
/// на сцене и в префабах ничего настраивать не нужно. Текстуры генерируются в коде.
/// Параметры — в GameConfig, секция «Bomb VFX».
/// </summary>
public class BoostVfx : MonoBehaviour
{
    private static BoostVfx _instance;
    public static BoostVfx Instance
    {
        get
        {
            if (_instance == null)
                _instance = new GameObject("BoostVfx").AddComponent<BoostVfx>();
            return _instance;
        }
    }

    private const int SORT_ORDER = 20; // поверх шариков (0..1)

    private class Piece
    {
        public SpriteRenderer sr;
        public Vector3 vel;
        public float   gravity, drag, spin;
        public float   life, maxLife;
        public float   scale0, scale1;
        public Color   c0, c1;
        public float   fadePow;
        public Vector2 aspect = Vector2.one; // растяжение по осям (для лучей)
    }

    private readonly List<Piece> _pieces = new List<Piece>();
    private Sprite _soft, _ring, _square, _star;
    private Sprite[] _cloud; // облачка тумана: 1, 2 и 3 клуба

    /// <summary>Процедурная искра-звёздочка — для UI-эффектов (BirdFlightUI).</summary>
    public Sprite StarSprite => _star;

    private Camera  _shakeCam;
    private Vector3 _camBase;
    private float   _shakeLeft, _shakeDur, _shakeAmp;

    private void Awake()
    {
        if (_instance != null && _instance != this) { Destroy(gameObject); return; }
        _instance = this;
        _soft   = MakeSoftCircle(64);
        _ring   = MakeRing(128, 0.10f);
        _square = MakeSquare(8);
        _star   = MakeStar(64);
        _cloud  = new Sprite[3];
        for (int v = 0; v < 3; v++)
        {
            var tx = GridManager.MakeFogPuffTexture(v); // ppu = FogPx: спрайт в единицах клетки, как туман на поле
            _cloud[v] = Sprite.Create(tx, new Rect(0, 0, tx.width, tx.height), new Vector2(0.5f, 0.5f), GridManager.FogPx);
        }
    }

    private void OnDestroy()
    {
        if (_shakeCam != null && _shakeLeft > 0f) _shakeCam.transform.position = _camBase;
        if (_instance == this) _instance = null;
    }

    // ─────────────────────────────────────────
    // ПУБЛИЧНОЕ API
    // ─────────────────────────────────────────

    /// <param name="radius">Радиус зоны бомбы в мировых единицах (до центра крайней клетки).</param>
    /// <param name="cellSize">Размер шарика в мировых единицах (масштаб искр).</param>
    public void PlayBomb(Vector3 center, Color color, float radius, float cellSize, float delay)
    {
        StartCoroutine(BombRoutine(center, color, radius, cellSize, delay));
    }

    public void PlayBlockShatter(Vector3 pos, float cellSize, float delay)
    {
        StartCoroutine(ShatterRoutine(pos, cellSize, delay));
    }

    /// <summary>
    /// Буст строки/столбца: вспышка на бусте, светящаяся полоса вдоль линии
    /// и две «кометы», бегущие от буста к краям со скоростью волны краски.
    /// </summary>
    /// <param name="endA">Центр крайней клетки линии с одной стороны.</param>
    /// <param name="endB">Центр крайней клетки линии с другой стороны.</param>
    /// <param name="speed">Скорость волны в мировых единицах/сек (шаг сетки / задержка шага).</param>
    public void PlayLine(Vector3 center, Vector3 endA, Vector3 endB, Color color,
                         float speed, float cellSize, float delay)
    {
        StartCoroutine(LineRoutine(center, endA, endB, color, speed, cellSize, delay));
    }

    /// <summary>
    /// Буст «весь цвет»: вспышка с кольцом на бусте и «молнии»-искры, летящие к каждому
    /// перекрашиваемому шарику так, чтобы долететь ровно к моменту его перекраски.
    /// </summary>
    public void PlaySameColor(Vector3 center, List<(Vector3 pos, float delay)> targets,
                              Color color, float cellSize, float delay)
    {
        StartCoroutine(SameColorRoutine(center, targets, color, cellSize, delay));
    }

    /// <summary>
    /// Старт птички: белая вспышка, золотое кольцо, разлёт пёрышек (кружатся и падают)
    /// и искры-звёздочки.
    /// </summary>
    public void PlayBirdLaunch(Vector3 pos, float cellSize)
    {
        pos.z -= 0.1f;
        Color gold  = new Color(1f, 0.85f, 0.25f, 1f);
        Color light = new Color(1f, 0.97f, 0.7f, 1f);

        Spawn(_soft, pos, Vector3.zero, 0.22f, cellSize * 0.6f, cellSize * 2.4f,
              new Color(1f, 1f, 0.9f, 0.95f), new Color(1f, 1f, 0.8f, 0f), 1.5f);
        Spawn(_ring, pos, Vector3.zero, 0.45f, cellSize * 0.5f, cellSize * 3.2f,
              gold, new Color(gold.r, gold.g, gold.b, 0f), 1.2f);

        // Пёрышки: вытянутые, крутятся, разлетаются вверх-в стороны и плавно опадают
        var cfg = GameConfig.Instance;
        int feathers = cfg != null ? cfg.birdFeatherCount : 9;
        for (int i = 0; i < feathers; i++)
        {
            float ang = Random.Range(20f, 160f) * Mathf.Deg2Rad;
            Vector3 vel = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f) * cellSize * Random.Range(2.5f, 5f);
            Color fc = Color.Lerp(new Color(1f, 0.92f, 0.35f), new Color(1f, 0.7f, 0.15f), Random.value);
            var f = Spawn(_soft, pos, vel, Random.Range(0.8f, 1.2f), cellSize * 0.32f, cellSize * 0.26f,
                          fc, new Color(fc.r, fc.g, fc.b, 0f), 3f);
            f.aspect  = new Vector2(0.4f, 1f);
            f.gravity = cellSize * 6f;
            f.drag    = 2.5f;
            f.spin    = Random.Range(-540f, 540f);
            f.sr.transform.rotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        }

        // Искры-звёздочки во все стороны
        int sparks = cfg != null ? cfg.birdSparkCount : 14;
        for (int i = 0; i < sparks; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            var s = Spawn(_star, pos, (Vector3)(dir * cellSize * Random.Range(3f, 6f)), Random.Range(0.4f, 0.7f),
                          cellSize * Random.Range(0.25f, 0.4f), 0f, Color.white, light, 1f);
            s.drag = 4f;
            s.spin = Random.Range(-360f, 360f);
        }
        Shake(cfg != null ? cfg.lineShakeAmplitude : 0.05f, 0.15f);
    }

    /// <summary>Искорка следа летящей птички.</summary>
    public void SpawnBirdTrail(Vector3 pos, float cellSize)
    {
        pos.z -= 0.05f;
        Vector3 jitter = (Vector3)(Random.insideUnitCircle * cellSize * 0.25f);
        var s = Spawn(_star, pos + jitter, (Vector3)(Random.insideUnitCircle * cellSize * 0.6f),
                      Random.Range(0.3f, 0.5f), cellSize * Random.Range(0.18f, 0.32f), 0f,
                      Color.white, new Color(1f, 0.85f, 0.3f, 1f), 1f);
        s.spin = Random.Range(-300f, 300f);
        // мягкое свечение
        Spawn(_soft, pos, Vector3.zero, 0.25f, cellSize * 0.5f, cellSize * 0.2f,
              new Color(1f, 0.95f, 0.6f, 0.35f), new Color(1f, 0.9f, 0.5f, 0f), 1f);
    }

    /// <summary>
    /// Туман рассеивается: клетка распадается на маленькие облачка (того же вида, что туман), они разлетаются
    /// в стороны и чуть вверх, слегка раздуваются и тают. Плюс короткая мягкая вспышка на месте клетки.
    /// </summary>
    public void PlayFogPuff(Vector3 pos, float cellSize)
    {
        pos.z -= 0.1f;
        // спрайты облачков в единицах клетки: масштаб cellSize = тот же размер, что у клубов тумана на поле
        Spawn(_cloud[2], pos, Vector3.zero, 0.22f, cellSize * 1.05f, cellSize * 1.2f,
              Color.white, new Color(1f, 1f, 1f, 0f), 1f);
        int n = Random.Range(5, 8);
        float a0 = Random.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < n; i++)
        {
            float ang = a0 + (i + Random.Range(-0.3f, 0.3f)) * Mathf.PI * 2f / n;
            var dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
            Vector3 start = pos + dir * cellSize * Random.Range(0.15f, 0.35f);
            Vector3 vel = (dir * Random.Range(2.2f, 3.2f) + Vector3.up * 0.4f) * cellSize;
            float sz = cellSize * Random.Range(0.45f, 0.7f);
            var p = Spawn(_cloud[Random.Range(0, 3)], start, vel, Random.Range(0.55f, 0.85f), sz, sz * Random.Range(1.1f, 1.3f),
                          Color.white, new Color(1f, 1f, 1f, 0f), 0.5f); // держится плотным, к концу быстро тает
            p.drag = 2.2f; // без вращения: свет сверху-слева, как у тумана
        }
    }

    /// <summary>Маленький всплеск на одной клетке (искры + кольцо) — когда до неё доходит волна буста.</summary>
    public void PlayCellBurst(Vector3 pos, Color color, float cellSize, float delay)
    {
        StartCoroutine(CellBurstRoutine(pos, color, cellSize, delay));
    }

    // ─────────────────────────────────────────
    // ЭФФЕКТЫ
    // ─────────────────────────────────────────

    private IEnumerator LineRoutine(Vector3 center, Vector3 endA, Vector3 endB, Color color,
                                    float speed, float cellSize, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var cfg = GameConfig.Instance;
        center.z -= 0.1f; endA.z = center.z; endB.z = center.z;
        Color light = Color.Lerp(color, Color.white, 0.5f);

        // Вспышка на бусте
        Spawn(_soft, center, Vector3.zero, 0.2f, cellSize * 0.6f, cellSize * 2.2f,
              new Color(1f, 1f, 1f, 0.9f), new Color(1f, 1f, 1f, 0f), 1.5f);

        // Полоса вдоль всей линии: вспыхивает и сужается
        Vector3 mid    = (endA + endB) * 0.5f;
        Vector3 span   = endB - endA;
        // Угол линии: 0° — строка, 90° — столбец, ±45° — диагонали. Спрайты тянем по своей оси X и поворачиваем.
        float angle    = span.sqrMagnitude > 1e-6f ? Mathf.Atan2(span.y, span.x) * Mathf.Rad2Deg : 0f;
        float length   = span.magnitude + cellSize;
        var beam = Spawn(_soft, mid, Vector3.zero, cfg.lineBeamDuration, cellSize * 0.9f, cellSize * 0.15f,
                         new Color(light.r, light.g, light.b, 0.85f), new Color(color.r, color.g, color.b, 0f), 1f);
        beam.aspect = new Vector2(length / (cellSize * 0.9f), 1f);
        beam.sr.transform.rotation = Quaternion.Euler(0f, 0f, angle);

        // Кометы к обоим краям
        foreach (var end in new[] { endA, endB })
        {
            Vector3 d = end - center;
            float dist = d.magnitude;
            if (dist < 0.01f) continue;
            Vector3 vel = d / dist * speed;
            var head = Spawn(_soft, center, vel, dist / speed + 0.05f, cellSize * 0.7f, cellSize * 0.5f,
                             Color.white, light, 1f);
            head.aspect = new Vector2(1.8f, 0.8f);
            head.sr.transform.rotation = Quaternion.Euler(0f, 0f, angle);
        }

        Shake(cfg.lineShakeAmplitude, 0.15f);
    }

    private IEnumerator SameColorRoutine(Vector3 center, List<(Vector3 pos, float delay)> targets,
                                         Color color, float cellSize, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var cfg = GameConfig.Instance;
        center.z -= 0.1f;
        Color light = Color.Lerp(color, Color.white, 0.5f);

        Spawn(_soft, center, Vector3.zero, 0.25f, cellSize * 0.8f, cellSize * 3f,
              new Color(1f, 1f, 1f, 0.95f), new Color(1f, 1f, 1f, 0f), 1.5f);
        Spawn(_ring, center, Vector3.zero, 0.45f, cellSize * 0.5f, cellSize * 5f,
              light, new Color(color.r, color.g, color.b, 0f), 1.2f);

        // Молнии к каждой цели: летят по прямой, прибывают к моменту перекраски цели
        // (задержки целей отсчитаны от начала покраски, а мы уже подождали delay)
        foreach (var (pos, tDelay) in targets)
        {
            Vector3 to = pos; to.z = center.z;
            float flight = Mathf.Max(0.08f, tDelay - delay);
            Vector3 vel = (to - center) / flight;
            Spawn(_soft, center, vel, flight, cellSize * 0.35f, cellSize * 0.25f, Color.white, light, 1f);
        }

        Shake(cfg.lineShakeAmplitude, 0.2f);
    }

    private IEnumerator CellBurstRoutine(Vector3 pos, Color color, float cellSize, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        pos.z -= 0.1f;
        Color light = Color.Lerp(color, Color.white, 0.5f);

        Spawn(_ring, pos, Vector3.zero, 0.3f, cellSize * 0.4f, cellSize * 1.3f,
              light, new Color(color.r, color.g, color.b, 0f), 1f);
        int n = GameConfig.Instance.cellBurstSparkCount;
        for (int i = 0; i < n; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            var p = Spawn(_soft, pos, (Vector3)(dir * cellSize * Random.Range(2f, 3.5f)),
                          Random.Range(0.25f, 0.4f), cellSize * Random.Range(0.12f, 0.2f), 0f,
                          Color.white, color, 1f);
            p.drag = 5f;
        }
    }

    private IEnumerator BombRoutine(Vector3 center, Color color, float radius, float cellSize, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var cfg = GameConfig.Instance;
        center.z -= 0.1f;

        // 1. Белая вспышка в центре
        Spawn(_soft, center, Vector3.zero, cfg.bombFlashDuration,
              cellSize * 0.8f, radius * 1.6f,
              new Color(1f, 1f, 1f, 0.95f), new Color(1f, 1f, 0.9f, 0f), 1.5f);

        // 2. Ударная волна цвета краски — доходит чуть дальше зоны
        Color ringCol = Color.Lerp(color, Color.white, 0.35f);
        Spawn(_ring, center, Vector3.zero, cfg.bombRingDuration,
              cellSize * 0.6f, radius * 2.6f,
              ringCol, new Color(color.r, color.g, color.b, 0f), 1.2f);

        // 3. Искры: разлетаются, тормозят, уменьшаются и тускнеют от белого к цвету краски
        for (int i = 0; i < cfg.bombSparkCount; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            float speed = radius * Random.Range(2.2f, 4.2f);
            float s     = cellSize * Random.Range(0.18f, 0.32f);
            var p = Spawn(_soft, center, (Vector3)(dir * speed), Random.Range(0.35f, 0.6f),
                          s, 0f, Color.white, color, 1f);
            p.drag = 4f;
        }

        // 4. Тряска камеры
        Shake(cfg.bombShakeAmplitude, cfg.bombShakeDuration);
    }

    private IEnumerator ShatterRoutine(Vector3 pos, float cellSize, float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var cfg = GameConfig.Instance;
        pos.z -= 0.1f;

        Color stone = new Color(0.62f, 0.62f, 0.68f, 1f);
        for (int i = 0; i < cfg.blockShardCount; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            float speed = cellSize * Random.Range(2.5f, 5f);
            float s     = cellSize * Random.Range(0.14f, 0.26f);
            var p = Spawn(_square, pos + (Vector3)(dir * cellSize * 0.2f),
                          (Vector3)(dir * speed) + Vector3.up * cellSize * 2f,
                          Random.Range(0.45f, 0.7f), s, s * 0.6f,
                          stone, new Color(stone.r, stone.g, stone.b, 0f), 2f);
            p.gravity = cellSize * 14f;
            p.spin    = Random.Range(-720f, 720f);
        }
        // Маленькое облачко пыли
        Spawn(_soft, pos, Vector3.zero, 0.3f, cellSize * 0.6f, cellSize * 1.4f,
              new Color(0.85f, 0.85f, 0.9f, 0.6f), new Color(0.85f, 0.85f, 0.9f, 0f), 1f);
    }

    // ─────────────────────────────────────────
    // ЧАСТИЦЫ
    // ─────────────────────────────────────────

    private Piece Spawn(Sprite sprite, Vector3 pos, Vector3 vel, float life,
                        float scale0, float scale1, Color c0, Color c1, float fadePow)
    {
        var go = new GameObject("vfx");
        go.transform.SetParent(transform, false);
        go.transform.position   = pos;
        go.transform.localScale = Vector3.one * scale0;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite       = sprite;
        sr.color        = c0;
        sr.sortingOrder = SORT_ORDER;

        var p = new Piece
        {
            sr = sr, vel = vel, life = 0f, maxLife = Mathf.Max(0.01f, life),
            scale0 = scale0, scale1 = scale1, c0 = c0, c1 = c1, fadePow = fadePow,
        };
        _pieces.Add(p);
        return p;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        for (int i = _pieces.Count - 1; i >= 0; i--)
        {
            var p = _pieces[i];
            p.life += dt;
            float t = p.life / p.maxLife;
            if (t >= 1f || p.sr == null)
            {
                if (p.sr != null) Destroy(p.sr.gameObject);
                _pieces.RemoveAt(i);
                continue;
            }

            if (p.drag > 0f) p.vel *= Mathf.Exp(-p.drag * dt);
            p.vel.y -= p.gravity * dt;

            var tf = p.sr.transform;
            tf.position  += p.vel * dt;
            if (p.spin != 0f) tf.Rotate(0f, 0f, p.spin * dt);
            float e = 1f - (1f - t) * (1f - t); // ease-out
            float s = Mathf.Lerp(p.scale0, p.scale1, e);
            tf.localScale = new Vector3(s * p.aspect.x, s * p.aspect.y, 1f);

            Color c = Color.Lerp(p.c0, p.c1, t);
            c.a = Mathf.Lerp(p.c0.a, p.c1.a, Mathf.Pow(t, 1f / p.fadePow));
            p.sr.color = c;
        }
    }

    // ─────────────────────────────────────────
    // ТРЯСКА КАМЕРЫ
    // ─────────────────────────────────────────

    private void Shake(float amp, float dur)
    {
        if (amp <= 0f || dur <= 0f) return;
        var cam = Camera.main;
        if (cam == null) return;
        if (_shakeLeft <= 0f || _shakeCam != cam) { _shakeCam = cam; _camBase = cam.transform.position; }
        _shakeAmp  = Mathf.Max(amp, _shakeLeft > 0f ? _shakeAmp : 0f);
        _shakeDur  = dur;
        _shakeLeft = dur;
    }

    private void LateUpdate()
    {
        if (_shakeLeft <= 0f || _shakeCam == null) return;
        _shakeLeft -= Time.deltaTime;
        if (_shakeLeft <= 0f) { _shakeCam.transform.position = _camBase; return; }
        float k = _shakeLeft / _shakeDur;
        Vector2 o = Random.insideUnitCircle * _shakeAmp * k * k;
        _shakeCam.transform.position = _camBase + new Vector3(o.x, o.y, 0f);
    }

    // ─────────────────────────────────────────
    // ПРОЦЕДУРНЫЕ СПРАЙТЫ (диаметр = 1 мировая единица)
    // ─────────────────────────────────────────

    private static Sprite MakeSoftCircle(int size)
    {
        var tex = NewTex(size);
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
            float a = Mathf.Clamp01(1f - d);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a * (3f - 2f * a)));
        }
        return Finish(tex);
    }

    private static Sprite MakeRing(int size, float thickness)
    {
        var tex = NewTex(size);
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
            float a = Mathf.Clamp01(1f - Mathf.Abs(d - (1f - thickness)) / thickness);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
        }
        return Finish(tex);
    }

    /// <summary>Четырёхлучевая искра-звёздочка с мягким центром.</summary>
    private static Sprite MakeStar(int size)
    {
        var tex = NewTex(size);
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = Mathf.Abs((x + 0.5f - r) / r), dy = Mathf.Abs((y + 0.5f - r) / r);
            float ray  = Mathf.Clamp01(1f - Mathf.Min(dx * 7f + dy, dy * 7f + dx));
            float core = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) * 2.5f);
            float a = Mathf.Clamp01(ray * ray + core * core);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        return Finish(tex);
    }

    private static Sprite MakeSquare(int size)
    {
        var tex = NewTex(size);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            tex.SetPixel(x, y, Color.white);
        return Finish(tex);
    }

    private static Texture2D NewTex(int size) =>
        new Texture2D(size, size, TextureFormat.RGBA32, false)
        { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

    private static Sprite Finish(Texture2D tex)
    {
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
    }
}

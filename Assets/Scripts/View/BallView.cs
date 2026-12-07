// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/BallView.cs                                │
// │                                                                      │
// │ ДОБАВИТЬ НА: префаб BallPrefab и BlockPrefab                        │
// │                                                                      │
// │ КАК СОБРАТЬ BallPrefab:                                              │
// │  1. Создай пустой GameObject → BallPrefab                           │
// │  2. Add Component → BallView.cs                                      │
// │  3. Дочерний «BallSprite» → SpriteRenderer, Order=0 → _ballRenderer │
// │  4. Дочерний «StarSprite» → SpriteRenderer, Order=1 → _starRenderer │
// │  5. Ball Sprites [0..4] — спрайты обычных шариков по цветам         │
// │  6. Boost Ball Sprites — по 5 спрайтов на каждый тип буста          │
// │     (Bomb/PaintRow/PaintColumn/PaintSameColor × 5 цветов)           │
// │  7. Сохрани в Assets/Prefabs/BallPrefab.prefab                      │
// │                                                                      │
// │ BlockPrefab: то же самое, только _ballRenderer = BlockSprite        │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;
using System.Collections;

public class BallView : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("Ball Sprites (0=Red,1=Blue,2=Green,3=Yellow,4=Purple)")]
    [SerializeField] private Sprite[] _ballSprites = new Sprite[5];

    [Header("Overlay Sprites")]
    [SerializeField] private Sprite _starSprite;
    [SerializeField] private Sprite _blockSprite;

    [Header("Boost Ball Sprites (0=Red,1=Blue,2=Green,3=Yellow,4=Purple)")]
    [SerializeField] private Sprite[] _bombSprites           = new Sprite[5];
    [SerializeField] private Sprite[] _paintRowSprites       = new Sprite[5];
    [SerializeField] private Sprite[] _paintColumnSprites    = new Sprite[5];
    [SerializeField] private Sprite[] _paintSameColorSprites = new Sprite[5];
    [Tooltip("Буст «диагонали» (×). Пока пусто — временно рисуется спрайтом строки")]
    [SerializeField] private Sprite[] _paintDiagonalSprites  = new Sprite[5];
    [Tooltip("Буст «крест» (+). Пока пусто — временно рисуется спрайтом столбца")]
    [SerializeField] private Sprite[] _paintCrossSprites     = new Sprite[5];

    [Header("Bird (кадры опускания крыльев; подъём — те же кадры в обратном порядке)")]
    [SerializeField] private Sprite[] _birdFrames = new Sprite[0];
    [Tooltip("Множитель размера птички относительно шарика (ширина автоматически подгоняется под шарик)")]
    [SerializeField] private float _birdScale = 1f;
    [Tooltip("Кадров в секунду при взмахе")]
    [SerializeField] private float _birdFps = 16f;
    [Tooltip("Насколько тело поднимается на махе крыльями вниз (доля высоты птички)")]
    [SerializeField] private float _birdBob = 0.08f;
    [Tooltip("Наклон тела на махе, градусы")]
    [SerializeField] private float _birdTilt = 6f;
    [Tooltip("Длительность «приседания» перед вылетом, сек")]
    [SerializeField] private float _birdCrouchDuration = 0.14f;

    [Header("Child SpriteRenderers")]
    [SerializeField] private SpriteRenderer _ballRenderer;
    [SerializeField] private SpriteRenderer _starRenderer;

    [Header("Boost Ball Scale (1 = совпадение с обычным шариком)")]
    [SerializeField] private float _bombScale           = 1f;
    [SerializeField] private float _paintRowScale       = 1f;
    [SerializeField] private float _paintColumnScale    = 1f;
    [SerializeField] private float _paintSameColorScale = 1f;
    [SerializeField] private float _paintDiagonalScale  = 1f;
    [SerializeField] private float _paintCrossScale     = 1f;

    [Header("VFX")]
    [Tooltip("ParticleSystem с \"обрывками\" шарика. Дочерний объект BallPrefab.")]
    [SerializeField] private ParticleSystem _explosionParticles;
    [Tooltip("Цвета шариков (0=Red…4=Purple) для окраски частиц. Если не заданы — используются встроенные.")]
    [SerializeField] private Color[] _ballColors = new Color[5];

    // Фолбэк-цвета на случай если _ballColors не заполнен в инспекторе
    private static readonly Color[] _defaultBallColors =
    {
        new Color(1.00f, 0.25f, 0.25f), // 0 Red
        new Color(0.25f, 0.45f, 1.00f), // 1 Blue
        new Color(0.20f, 0.85f, 0.25f), // 2 Green
        new Color(1.00f, 0.90f, 0.15f), // 3 Yellow
        new Color(0.80f, 0.25f, 1.00f), // 4 Purple
    };

    /// <summary>Цвет шарика по индексу (из инспектора, иначе фолбэк) — для эффектов (BoostVfx).</summary>
    public Color ResolveColor(int ci)
    {
        if (_ballColors != null && ci >= 0 && ci < _ballColors.Length && _ballColors[ci].a > 0f)
            return _ballColors[ci];
        return ci >= 0 && ci < _defaultBallColors.Length ? _defaultBallColors[ci] : Color.white;
    }

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private BallCell  _cell;
    private Transform _tf;
    private Vector3   _originalScale;
    private Vector3   _ballRendererOriginalScale;
    private Vector3   _ballRendererOriginalPos;

    private Coroutine _flashRoutine;
    private Coroutine _paintWaveRoutine;
    private Coroutine _moveRoutine;
    private Coroutine _destroyRoutine;
    private Coroutine _birdRoutine;

    // Туман: шарик серый, звёздочка цели скрыта
    private bool _fogged;
    private static readonly Color FogTint = new Color(0.36f, 0.38f, 0.44f, 0.55f); // тёмный и полупрозрачный — цвет не угадывается
    private Color BaseColor => _fogged ? FogTint : Color.white;

    /// <summary>Шарик в туманной клетке (или вышел из неё) — серый вид без звёздочки / обычный вид.</summary>
    public void SetFogged(bool fogged)
    {
        if (_fogged == fogged) return;
        _fogged = fogged;
        if (_ballRenderer != null && _cell != null && (_cell.IsBall || _cell.IsBoost)) _ballRenderer.color = BaseColor;
        if (_starRenderer != null)
            SetActive(_starRenderer, !_fogged && _cell != null && _cell.isTarget && _starSprite != null && (_cell.IsBall || _cell.IsBoost));
    }

    private static Canvas _starCanvas;

    // ─────────────────────────────────────────
    // ИНИЦИАЛИЗАЦИЯ
    // ─────────────────────────────────────────

    private void Awake()
    {
        _tf                          = transform;
        _originalScale               = _tf.localScale;
        _ballRendererOriginalScale   = _ballRenderer != null
            ? _ballRenderer.transform.localScale
            : Vector3.one;
        _ballRendererOriginalPos     = _ballRenderer != null
            ? _ballRenderer.transform.localPosition
            : Vector3.zero;
    }

    public void Init(BallCell cell)
    {
        _cell     = cell;
        cell.view = this;
        Refresh();
    }

    public void Refresh()
    {
        if (_cell == null) return;

        SetActive(_ballRenderer, false);
        SetActive(_starRenderer, false);

        if (_cell.IsEmpty) return;

        if (!_cell.IsBird) ResetBirdPose();

        if (_cell.IsBird)
        {
            if (_ballRenderer != null && _birdFrames != null && _birdFrames.Length > 0)
            {
                _ballRenderer.sprite = _birdFrames[0];
                _ballRenderer.color  = Color.white;
                _ballRenderer.transform.localScale = _ballRendererOriginalScale * CalcWidthFitScale(_birdFrames[0], _birdScale);
                SetActive(_ballRenderer, true);
                if (_birdRoutine != null) StopCoroutine(_birdRoutine);
                _birdRoutine = StartCoroutine(BirdIdleRoutine());
            }
            return;
        }

        if (_cell.IsIndestructible)
        {
            if (_ballRenderer != null)
            {
                _ballRenderer.sprite = _blockSprite;
                _ballRenderer.color  = Color.white;
                SetActive(_ballRenderer, true);
            }
            return;
        }

        if (_cell.IsBall || _cell.IsBoost)
        {
            if (_ballRenderer != null)
            {
                bool   isBoost = _cell.IsBoost;
                Sprite sprite  = isBoost
                    ? GetBoostBallSprite(_cell.boostType, _cell.colorIndex)
                    : GetBallSprite(_cell.colorIndex);
                _ballRenderer.sprite           = sprite;
                _ballRenderer.color            = BaseColor;
                _ballRenderer.transform.localScale = isBoost
                    ? _ballRendererOriginalScale * CalcBoostScale(_cell.boostType, sprite)
                    : _ballRendererOriginalScale;
                SetActive(_ballRenderer, true);
            }

            if (_starRenderer != null && _cell.isTarget && _starSprite != null && !_fogged)
            {
                _starRenderer.sprite = _starSprite;
                SetActive(_starRenderer, true);
            }
        }
    }

    // ─────────────────────────────────────────
    // СМЕНА ЦВЕТА
    // ─────────────────────────────────────────

    public void SetColor(int colorIndex, bool animate = true)
    {
        if (_cell == null || !_cell.IsBall) return;
        _cell.colorIndex = colorIndex;
        if (_ballRenderer != null)
            _ballRenderer.sprite = GetBallSprite(colorIndex);
        if (animate) Flash();
    }

    public void SetTarget(bool isTarget)
    {
        if (_cell != null) _cell.isTarget = isTarget;
        bool show = _cell != null && _cell.IsBall && isTarget && _starSprite != null;
        if (_starRenderer != null)
        {
            _starRenderer.sprite = _starSprite;
            SetActive(_starRenderer, show);
        }
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ: ВСПЫШКА
    // ─────────────────────────────────────────

    public void Flash()
    {
        if (_flashRoutine != null) StopCoroutine(_flashRoutine);
        _flashRoutine = StartCoroutine(FlashRoutine());
    }

    private IEnumerator FlashRoutine()
    {
        if (_ballRenderer == null) yield break;
        float dur  = GameConfig.Instance.paintFlashDuration;
        float half = dur * 0.5f;
        float t    = 0f;

        while (t < half)
        {
            t += Time.deltaTime;
            _ballRenderer.color = Color.Lerp(BaseColor,
                new Color(1.5f, 1.5f, 1.5f), t / half);
            yield return null;
        }
        t = 0f;
        while (t < half)
        {
            t += Time.deltaTime;
            _ballRenderer.color = Color.Lerp(new Color(1.5f, 1.5f, 1.5f),
                BaseColor, t / half);
            yield return null;
        }
        _ballRenderer.color = BaseColor; // в тумане — остаётся серым
        _flashRoutine = null;
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ: ВОЛНА ПЕРЕКРАСКИ
    // ─────────────────────────────────────────

    /// <summary>
    /// Запустить анимацию перекраски с задержкой delay.
    /// Спрайт сменится сразу после задержки, затем шарик увеличится и вернётся.
    /// </summary>
    public void PlayPaintWave(int colorIndex, float delay, bool isTarget)
    {
        if (_paintWaveRoutine != null) StopCoroutine(_paintWaveRoutine);
        _paintWaveRoutine = StartCoroutine(PaintWaveRoutine(colorIndex, delay, isTarget));
    }

    private IEnumerator PaintWaveRoutine(int colorIndex, float delay, bool isTarget)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);

        if (_ballRenderer != null)
        {
            _ballRenderer.sprite = GetBallSprite(colorIndex);
            _ballRenderer.transform.localScale = _ballRendererOriginalScale;
        }

        // Индикатор целевого шарика
        if (_starRenderer != null)
        {
            _starRenderer.sprite = _starSprite;
            SetActive(_starRenderer, isTarget && _starSprite != null && !_fogged);
        }

        // Анимация масштаба: вверх → вниз
        var cfg  = GameConfig.Instance;
        float peak = cfg.paintScalePeak;
        float half = cfg.paintScaleDuration * 0.5f;
        float t    = 0f;

        while (t < half)
        {
            t += Time.deltaTime;
            _tf.localScale = _originalScale * Mathf.Lerp(1f, peak, t / half);
            yield return null;
        }
        t = 0f;
        while (t < half)
        {
            t += Time.deltaTime;
            _tf.localScale = _originalScale * Mathf.Lerp(peak, 1f, t / half);
            yield return null;
        }

        _tf.localScale    = _originalScale;
        _paintWaveRoutine = null;
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ: УНИЧТОЖЕНИЕ
    // ─────────────────────────────────────────

    /// <param name="onComplete">Вызывается сразу после взрыва (до прилёта звезды).</param>
    /// <param name="isTarget">Шарик целевой — звёздочка улетит к иконке цели.</param>
    /// <param name="starWorldTarget">Мировая позиция иконки цели (используется если isTarget).</param>
    /// <param name="onStarArrived">Вызывается когда звёздочка долетела до иконки цели.</param>
    public void PlayDestroy(System.Action onComplete = null,
                            bool isTarget = false,
                            Vector3 starWorldTarget = default,
                            System.Action onStarArrived = null,
                            float delay = 0f)
    {
        if (_destroyRoutine != null) StopCoroutine(_destroyRoutine);
        _destroyRoutine = StartCoroutine(DestroyRoutine(onComplete, isTarget, starWorldTarget, onStarArrived, delay));
    }

    private IEnumerator DestroyRoutine(System.Action onComplete,
                                        bool isTarget,
                                        Vector3 starWorldTarget,
                                        System.Action onStarArrived,
                                        float delay)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);

        var cfg = GameConfig.Instance;

        // Захватываем мировой масштаб ДО анимации надувания — для звёздочки.
        // lossyScale учитывает всю иерархию родителей (GridOrigin и др.).
        Vector3 starWorldScale = _starRenderer != null
            ? _starRenderer.transform.lossyScale
            : _tf.lossyScale;

        // ── Фаза 1: заметное увеличение — «шарик надувается» ──
        float burstDur = cfg.explosionBurstDuration;
        float t = 0f;
        while (t < burstDur)
        {
            t += Time.deltaTime;
            float p = EaseOutQuad(Mathf.Clamp01(t / burstDur));
            _tf.localScale = _originalScale * Mathf.Lerp(1f, cfg.explosionBurstScale, p);
            yield return null;
        }

        // ── Фаза 2: мгновенный «хлопок» — спрайты скрываются, летят частицы ──
        SoundManager.Instance?.PlayBallPop();
        SetActive(_ballRenderer, false);
        SetActive(_starRenderer, false);

        if (_explosionParticles != null)
        {
            if (_cell != null)
            {
                int ci = _cell.colorIndex;
                Color ballColor = (_ballColors != null && ci < _ballColors.Length && _ballColors[ci].a > 0f)
                    ? _ballColors[ci]
                    : (ci < _defaultBallColors.Length ? _defaultBallColors[ci] : Color.white);
                var pm = _explosionParticles.main;
                pm.startColor = ballColor;
            }

            // Частицы уменьшаются в ноль на протяжении своей жизни
            var sol = _explosionParticles.sizeOverLifetime;
            sol.enabled = true;
            sol.size    = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

            _explosionParticles.transform.SetParent(null);
            _explosionParticles.Clear(true);
            _explosionParticles.Play(true);
            Destroy(_explosionParticles.gameObject,
                    _explosionParticles.main.duration + _explosionParticles.main.startLifetime.constantMax + 0.5f);
        }

        // ── Фаза 3: запуск звёздочки к иконке цели ──
        if (isTarget && onStarArrived != null && _starSprite != null)
        {
            Vector3 flyTo = starWorldTarget;
            if (flyTo == Vector3.zero)
            {
                var cam2d = Camera.main;
                flyTo = cam2d != null
                    ? cam2d.ViewportToWorldPoint(new Vector3(0.5f, 1.05f, Mathf.Abs(cam2d.transform.position.z)))
                    : _tf.position + Vector3.up * 6f;
                Debug.LogWarning("[BallView] starWorldTarget is zero — GoalPanel не назначен. Звезда летит к верху экрана.");
            }

            // Создаём звёздочку как UI Image в оверлейном канвасе — поверх любого UI
            var overlay = GetOrCreateStarCanvas();
            var starGO  = new GameObject("FlyingStar");
            starGO.transform.SetParent(overlay.transform, false);

            var rt = starGO.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.one * 0.5f;
            rt.anchorMax = Vector2.one * 0.5f;
            rt.pivot     = Vector2.one * 0.5f;

            // Размер: конвертируем мировой масштаб в пиксели (ортографическая камера)
            var mainCam = Camera.main;
            float starSizePx = mainCam != null && mainCam.orthographic
                ? starWorldScale.x * Screen.height / (mainCam.orthographicSize * 2f)
                : 60f;
            rt.sizeDelta = Vector2.one * starSizePx;

            var img = starGO.AddComponent<Image>();
            img.sprite = _starSprite;
            img.color  = Color.white;

            var fly = starGO.AddComponent<FlyingStarBehaviour>();
            fly.Fly(new Vector3(_tf.position.x, _tf.position.y, 0f), flyTo, cfg.starFlyDuration * 2f, 0.6f, onStarArrived);
        }
        else if (isTarget && onStarArrived != null && _starSprite == null)
        {
            Debug.LogWarning("[BallView] _starSprite не назначен в инспекторе BallView. Назначь Star Sprite.");
            onStarArrived?.Invoke();
        }

        onComplete?.Invoke();
        Destroy(gameObject);
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ: ПЕРЕМЕЩЕНИЕ (падение / FlowThrough)
    // ─────────────────────────────────────────

    /// <summary>
    /// Плавно переместить шарик из текущей позиции в target.
    /// duration — точная длительность в секундах.
    /// Используется и для обычного падения и для FlowThrough.
    /// </summary>
    public void PlayMove(Vector3 target, float duration,
                         System.Action onComplete = null, Vector2[] blockZones = null)
    {
        if (_moveRoutine != null) StopCoroutine(_moveRoutine);
        _moveRoutine = StartCoroutine(MoveRoutine(target, duration, onComplete, blockZones));
    }

    private IEnumerator MoveRoutine(Vector3 target, float duration,
                                    System.Action onComplete, Vector2[] blockZones)
    {
        if (duration <= 0f)
        {
            _tf.position = target;
            onComplete?.Invoke();
            yield break;
        }

        Vector3 start     = _tf.position;
        float   t         = 0f;
        bool    hasBlocks = blockZones != null && blockZones.Length > 0;
        float   scalePeak = hasBlocks ? GameConfig.Instance.flowThroughScalePeak : 1f;

        while (t < duration)
        {
            t += Time.deltaTime;
            _tf.position = Vector3.Lerp(start, target, EaseOutQuad(Mathf.Clamp01(t / duration)));

            if (hasBlocks)
            {
                float currentY      = _tf.position.y;
                float scaleMultiplier = 1f;

                foreach (var zone in blockZones)
                {
                    // zone.x = minY (1 ряд ниже блока), zone.y = maxY (1 ряд выше блока)
                    if (currentY < zone.x || currentY > zone.y) continue;
                    float tBlock = (currentY - zone.x) / (zone.y - zone.x); // 0→1
                    float s = 1f + (scalePeak - 1f) * Mathf.Sin(tBlock * Mathf.PI);
                    if (s > scaleMultiplier) scaleMultiplier = s;
                }

                _tf.localScale = _originalScale * scaleMultiplier;
            }

            yield return null;
        }

        _tf.position = target;
        if (hasBlocks) _tf.localScale = _originalScale;
        onComplete?.Invoke();
        _moveRoutine = null;
    }

    /// <summary>Обратная совместимость — GridManager вызывает PlayFall.</summary>
    public void PlayFall(Vector3 target, System.Action onComplete = null)
    {
        float dur = GameConfig.Instance.fallDuration;
        PlayMove(target, dur, onComplete);
    }

    /// <summary>Обратная совместимость — PlaySpawn с отскоком.</summary>
    public void PlaySpawn(Vector3 spawnFrom, Vector3 targetPos, System.Action onComplete = null)
    {
        StopMoveRoutine();
        _tf.position   = spawnFrom;
        _tf.localScale = _originalScale * 0.6f;
        _moveRoutine   = StartCoroutine(SpawnRoutine(targetPos, onComplete));
    }

    private IEnumerator SpawnRoutine(Vector3 target, System.Action onComplete)
    {
        float   dur   = GameConfig.Instance.fallDuration;
        Vector3 start = _tf.position;
        float   t     = 0f;

        while (t < dur)
        {
            t += Time.deltaTime;
            float p = t / dur;
            _tf.position   = Vector3.Lerp(start, target, EaseOutBounce(p));
            _tf.localScale = Vector3.Lerp(_originalScale * 0.6f, _originalScale, p);
            yield return null;
        }

        _tf.position   = target;
        _tf.localScale = _originalScale;
        onComplete?.Invoke();
        _moveRoutine = null;
    }

    private void StopMoveRoutine()
    {
        if (_moveRoutine != null)
        {
            StopCoroutine(_moveRoutine);
            _moveRoutine = null;
        }
    }

    // ─────────────────────────────────────────
    // ПОЗИЦИОНИРОВАНИЕ
    // ─────────────────────────────────────────

    public void SetPosition(Vector3 worldPos) => _tf.position = worldPos;

    public void SetSize(float worldSize)
    {
        // Масштаб берётся из префаба — не перезаписываем
        // Раскомментируй если нужно масштабировать программно:
        // _tf.localScale = _originalScale * worldSize;
    }

    // ─────────────────────────────────────────
    // УТИЛИТЫ
    // ─────────────────────────────────────────

    private Sprite GetBallSprite(int idx)
    {
        if (_ballSprites == null || idx < 0 || idx >= _ballSprites.Length) return null;
        return _ballSprites[idx];
    }

    private Sprite GetBoostBallSprite(BoostType boost, int colorIndex)
    {
        Sprite[] arr = boost switch
        {
            BoostType.Bomb           => _bombSprites,
            BoostType.PaintRow       => _paintRowSprites,
            BoostType.PaintColumn    => _paintColumnSprites,
            BoostType.PaintSameColor => _paintSameColorSprites,
            BoostType.PaintDiagonal  => _paintDiagonalSprites,
            BoostType.PaintCross     => _paintCrossSprites,
            _                        => null,
        };
        Sprite s = (arr != null && colorIndex >= 0 && colorIndex < arr.Length) ? arr[colorIndex] : null;

        // Временный фолбэк, пока спрайты новых бустов не назначены в префабе
        if (s == null && boost == BoostType.PaintDiagonal) return GetBoostBallSprite(BoostType.PaintRow, colorIndex);
        if (s == null && boost == BoostType.PaintCross)    return GetBoostBallSprite(BoostType.PaintColumn, colorIndex);
        return s;
    }

    private float GetBoostScaleMultiplier(BoostType boost) => boost switch
    {
        BoostType.Bomb           => _bombScale,
        BoostType.PaintRow       => _paintRowScale,
        BoostType.PaintColumn    => _paintColumnScale,
        BoostType.PaintSameColor => _paintSameColorScale,
        BoostType.PaintDiagonal  => _paintDiagonalScale,
        BoostType.PaintCross     => _paintCrossScale,
        _                        => 1f,
    };

    // Автовыравнивание по ширине эталонного шарика + ручная подстройка.
    private float CalcBoostScale(BoostType boost, Sprite boostSprite) =>
        CalcWidthFitScale(boostSprite, GetBoostScaleMultiplier(boost));

    // ─────────────────────────────────────────
    // ПТИЧКА
    // ─────────────────────────────────────────

    /// <summary>
    /// Кадр взмаха по времени: туда-обратно 0→N-1→1→0→… без повтора крайних кадров
    /// (иначе кадр «крылья вверху» показывался дважды подряд и крылья будто застревали).
    /// Тело в такт качается: на махе вниз приподнимается и чуть задирает клюв.
    /// </summary>
    private void SetBirdFrameByTime(float time, float fps)
    {
        int n = _birdFrames.Length;
        if (n <= 1) { SetBirdFrame(0, Mathf.Max(1, n)); return; }
        int period = 2 * n - 2;
        int k = (int)(time * fps) % period;
        SetBirdFrame(k < n ? k : period - k, n);
    }

    private void SetBirdFrame(int i, int n)
    {
        _ballRenderer.sprite = _birdFrames[i];
        float t = n > 1 ? (float)i / (n - 1) : 0f;        // 0 — крылья вверху, 1 — внизу
        float lift = (1f - Mathf.Cos(t * Mathf.PI)) * 0.5f; // плавно 0→1
        var rt = _ballRenderer.transform;
        float h = _birdFrames[i] != null ? _birdFrames[i].bounds.size.y * rt.localScale.y : 1f;
        rt.localPosition = _ballRendererOriginalPos + new Vector3(0f, lift * _birdBob * h, 0f);
        rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * Mathf.PI) * _birdTilt);
    }

    private void ResetBirdPose()
    {
        if (_ballRenderer == null) return;
        _ballRenderer.transform.localPosition = _ballRendererOriginalPos;
        _ballRenderer.transform.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// Сидит на поле: непрерывно машет крыльями. У каждой птички свой случайный сдвиг по фазе
    /// (стартует с произвольного места цикла, без ожидания) — птички машут и качаются вразнобой.
    /// </summary>
    private IEnumerator BirdIdleRoutine()
    {
        ResetBirdPose();
        int   n      = Mathf.Max(1, _birdFrames.Length);
        float fps    = Mathf.Max(1f, _birdFps);
        float time   = Random.Range(0f, (2 * n - 2) / fps); // сдвиг по фазе — до целого цикла
        while (true)
        {
            SetBirdFrameByTime(time, fps);
            yield return null;
            time += Time.deltaTime;
        }
    }

    /// <summary>
    /// Яркий вылет птички. На поле: 1) присела (сплющилась); 2) старт — вспышка, кольцо, перья, искры.
    /// Дальше полёт идёт в оверлее поверх UI (BirdFlightUI): подлёт к игроку с увеличением,
    /// зависание, полёт в иконку цели goalWorld и исчезновение там. onComplete — когда долетела.
    /// </summary>
    public void PlayBirdFlyAway(Vector3 goalWorld, float cellSize, System.Action onComplete)
    {
        if (_birdRoutine != null) StopCoroutine(_birdRoutine);
        StopMoveRoutine();
        _birdRoutine = StartCoroutine(BirdFlyAwayRoutine(goalWorld, cellSize, onComplete));
    }

    private IEnumerator BirdFlyAwayRoutine(Vector3 goalWorld, float cellSize, System.Action onComplete)
    {
        bool hasFrames = _birdFrames != null && _birdFrames.Length > 0 && _ballRenderer != null;
        ResetBirdPose();
        Vector3 start = _tf.position;

        // ── 1. Подготовка: присела, крылья вверх ──
        if (hasFrames) _ballRenderer.sprite = _birdFrames[0];
        float a = Mathf.Max(0.01f, _birdCrouchDuration), t = 0f;
        while (t < a)
        {
            t += Time.deltaTime;
            float p = EaseOutQuad(Mathf.Clamp01(t / a));
            _tf.localScale = Vector3.Scale(_originalScale, new Vector3(1f + 0.18f * p, 1f - 0.22f * p, 1f));
            yield return null;
        }

        // ── 2. Старт: эффекты на поле, сама птичка переходит в оверлей поверх UI ──
        BoostVfx.Instance.PlayBirdLaunch(start, cellSize);
        SoundManager.Instance?.PlayBirdFly();

        float widthWorld = _ballRenderer != null ? _ballRenderer.bounds.size.x / Mathf.Max(0.01f, _tf.localScale.x / _originalScale.x) : cellSize;
        _tf.localScale = _originalScale;
        SetActive(_ballRenderer, false);

        if (!hasFrames) { onComplete?.Invoke(); yield break; }
        BirdFlightUI.Launch(GetOrCreateStarCanvas(), _birdFrames, BoostVfx.Instance.StarSprite, _birdFps,
                            start, widthWorld, goalWorld, onComplete);
    }

    /// <summary>Масштаб спрайта, чтобы его ширина совпала с шириной обычного шарика × manual.</summary>
    private float CalcWidthFitScale(Sprite boostSprite, float manual)
    {
        if (boostSprite == null) return manual;

        Sprite refSprite = null;
        if (_ballSprites != null)
            foreach (var s in _ballSprites) { if (s != null) { refSprite = s; break; } }

        if (refSprite == null || refSprite.rect.width <= 0 || boostSprite.rect.width <= 0)
            return manual;

        float refWorld   = refSprite.rect.width   / refSprite.pixelsPerUnit;
        float boostWorld = boostSprite.rect.width / boostSprite.pixelsPerUnit;
        return refWorld / boostWorld * manual;
    }

    private void SetActive(SpriteRenderer sr, bool active)
    {
        if (sr != null) sr.gameObject.SetActive(active);
    }

    private static Canvas GetOrCreateStarCanvas()
    {
        if (_starCanvas != null) return _starCanvas;
        var go     = new GameObject("StarOverlayCanvas");
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 999;
        _starCanvas = canvas;
        return canvas;
    }

    private static float EaseOutQuad(float t)   => 1f - (1f - t) * (1f - t);

    private static float EaseOutBounce(float t)
    {
        const float n1 = 7.5625f, d1 = 2.75f;
        if (t < 1f / d1)         return n1 * t * t;
        if (t < 2f / d1)   { t -= 1.5f  / d1; return n1 * t * t + 0.75f;    }
        if (t < 2.5f / d1) { t -= 2.25f / d1; return n1 * t * t + 0.9375f;  }
        t -= 2.625f / d1;        return n1 * t * t + 0.984375f;
    }

    public BallCell Cell => _cell;
}
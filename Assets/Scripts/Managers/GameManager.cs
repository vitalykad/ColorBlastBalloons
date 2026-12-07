// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Managers/GameManager.cs                         │
// │                                                                      │
// │ ДОБАВИТЬ НА: пустой GameObject «GameManager» на сцене GameScene     │
// │                                                                      │
// │ ТРЕБУЕТ: пакет Input System (уже установлен раз ты его используешь) │
// │                                                                      │
// │ НАСТРОЙКА В ИНСПЕКТОРЕ:                                              │
// │   Grid Manager       — перетащи GameObject «GridManager»            │
// │   Tool Queue Manager — перетащи GameObject «ToolQueueManager»       │
// │   Goal Panel         — перетащи GameObject «GoalPanel»              │
// │   Win Panel          — перетащи GameObject «WinPanel»               │
// │   Lose Panel         — перетащи GameObject «LosePanel»              │
// │   Level Number       — номер уровня (1, 2, 3...)                    │
// │   Main Camera        — можно не трогать, найдётся автоматически     │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.InputSystem;         // ← новый Input System
using System.Collections.Generic;

public class GameManager : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("Managers")]
    [SerializeField] private GridManager             _gridManager;
    [SerializeField] private ToolQueueManager        _toolQueueManager;
    [SerializeField] private TutorialManager         _tutorialManager;
    [SerializeField] private BackgroundController    _background;
    [SerializeField] private WinAnimationController  _winAnimation;

    [Header("UI Panels")]
    [SerializeField] private GoalPanel  _goalPanel;
    [SerializeField] private GameObject _winPanel;
    [SerializeField] private GameObject _losePanel;

    [Header("Level")]
    [Tooltip("Используется только если включён Debug Force Level ниже. Иначе игнорируется — " +
             "реальный номер уровня при старте берётся из LevelProgress.MaxUnlocked " +
             "(прогресс строго последовательный, без выбора уровня).")]
    [SerializeField] private int _levelNumber = 1;

    [Header("Input")]
    [Tooltip("Оставь пустым — найдётся автоматически")]
    [SerializeField] private Camera _mainCamera;

    [Header("Debug")]
    [SerializeField] private bool _debugLog = false;
    [Tooltip("Включи, чтобы при Play принудительно загружался Level Number выше, " +
             "игнорируя сохранённый прогресс — удобно для тестирования конкретного уровня.")]
    [SerializeField] private bool _debugForceLevel = false;
    [Tooltip("0 — выключено. Иначе при Play загружается тестовый уровень Resources/TestLevels/Level_NNN " +
             "(51 — бомба в блоках, 52 — строка/столбец/весь цвет, 53 — диагональ/крест, 54 — птички). " +
             "Тестовые уровни не входят в прогрессию, генератор их не трогает.")]
    [SerializeField] private int _debugTestLevel = 0;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private LevelData  _levelData;
    private GameConfig _config;

    private Dictionary<int, int> _goalProgress = new Dictionary<int, int>();
    private HashSet<int>         _targetColors  = new HashSet<int>();

    private int  _score        = 0;
    private int  _needlesUsed  = 0;
    private bool _gameOver     = false;
    private bool _inputBlocked = false;

    private ToolEntry _activeTool = null;

    public GridManager      Grid      => _gridManager;
    public ToolQueueManager ToolQueue => _toolQueueManager;

    // Флаги одноразовых туториальных триггеров
    private bool _tutorialFirstNeedleFired  = false;
    private bool _tutorialFirstDestroyFired = false;
    private bool _tutorialFirstPaintFired   = false;

    // ─────────────────────────────────────────
    // СТАРТ
    // ─────────────────────────────────────────

    // ─────────────────────────────────────────
    // АДАПТАЦИЯ ПОД ЭКРАН
    // ─────────────────────────────────────────

    /// <summary>Эталонный экран, под который свёрстаны сцена и UI.</summary>
    public const float DESIGN_WIDTH = 1080f, DESIGN_HEIGHT = 1920f;

    /// <summary>
    /// Awake — раньше любых Start (фон BackgroundController строит небо по размеру камеры в своём Start).
    /// Раскладка экрана из трёх блоков, на любом соотношении сторон:
    ///  1) шапка (цели, кнопки, номер уровня — UI) прижата к верху безопасной зоны;
    ///  2) подвал (очередь инструментов, счётчик, нижние облака) прижат к низу безопасной зоны;
    ///  3) поле вписывается между ними (камера отдаляется/приближается) и стоит ровно посередине —
    ///     промежутки «шапка—поле» и «поле—подвал» равны и не меньше _minGap.
    /// UI: CanvasScaler «Scale With Screen Size», эталон 1080×1920, режим Expand.
    /// </summary>
    private void Awake()
    {
        // На Android по умолчанию 30 кадров/с — анимации дёрганые; 60 — плавно
        Application.targetFrameRate = 60;
        QualitySettings.vSyncCount  = 0;

        Canvas mainCanvas = null;
        foreach (var scaler in FindObjectsByType<UnityEngine.UI.CanvasScaler>(FindObjectsSortMode.None))
        {
            var canvas = scaler.GetComponent<Canvas>();
            if (canvas == null || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
            scaler.uiScaleMode         = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(DESIGN_WIDTH, DESIGN_HEIGHT);
            scaler.screenMatchMode     = UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;
            if (mainCanvas == null) mainCanvas = canvas;
        }

        _layoutCanvas = mainCanvas;
        _layoutCam    = _mainCamera != null ? _mainCamera : Camera.main;
        if (_layoutCam != null && _layoutCam.orthographic) LayoutScreen();
    }

    [Header("Раскладка экрана (единицы эталонного холста 1080×1920)")]
    [Tooltip("Высота шапки от верха безопасной зоны до низа облаков шапки")]
    [SerializeField] private float _headerHeight = 200f;
    [Tooltip("Высота подвала от низа безопасной зоны до верха подписи «Queue»")]
    [SerializeField] private float _footerHeight = 235f;
    [Tooltip("Насколько приподнять очередь над низом экрана, чтобы большая банка не обрезалась")]
    [SerializeField] private float _footerLift = 30f;
    [Tooltip("Минимальный промежуток между полем и шапкой/подвалом")]
    [SerializeField] private float _minGap = 40f;
    [Tooltip("Минимальный отступ поля от боковых краёв игровой области")]
    [SerializeField] private float _sideMargin = 36f;

    // ── Состояние раскладки: исходные (эталонные) положения запоминаются один раз, раскладка всегда
    //    считается от них — её можно повторять, когда меняется экран (появилась/пропала панель навигации). ──
    private Camera _layoutCam;
    private Canvas _layoutCanvas;
    private bool   _layoutCaptured;
    private float  _baseOrtho;
    private readonly List<(RectTransform rt, Vector2 pos, bool top)> _uiOrig = new List<(RectTransform, Vector2, bool)>();
    private readonly List<(Transform tr, Vector3 pos, Vector3 scale, bool queue)> _footerOrig = new List<(Transform, Vector3, Vector3, bool)>();
    private Rect   _laidOutSafe;
    private float  _laidOutNav = -1f;
    private int    _laidOutW, _laidOutH;
    private float  _nextLayoutCheck;
    private bool   _relayoutPending;

    private void CaptureLayoutOriginals()
    {
        _layoutCaptured = true;
        var cam = _layoutCam;
        _baseOrtho = cam.orthographicSize;                                 // эталонный кадр 9:16 (сцена свёрстана под него)

        if (_layoutCanvas != null)
            foreach (Transform child in _layoutCanvas.transform)
            {
                if (!(child is RectTransform rt)) continue;
                if (rt.anchorMin != rt.anchorMax) continue; // растянутые панели (победа/поражение) — не трогаем
                float yFromCenter = rt.anchoredPosition.y + (rt.anchorMin.y - 0.5f) * DESIGN_HEIGHT;
                if (yFromCenter > DESIGN_HEIGHT * 0.25f)       _uiOrig.Add((rt, rt.anchoredPosition, true));
                else if (yFromCenter < -DESIGN_HEIGHT * 0.25f) _uiOrig.Add((rt, rt.anchoredPosition, false));
            }

        float camY = cam.transform.position.y;
        float bottomBand = camY - _baseOrtho * 0.6f;                       // нижние 20% эталонного кадра
        var   queueContainer = _toolQueueManager != null ? _toolQueueManager.QueueContainer : null;
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            var tr = root.transform;
            if (tr is RectTransform || root.GetComponent<Camera>() != null) continue;
            bool isQueue  = queueContainer != null && (tr == queueContainer || queueContainer.IsChildOf(tr));
            bool isVisual = root.GetComponentInChildren<Renderer>(true) != null;
            if ((isQueue || isVisual) && tr.position.y < bottomBand)
                _footerOrig.Add((tr, tr.position, tr.localScale, isQueue));
        }
    }

    /// <summary>
    /// Высота видимой панели навигации Android снизу, в пикселях (0 — нет панели / не Android).
    /// Unity в Screen.safeArea панель навигации не учитывает, а на части телефонов она висит поверх игры.
    /// </summary>
    private static float AndroidNavBarBottomPx()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            var activity = UnityEngine.Android.AndroidApplication.currentActivity; // не Dispose — им управляет Unity
            if (activity == null) return 0f;
            using (var window = activity.Call<AndroidJavaObject>("getWindow"))
            using (var decor  = window.Call<AndroidJavaObject>("getDecorView"))
            using (var insets = decor.Call<AndroidJavaObject>("getRootWindowInsets"))
            {
                if (insets == null) return 0f;
                int sdk;
                using (var ver = new AndroidJavaClass("android.os.Build$VERSION")) sdk = ver.GetStatic<int>("SDK_INT");
                if (sdk >= 30)
                {
                    using (var type = new AndroidJavaClass("android.view.WindowInsets$Type"))
                    using (var nav  = insets.Call<AndroidJavaObject>("getInsets", type.CallStatic<int>("navigationBars")))
                        return nav.Get<int>("bottom");
                }
                return insets.Call<int>("getSystemWindowInsetBottom");
            }
        }
        catch (System.Exception e) { Debug.LogWarning("[GameManager] Не удалось узнать высоту панели навигации: " + e.Message); return 0f; }
#else
        return 0f;
#endif
    }

    private void LayoutScreen()
    {
        var cam = _layoutCam;
        if (!_layoutCaptured) CaptureLayoutOriginals();

        float W = Screen.width, H = Screen.height;
        Rect  safe      = Screen.safeArea;
        float nav       = AndroidNavBarBottomPx();
        float bottomPx  = Mathf.Max(safe.yMin, nav);
        float topPx     = H - safe.yMax;
        float baseOrtho = _baseOrtho;
        float camY      = cam.transform.position.y, camX = cam.transform.position.x;
        float s         = Mathf.Min(W / DESIGN_WIDTH, H / DESIGN_HEIGHT);   // пикселей на единицу холста
        float ppuUI     = s * DESIGN_HEIGHT / (2f * baseOrtho);             // пикселей на единицу мира в масштабе UI
        _laidOutSafe = safe; _laidOutNav = nav; _laidOutW = Screen.width; _laidOutH = Screen.height;

        // ── 1. UI: шапку — к верху безопасной зоны, подвал — к низу (над панелью навигации, + подъём очереди) ──
        float halfExtra = (H / s - DESIGN_HEIGHT) * 0.5f;                   // на сколько холст выше эталона с каждой стороны
        float topShift  = halfExtra - topPx / s;
        float botShift  = halfExtra - bottomPx / s - _footerLift;
        foreach (var (rt, pos, top) in _uiOrig)
            if (rt != null) rt.anchoredPosition = pos + (top ? Vector2.up * topShift : Vector2.down * botShift);

        // ── 2. Поле: вписать между шапкой и подвалом, по ширине — в игровую область ──
        float headerBottom = H - topPx - _headerHeight * s;                 // в пикселях экрана
        float footerTop    = bottomPx + (_footerHeight + _footerLift) * s;
        float ppu = ppuUI;
        if (_gridManager != null)
        {
            var cfg  = GameConfig.Instance;
            int cols = cfg != null && cfg.targetColumns > 0 ? cfg.targetColumns : 9;
            int rows = cfg != null && cfg.rows > 0 ? cfg.rows : 13;
            Vector2 g = _gridManager.GridWorldSize(cols, rows);
            float ppuW = (TutorialManager.PlayFrame().width - 2f * _sideMargin * s) / g.x;
            float ppuH = (headerBottom - footerTop - 2f * _minGap * s) / g.y;
            ppu = Mathf.Max(1f, Mathf.Min(ppuW, ppuH));
            cam.orthographicSize = H / (2f * ppu);

            // центр поля — ровно посередине между шапкой и подвалом
            float targetCenter = camY + ((headerBottom + footerTop) * 0.5f - H * 0.5f) / ppu;
            float curCenter    = _gridManager.GridTopWorld - g.y * 0.5f;
            _gridManager.ShiftOrigin(targetCenter - curCenter);
        }

        // ── 3. Мир подвала (очередь, нижние облака): к низу экрана над панелью навигации, в масштабе UI ──
        float f         = ppuUI / ppu;                                      // чтобы на экране совпадало с подписями UI
        float camBottom = camY - cam.orthographicSize;
        foreach (var (tr, p, scale, isQueue) in _footerOrig)
        {
            if (tr == null) continue;
            float fromDesignBottom = p.y - (camY - baseOrtho);
            float lift = (bottomPx + (isQueue ? _footerLift * s : 0f)) / ppu; // облака — у низа, очередь — приподнята
            tr.position   = new Vector3(camX + (p.x - camX) * f, camBottom + lift + fromDesignBottom * f, p.z);
            tr.localScale = new Vector3(scale.x * f, scale.y * f, scale.z);
        }
    }

    /// <summary>
    /// Раз в полсекунды проверяем, не изменился ли экран (панель навигации появилась/скрылась, повернули,
    /// изменили размер окна). Если изменился — раскладываем заново, когда на поле нет анимации.
    /// </summary>
    private void CheckScreenChanged()
    {
        if (_layoutCam == null || !_layoutCaptured) return;
        if (!_relayoutPending)
        {
            if (Time.unscaledTime < _nextLayoutCheck) return;
            _nextLayoutCheck = Time.unscaledTime + 0.5f;
            float nav = AndroidNavBarBottomPx();
            _relayoutPending = Screen.width != _laidOutW || Screen.height != _laidOutH ||
                               Screen.safeArea != _laidOutSafe || Mathf.Abs(nav - _laidOutNav) > 1f;
            if (!_relayoutPending) return;
        }
        if (_gridManager != null && _gridManager.IsAnimating) return; // дождаться конца хода
        _relayoutPending = false;
        LayoutScreen();
        _background?.FitToCamera();
    }

    private void Start()
    {
        _config = GameConfig.Instance;
        if (_mainCamera == null) _mainCamera = Camera.main;

        // Обучение создаётся само — на сцене его настраивать не нужно
        if (_tutorialManager == null)
            _tutorialManager = new GameObject("TutorialManager").AddComponent<TutorialManager>();

        // Уровни идут строго последовательно, без карты/выбора — продолжаем
        // с последнего незавершённого уровня (сохраняется в LevelProgress).
        // Debug Force Level — отладочный обход для тестирования конкретного уровня из инспектора.
        // Clamp на случай если номер (сохранённый прогресс или инспектор) указывает за пределы
        // реально существующих уровней (например игрок прошёл последний уровень).
        // Страховка: в обычной (не Development) сборке отладочные настройки сцены не действуют никогда —
        // даже если в сборку случайно попала тестовая сцена. Старт — с сохранённого прогресса (новый игрок — с 1-го).
        if (!Debug.isDebugBuild) { _debugForceLevel = false; _debugTestLevel = 0; }

        _levelNumber = _debugForceLevel
            ? ClampToExistingLevel(_levelNumber)
            : ClampToExistingLevel(LevelProgress.MaxUnlocked);

        if (_debugTestLevel > 0) _levelNumber = _debugTestLevel; // для надписи «Level N»
        LoadLevel(_levelNumber);

        // Отладка: стрелки переключения уровней (работают и в сборке на телефоне)
        if (_debugForceLevel && _debugTestLevel <= 0) CreateDebugLevelArrows();
    }

    // ─────────────────────────────────────────
    // ОТЛАДКА: СТРЕЛКИ ПЕРЕКЛЮЧЕНИЯ УРОВНЕЙ
    // ─────────────────────────────────────────

    private readonly List<RectTransform> _debugArrowRects = new List<RectTransform>();

    /// <summary>Нажатие пришлось на отладочную стрелку — в игру (как ход) его не отдаём.</summary>
    private bool IsOverDebugArrow(Vector2 screenPos)
    {
        foreach (var rt in _debugArrowRects)
            if (rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null)) return true;
        return false;
    }

    /// <summary>Перейти на соседний уровень (delta = -1 / +1). Прогресс игрока не сохраняется.</summary>
    public void DebugChangeLevel(int delta)
    {
        int total = GetTotalLevels();
        int next  = Mathf.Clamp(_levelNumber + delta, 1, Mathf.Max(1, total));
        if (next == _levelNumber) return;
        UnsubscribeEvents();
        _levelNumber = next;
        LoadLevel(_levelNumber);
    }

    /// <summary>
    /// Две полупрозрачные стрелки вверху по краям экрана (свой оверлейный канвас поверх игры и обучения).
    /// Создаются только при включённом Debug Force Level.
    /// </summary>
    private void CreateDebugLevelArrows()
    {
        var canvasGo = new GameObject("DebugLevelArrows", typeof(RectTransform));
        var canvas   = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600; // поверх обучения (500)
        canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        Sprite arrow = MakeArrowSprite(64);
        Rect  frame = TutorialManager.PlayFrame(); // вертикальная игровая область 9:16 — не раздуваться в широком окне
        float size = frame.width * 0.075f;
        // Верхний центр, на уровне подписей «Goal» / «Level N» — там пусто (подписи по краям, цели ниже).
        // Подписи прижаты к верху экрана (с учётом выреза камеры), поэтому и стрелки считаем от верха.
        float uiScale = Mathf.Min(Screen.width / DESIGN_WIDTH, Screen.height / DESIGN_HEIGHT);
        float y = Screen.safeArea.yMax - 32f * uiScale;

        void MakeButton(string name, float x, bool flip, int delta)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(canvasGo.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.sizeDelta = Vector2.one * size;
            rt.position  = new Vector3(x, y, 0f);
            rt.localScale = new Vector3(flip ? -1f : 1f, 1f, 1f);
            var img = go.AddComponent<UnityEngine.UI.Image>();
            img.sprite = arrow;
            img.color  = new Color(1f, 1f, 1f, 0.45f);
            var btn = go.AddComponent<UnityEngine.UI.Button>();
            var colors = btn.colors;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.7f);
            colors.pressedColor     = new Color(1f, 1f, 1f, 0.9f);
            btn.colors = colors;
            btn.onClick.AddListener(() => DebugChangeLevel(delta));
            _debugArrowRects.Add(rt);
        }

        float cx = frame.center.x, gap = size * 0.8f;
        MakeButton("PrevLevel", cx - gap, true,  -1);
        MakeButton("NextLevel", cx + gap, false, +1);

        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            Debug.LogWarning("[GameManager] На сцене нет EventSystem — отладочные стрелки не будут нажиматься.");
    }

    /// <summary>Скруглённый треугольник «вправо» в тёмном полупрозрачном круге.</summary>
    private static Sprite MakeArrowSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float px = x + 0.5f - r, py = y + 0.5f - r;
            float d  = Mathf.Sqrt(px * px + py * py) / r;
            float circle = Mathf.Clamp01((1f - d) * r * 0.5f);
            // треугольник: вершина справа, основание слева
            float tx = px / r, ty = Mathf.Abs(py / r);
            bool inTri = tx > -0.32f && tx < 0.42f && ty < (0.42f - tx) * 0.62f;
            Color c = inTri ? Color.white : new Color(0.1f, 0.15f, 0.25f, 0.55f);
            c.a *= circle;
            tex.SetPixel(x, y, c);
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private int _totalLevels = -1;

    /// <summary>Сколько уровней реально лежит в Resources (считается один раз).</summary>
    private int GetTotalLevels()
    {
        if (_totalLevels < 0)
        {
            var all = Resources.LoadAll<LevelData>(_config.levelDataResourcesFolder);
            _totalLevels = all != null ? all.Length : 0;
        }
        return _totalLevels;
    }

    /// <summary>
    /// Номер уровня не ограничен сверху: после последнего готового уровня игра идёт по кругу
    /// (см. AssetLevelFor), а надпись продолжает расти — 101, 102, …
    /// </summary>
    private int ClampToExistingLevel(int levelNumber) => Mathf.Max(1, levelNumber);

    /// <summary>
    /// Какой файл уровня загрузить для номера n. До последнего готового уровня — сам n; дальше по кругу
    /// с GameConfig.loopFromLevel до последнего (там уже открыто всё и сложность на потолке).
    /// Пример при 100 уровнях и цикле с 71: 101 → 71, 130 → 100, 131 → 71.
    /// </summary>
    private int AssetLevelFor(int n)
    {
        int total = GetTotalLevels();
        if (total <= 0 || n <= total) return n;
        int from = Mathf.Clamp(_config.loopFromLevel, 1, total);
        return from + (n - total - 1) % (total - from + 1);
    }

    // ─────────────────────────────────────────
    // ЗАГРУЗКА УРОВНЯ
    // ─────────────────────────────────────────

    private void LoadLevel(int levelNumber)
    {
        string path = _debugTestLevel > 0
            ? $"TestLevels/Level_{_debugTestLevel:D3}"
            : $"{_config.levelDataResourcesFolder}/Level_{AssetLevelFor(levelNumber):D3}";
        _levelData  = Resources.Load<LevelData>(path);

        if (_levelData == null)
        {
            Debug.LogError($"[GameManager] Уровень не найден: Resources/{path}");
            return;
        }

        _levelData.ResetRefillQueues();
        _levelData.ResetBoostQueues();

        InitGoals();

        // Сначала подписываемся — потом Init (иначе первое событие пропустим)
        SubscribeEvents();

        _gridManager.Init(_levelData, _targetColors);
        _toolQueueManager.Init(_levelData);

        // Фон — применяем цвета неба уровня
        if (_background != null)
        {
            if (_levelData.useLevelSky)
                _background.SetSkyColors(_levelData.skyTopColor, _levelData.skyBottomColor);
            _background.InitWind();
        }

        // Туториал — после всего остального
        _tutorialManager?.Init(_levelData, this);

        _winPanel?.SetActive(false);
        _losePanel?.SetActive(false);

        _score        = 0;
        _needlesUsed  = 0;
        _gameOver     = false;
        _inputBlocked = false;

        // Сбрасываем флаги одноразовых триггеров туториала
        _tutorialFirstNeedleFired  = false;
        _tutorialFirstDestroyFired = false;
        _tutorialFirstPaintFired   = false;

        if (_debugLog) Debug.Log($"[GameManager] Уровень {levelNumber} загружен.");
    }

    private void InitGoals()
    {
        _goalProgress.Clear();
        _targetColors.Clear();

        foreach (var goal in _levelData.goals)
        {
            _goalProgress[goal.colorIndex] = goal.count;
            // Цель «птички» — не цвет: шарики со звёздочкой для неё не помечаются
            if (goal.colorIndex != GameConfig.GOAL_BIRD)
                _targetColors.Add(goal.colorIndex);
        }

        _goalPanel?.Init(_levelData.goals, _config);
        _goalPanel?.SetLevelNumber(_levelNumber);
    }

    // ─────────────────────────────────────────
    // ПОДПИСКА / ОТПИСКА СОБЫТИЙ
    // ─────────────────────────────────────────

    private void SubscribeEvents()
    {
        // Отписываемся сначала чтобы не было двойной подписки при рестарте
        UnsubscribeEvents();

        _gridManager.OnGroupDestroyed   += OnGroupDestroyed;
        _gridManager.OnBoostSpawn       += OnBoostSpawn;
        _gridManager.OnGravityComplete  += OnGravityComplete;
        _gridManager.OnTargetStarArrived += OnTargetStarArrived;
        _gridManager.OnBirdFreed         += OnBirdFreed;

        _toolQueueManager.OnQueueEmpty      += OnQueueEmpty;
        _toolQueueManager.OnActiveToolChanged += OnActiveToolChanged;
    }

    private void UnsubscribeEvents()
    {
        if (_gridManager != null)
        {
            _gridManager.OnGroupDestroyed    -= OnGroupDestroyed;
            _gridManager.OnBoostSpawn        -= OnBoostSpawn;
            _gridManager.OnGravityComplete   -= OnGravityComplete;
            _gridManager.OnTargetStarArrived -= OnTargetStarArrived;
            _gridManager.OnBirdFreed         -= OnBirdFreed;
        }

        if (_toolQueueManager != null)
        {
            _toolQueueManager.OnQueueEmpty        -= OnQueueEmpty;
            _toolQueueManager.OnActiveToolChanged -= OnActiveToolChanged;
        }
    }

    private void OnDestroy() => UnsubscribeEvents();

    // ─────────────────────────────────────────
    // ВВОД — новый Input System
    // ─────────────────────────────────────────

    private void Update()
    {
        CheckScreenChanged();

        // Тапы читаем каждый кадр (даже когда ввод закрыт) — чтобы тап, сделанный во время
        // анимации, не «выстрелил» кадром позже. Касания ловятся событиями (TapInput) —
        // короткий тап между кадрами больше не теряется.
        bool tapped = TapInput.TryGetTap(out Vector2 screenPos);

        if (_gameOver || _inputBlocked) return;
        if (_activeTool == null) return;

        // Обучение: на шагах-объяснениях ввод заблокирован; тап «продолжить» в игру не уходит
        if (_tutorialManager != null &&
            (_tutorialManager.BlocksInput || _tutorialManager.InputConsumedThisFrame)) return;

        if (tapped) HandleInput(screenPos);
    }

    private void HandleInput(Vector2 screenPos)
    {
        if (IsOverDebugArrow(screenPos)) return;

        // Переводим экранную позицию в мировую
        // z = расстояние от камеры до плоскости игры
        float distToPlane = Mathf.Abs(_mainCamera.transform.position.z);
        Vector3 worldPos  = _mainCamera.ScreenToWorldPoint(
            new Vector3(screenPos.x, screenPos.y, distToPlane));
        worldPos.z = 0f; // фиксируем Z для 2D

        if (_debugLog)
            Debug.Log($"[GameManager] Клик screenPos={screenPos} worldPos={worldPos}");

        // Находим ячейку
        var (col, row) = _gridManager.WorldToCell(worldPos);

        if (_debugLog)
            Debug.Log($"[GameManager] Ячейка: col={col} row={row}");

        if (col < 0 || row < 0) return;

        // Обучение: на шаге-действии нажать можно только по подсвеченной группе
        if (_tutorialManager != null && !_tutorialManager.AllowsCell(col, row)) return;

        var cell = _gridManager.GetCell(col, row);
        if (cell == null) return;
        if (!cell.IsBall && !cell.IsDestructible) return;

        // Применяем инструмент
        switch (_activeTool.toolType)
        {
            case ToolType.Paint:  ApplyPaint(col, row);  break;
            case ToolType.Needle: ApplyNeedle(col, row); break;
        }
    }

    // ─────────────────────────────────────────
    // ПРИМЕНЕНИЕ ИНСТРУМЕНТОВ
    // ─────────────────────────────────────────

    private void ApplyPaint(int col, int row)
    {
        var cell = _gridManager.GetCell(col, row);
        if (cell == null || (!cell.IsBall && !cell.IsBoost)) return;

        if (cell.colorIndex == _activeTool.colorIndex)
        {
            if (_debugLog) Debug.Log("[GameManager] Тот же цвет — пропускаем");
            return;
        }

        int painted = _gridManager.ApplyPaint(col, row, _activeTool.colorIndex, _targetColors);
        if (painted == 0) return;

        SoundManager.Instance?.PlayPaint();

        if (_debugLog) Debug.Log($"[GameManager] Перекрашено {painted} шариков");

        // Туториальный триггер
        if (!_tutorialFirstPaintFired)
        {
            _tutorialFirstPaintFired = true;
            _tutorialManager?.OnFirstPaint();
        }

        _toolQueueManager.ConsumeActive();
        _tutorialManager?.NotifyPlayerAction();
    }

    private void ApplyNeedle(int col, int row)
    {
        var cell = _gridManager.GetCell(col, row);
        if (cell == null || !cell.IsDestructible) return;

        _gridManager.ApplyNeedle(col, row, _targetColors,
            colorIdx => _goalPanel != null ? _goalPanel.GetGoalWorldPos(colorIdx) : Vector3.zero);

        // ApplyNeedle мог ничего не сделать (пустая группа). Блокируем
        // ввод и тратим инструмент только если анимация реально стартовала.
        if (!_gridManager.IsAnimating) return;

        _inputBlocked = true;
        _needlesUsed++;
        _toolQueueManager.ConsumeActive();
        _tutorialManager?.NotifyPlayerAction();
    }

    // ─────────────────────────────────────────
    // СОБЫТИЯ ОТ GridManager
    // ─────────────────────────────────────────

    private void OnGroupDestroyed(List<BallCell> destroyed)
    {
        foreach (var cell in destroyed)
        {
            if (cell == null || cell.IsIndestructible || cell.IsEmpty || !cell.IsDestructible) continue;

            _score += _config.pointsPerBall;

            // Целевые шарики (со звёздочкой) засчитываются когда звезда долетит до иконки (OnTargetStarArrived).
            // Не-целевые шарики нужного цвета засчитываются сразу.
            if (!cell.isTarget && _goalProgress.ContainsKey(cell.colorIndex))
            {
                _goalProgress[cell.colorIndex] =
                    Mathf.Max(0, _goalProgress[cell.colorIndex] - 1);
                _goalPanel?.UpdateGoal(cell.colorIndex, _goalProgress[cell.colorIndex]);
                if (_goalProgress[cell.colorIndex] == 0)
                {
                    _targetColors.Remove(cell.colorIndex);
                    _gridManager.ClearTargetsForColor(cell.colorIndex);
                }
            }
        }

        // Туториальный триггер — первое уничтожение
        if (!_tutorialFirstDestroyFired)
        {
            _tutorialFirstDestroyFired = true;
            _tutorialManager?.OnFirstDestroy();
        }

        CheckWinCondition();
    }

    // Звёздочка целевого шарика долетела до иконки цели — засчитываем прогресс
    private void OnTargetStarArrived(int colorIndex)
    {
        if (!_goalProgress.ContainsKey(colorIndex)) return;
        _goalProgress[colorIndex] = Mathf.Max(0, _goalProgress[colorIndex] - 1);
        _goalPanel?.UpdateGoal(colorIndex, _goalProgress[colorIndex]);
        if (_goalProgress[colorIndex] == 0)
        {
            _targetColors.Remove(colorIndex);
            _gridManager.ClearTargetsForColor(colorIndex);
        }
        CheckWinCondition();

        // Если очередь уже пуста и больше нет летящих звёзд — это последний шанс выиграть
        if (!AllGoalsDone() && _toolQueueManager.IsEmpty && !_gridManager.HasFlyingStars)
            ShowLose();
    }

    // Птичка вылетела за верх экрана — засчитываем в цель «птички»
    private void OnBirdFreed()
    {
        int key = GameConfig.GOAL_BIRD;
        if (_goalProgress.ContainsKey(key))
        {
            _goalProgress[key] = Mathf.Max(0, _goalProgress[key] - 1);
            _goalPanel?.UpdateGoal(key, _goalProgress[key]);
            _goalPanel?.PunchGoal(key);
        }
        CheckWinCondition();

        if (!AllGoalsDone() && _toolQueueManager.IsEmpty && !_gridManager.HasFlyingStars && !_gridManager.IsAnimating)
            ShowLose();
    }

    private void OnBoostSpawn(int col, int row, BoostType boostType)
    {
        // Сама буст-ячейка уже создана GridManager — это событие чисто информационное.
        if (_debugLog)
            Debug.Log($"[GameManager] Буст {boostType} заспавнен в ({col},{row})");
    }

    private void OnGravityComplete()
    {
        _inputBlocked = false;

        // Обновляем базовые позиции шариков для ветра
        _background?.RefreshAllSwayBases();

        if (_toolQueueManager.IsEmpty && !AllGoalsDone() && !_gridManager.HasFlyingStars)
            ShowLose();
    }

    // ─────────────────────────────────────────
    // СОБЫТИЯ ОТ ToolQueueManager
    // ─────────────────────────────────────────

    private void OnQueueEmpty()
    {
        if (!_gridManager.IsAnimating && !AllGoalsDone() && !_gridManager.HasFlyingStars)
            ShowLose();
    }

    private void OnActiveToolChanged(ToolEntry tool)
    {
        _activeTool = tool;

        if (_debugLog)
            Debug.Log($"[GameManager] Активный инструмент: " +
                      $"{(tool == null ? "NULL" : tool.toolType.ToString())} " +
                      $"color={tool?.colorIndex}");

        // Туториальный триггер — первая иголка стала активной
        if (tool != null && tool.toolType == ToolType.Needle && !_tutorialFirstNeedleFired)
        {
            _tutorialFirstNeedleFired = true;
            _tutorialManager?.OnFirstNeedle();
        }
    }

    // ─────────────────────────────────────────
    // ПРОВЕРКА УСЛОВИЙ
    // ─────────────────────────────────────────

    private bool AllGoalsDone()
    {
        foreach (var kv in _goalProgress)
            if (kv.Value > 0) return false;
        return true;
    }

    private void CheckWinCondition()
    {
        if (AllGoalsDone()) ShowWin();
    }

    // ─────────────────────────────────────────
    // ПОБЕДА / ПОРАЖЕНИЕ
    // ─────────────────────────────────────────

    private void ShowWin()
    {
        if (_gameOver) return;
        _gameOver     = true;
        _inputBlocked = true;

        int stars = CalcStars();
        SaveLevelProgress(stars);

        if (_debugLog) Debug.Log($"[GameManager] ПОБЕДА! Счёт={_score} Звёзды={stars}");

        // Останавливаем пополнение — при победе новые шарики не нужны
        _gridManager.SetSkipRefill(true);

        // Сначала анимация — потом панель
        if (_winAnimation != null)
            _winAnimation.Play(() => ShowWinPanel(stars));
        else
            ShowWinPanel(stars);
    }

    private void ShowWinPanel(int stars)
    {
        if (_winPanel != null)
        {
            _winPanel.SetActive(true);
            _winPanel.GetComponent<WinPanel>()?.Show(_score, stars, _levelNumber);
        }
    }

    private void ShowLose()
    {
        if (_gameOver) return;
        _gameOver     = true;
        _inputBlocked = true;

        if (_debugLog) Debug.Log($"[GameManager] ПОРАЖЕНИЕ. Счёт={_score}");

        if (_losePanel != null)
        {
            _losePanel.SetActive(true);
            _losePanel.GetComponent<LosePanel>()?.Show(_score, _levelNumber);
        }
    }

    // ─────────────────────────────────────────
    // ЗВЁЗДЫ
    // ─────────────────────────────────────────

    private int CalcStars()
    {
        // Новая система (уровни, для которых LevelGeneratorWindow + LevelSolver рассчитали оптимум):
        // считаем по числу ПОТРАЧЕННЫХ ИГЛ относительно оптимума, а не по доле оставшейся очереди.
        if (_levelData.optimalNeedleCount > 0)
        {
            int extraNeedles = _needlesUsed - _levelData.optimalNeedleCount;
            if (_levelData.HasFog()) extraNeedles -= _config.fogExtraNeedles; // игрок не видит скрытые цвета — даём запас
            if (extraNeedles <= _config.threeStarsExtraNeedles) return 3;
            if (extraNeedles <= _config.twoStarsExtraNeedles)   return 2;
            return 1;
        }

        // Легаси-уровни без рассчитанного оптимума — старая формула по доле очереди.
        if (_toolQueueManager.TotalInQueue == 0) return 1;

        float fraction = (float)_toolQueueManager.Remaining /
                         _toolQueueManager.TotalInQueue;

        if (fraction >= _config.threeStarsQueueFraction) return 3;
        if (fraction >= _config.twoStarsQueueFraction)   return 2;
        return 1;
    }

    // ─────────────────────────────────────────
    // СОХРАНЕНИЕ
    // ─────────────────────────────────────────

    private void SaveLevelProgress(int stars)
    {
        // В отладочном режиме (выбор уровня стрелками/из инспектора) прогресс игрока не трогаем
        if (_debugForceLevel || _debugTestLevel > 0) return;
        LevelProgress.SaveResult(_levelNumber, stars);
    }

    // ─────────────────────────────────────────
    // КНОПКИ UI
    // ─────────────────────────────────────────

    public void OnNextLevel()
    {
        UnsubscribeEvents();
        // После последнего готового уровня номер растёт дальше, а файлы уровней идут по кругу (AssetLevelFor)
        _levelNumber = ClampToExistingLevel(_levelNumber + 1);
        LoadLevel(_levelNumber);
    }

    public void OnRestart()
    {
        UnsubscribeEvents();
        LoadLevel(_levelNumber);
    }
}
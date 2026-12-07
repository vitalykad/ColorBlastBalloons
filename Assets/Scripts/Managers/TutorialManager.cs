// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Managers/TutorialManager.cs                     │
// │                                                                      │
// │ Сценарное обучение с маскотом-птичкой. НИЧЕГО НАСТРАИВАТЬ НА СЦЕНЕ   │
// │ НЕ НУЖНО: GameManager сам создаёт TutorialManager, а тот — свой      │
// │ оверлейный канвас (затемнение с вырезами, маскот, облачко, тап).     │
// │ Спрайты маскота: Resources/Tutorial/Mascot (Mascot_talk,             │
// │ Mascot_talk_open, Mascot_happy, Mascot_angry).                       │
// │                                                                      │
// │ Шаги — LevelData.tutorialSteps, идут строго по порядку:              │
// │   Info   — объяснение, тап в любом месте → дальше (тап во время      │
// │            печати текста сначала допечатывает его);                  │
// │   Action — затемнено всё, кроме нужной группы; палец-индикатор;      │
// │            нажать можно ТОЛЬКО по группе в actionCell;               │
// │   Auto   — само уходит через autoDuration.                           │
// │ Шаг с trigger ≠ OnLevelStart ждёт соответствующего игрового события. │
// │ Показывается при КАЖДОМ запуске уровня с обучением (без запоминания).│
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;
using System.Collections.Generic;

public class TutorialManager : MonoBehaviour
{
    // ─────────────────────────────────────────
    // НАСТРОЙКИ
    // ─────────────────────────────────────────
    [Header("Look")]
    [SerializeField] private Color _dimColor     = new Color(0.04f, 0.07f, 0.16f, 0.72f);
    [Tooltip("Скорость печати текста, символов в секунду")]
    [SerializeField] private float _typeSpeed    = 40f;
    [Tooltip("Частота «клюва» маскота, пока он говорит (кадров/сек)")]
    [SerializeField] private float _beakFps      = 9f;
    [Tooltip("Ширина маскота — доля ширины экрана")]
    [SerializeField] private float _mascotWidth  = 0.27f;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private LevelData          _level;
    private GameManager        _gm;
    private GridManager        _grid;
    private ToolQueueManager   _queue;
    private TutorialStep       _current;
    private readonly HashSet<TutorialTrigger> _fired = new HashSet<TutorialTrigger>();
    private HashSet<(int, int)> _allowedCells;
    private bool _tapped, _actionDone;
    private bool _running; // сценарий обучения ещё не закончен
    private int  _consumedFrame = -1;
    private float _stepShownAt;
    private Coroutine _run, _talk, _tapAnim, _poseAnim;

    /// <summary>Обучение сейчас показывает шаг.</summary>
    public bool IsActive => _current != null;
    /// <summary>
    /// Пока обучение идёт, в игру пропускается ТОЛЬКО один ход — в подсвеченную группу на шаге-действии.
    /// Всё остальное время (объяснения, паузы между шагами, анимация после хода) ввод закрыт —
    /// иначе лишний тап сбивает заранее спроектированную очередь инструментов.
    /// </summary>
    public bool BlocksInput => _running && !(_current != null && _current.kind == TutorialStepKind.Action && !_actionDone);
    /// <summary>Этот кадр нажатие уже ушло на «продолжить» — игре его не отдавать.</summary>
    public bool InputConsumedThisFrame => _consumedFrame == Time.frameCount;

    /// <summary>Можно ли сейчас нажать на клетку (во время Action-шага — только по нужной группе).</summary>
    public bool AllowsCell(int col, int row)
    {
        if (!_running) return true;
        if (_current == null || _current.kind != TutorialStepKind.Action || _actionDone) return false;
        return _allowedCells != null && _allowedCells.Contains((col, row));
    }

    // ─────────────────────────────────────────
    // UI
    // ─────────────────────────────────────────
    private Canvas          _canvas;
    private RectTransform   _root;
    private RawImage        _dim;
    private Texture2D       _dimTex;
    private RectTransform   _mascotRt;
    private Image           _mascotImg;
    private RectTransform   _bubbleRt;
    private Image           _bubbleTail;
    private TextMeshProUGUI _text;
    private TextMeshProUGUI _hint;
    private RectTransform   _tapRt;
    private Image           _tapRing, _tapRing2, _tapDot, _tapHand;
    private Sprite _sTalk, _sTalkOpen, _sHappy, _sAngry, _sCircle, _sRing, _sBubble, _sSquare;
    private bool _mascotShown;

    // ─────────────────────────────────────────
    // ИНИЦИАЛИЗАЦИЯ
    // ─────────────────────────────────────────

    public void Init(LevelData levelData, GameManager gameManager)
    {
        if (_run != null) StopCoroutine(_run);
        StopAnim(ref _talk); StopAnim(ref _tapAnim); StopAnim(ref _poseAnim);
        _level   = levelData;
        _gm      = gameManager;
        _grid    = gameManager != null ? gameManager.Grid : null;
        _queue   = gameManager != null ? gameManager.ToolQueue : null;
        _current = null;
        _running = false;
        _actionDone = false;
        _fired.Clear();

        BuildUI();
        HideAll(instant: true);

        if (levelData == null || !levelData.hasTutorial ||
            levelData.tutorialSteps == null || levelData.tutorialSteps.Count == 0) return;

        _run = StartCoroutine(RunSequence(levelData.tutorialSteps));
    }

    // Игровые события (вызывает GameManager)
    public void OnFirstNeedle()  => _fired.Add(TutorialTrigger.OnFirstNeedle);
    public void OnFirstDestroy() => _fired.Add(TutorialTrigger.OnFirstDestroy);
    public void OnFirstPaint()   => _fired.Add(TutorialTrigger.OnFirstPaint);
    public void OnBoostAppear()  => _fired.Add(TutorialTrigger.OnBoostAppear);
    public void OnBoostInQueue() => _fired.Add(TutorialTrigger.OnBoostInQueue);

    /// <summary>Игрок сделал ход (краска или игла) — для Action-шага.</summary>
    public void NotifyPlayerAction()
    {
        if (_current != null && _current.kind == TutorialStepKind.Action) _actionDone = true;
    }

    // ─────────────────────────────────────────
    // СЦЕНАРИЙ
    // ─────────────────────────────────────────

    private IEnumerator RunSequence(List<TutorialStep> steps)
    {
        _running = true;   // с первого кадра уровня ввод под контролем обучения
        yield return null; // дождаться построения сетки и очереди

        for (int i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.trigger != TutorialTrigger.OnLevelStart)
                yield return new WaitUntil(() => _fired.Contains(step.trigger));
            if (step.delayBefore > 0f) yield return new WaitForSeconds(step.delayBefore);
            if (step.kind == TutorialStepKind.Action)
                yield return new WaitUntil(() => _grid == null || !_grid.IsAnimating);

            yield return ShowStep(step);

            switch (step.kind)
            {
                case TutorialStepKind.Info:
                    _tapped = false;
                    yield return new WaitUntil(() => _tapped);
                    break;

                case TutorialStepKind.Action:
                    yield return new WaitUntil(() => _actionDone);
                    // ход сделан: убираем затемнение и палец сразу, ждём окончания анимации хода
                    _dim.gameObject.SetActive(false);
                    StopAnim(ref _tapAnim); _tapRt.gameObject.SetActive(false);
                    _bubbleRt.gameObject.SetActive(false);
                    yield return new WaitForSeconds(0.15f);
                    yield return new WaitUntil(() => _grid == null || !_grid.IsAnimating);
                    yield return new WaitForSeconds(0.35f); // волна краски / звёздочки
                    break;

                case TutorialStepKind.Auto:
                    yield return new WaitForSeconds(Mathf.Max(0.2f, step.autoDuration));
                    break;
            }

            bool nextHasMascot = i + 1 < steps.Count && steps[i + 1].mascot != MascotPose.None;
            EndStep(keepMascot: nextHasMascot);
        }

        // конец обучения — ввод снова свободный
        _current = null;
        _running = false;
        if (_mascotShown) yield return MascotExit();
        HideAll(instant: true);
    }

    private IEnumerator ShowStep(TutorialStep step)
    {
        _actionDone = false;
        _current = step;
        _stepShownAt = Time.time;

        // 1. Вырезы в затемнении
        var holes = CollectHoles(step, out _allowedCells);
        if (step.dim) { DrawDim(holes); _dim.gameObject.SetActive(true); }
        else _dim.gameObject.SetActive(false);

        // 3. Палец-индикатор на группе действия
        StopAnim(ref _tapAnim);
        _tapRt.gameObject.SetActive(false);
        if (step.kind == TutorialStepKind.Action && step.actionCell.x >= 0 && _grid != null)
        {
            _tapRt.position = CellScreenPos(step.actionCell.x, step.actionCell.y);
            _tapRt.gameObject.SetActive(true);
            _tapAnim = StartCoroutine(TapIndicatorRoutine());
        }

        // 4. Маскот + облачко с текстом
        if (step.mascot == MascotPose.None || string.IsNullOrEmpty(step.message))
        {
            if (_mascotShown) yield return MascotExit();
            _bubbleRt.gameObject.SetActive(false);
            yield break;
        }

        Vector3 prevPos = _mascotRt.position;
        bool    wasShown = _mascotShown;
        PlaceMascot(holes);
        if (!_mascotShown) yield return MascotEnter(step.mascot);
        else if (wasShown && (prevPos - _mascotRt.position).sqrMagnitude > 4f)
        {
            // маскот перелетает к новому месту показа — взгляд следует за ним
            StopAnim(ref _poseAnim);
            _bubbleRt.gameObject.SetActive(false);
            yield return MascotMove(prevPos, _mascotRt.position);
        }
        SetPose(step.mascot, mouthOpen: false);
        StartPoseAnim(step.mascot);

        _bubbleRt.gameObject.SetActive(true);
        _hint.gameObject.SetActive(step.kind == TutorialStepKind.Info);
        StopAnim(ref _talk);
        _talk = StartCoroutine(TypeRoutine(step));
    }

    private void EndStep(bool keepMascot)
    {
        StopAnim(ref _talk); StopAnim(ref _tapAnim);
        _dim.gameObject.SetActive(false);
        _tapRt.gameObject.SetActive(false);
        _bubbleRt.gameObject.SetActive(false);
        if (!keepMascot) { StopAnim(ref _poseAnim); _mascotRt.gameObject.SetActive(false); _mascotShown = false; }
        _current = null;
        _allowedCells = null;
    }

    /// <summary>Тап «продолжить» на Info-шаге — читаем ввод напрямую (не зависит от EventSystem на сцене).</summary>
    private void Update()
    {
        if (_current == null || _current.kind != TutorialStepKind.Info) return;
        bool pressed = TapInput.Taps.Count > 0; // события касаний — короткий тап не теряется
        if (pressed && Time.time - _stepShownAt > 0.25f) OnTapContinue(); // защита от случайного двойного тапа
    }

    private void OnTapContinue()
    {
        _consumedFrame = Time.frameCount;
        // Один тап — сразу дальше (раньше первый тап только допечатывал текст, и казалось, что нажатие не сработало)
        _tapped = true;
    }

    // ─────────────────────────────────────────
    // ВЫРЕЗЫ (экранные прямоугольники)
    // ─────────────────────────────────────────

    private List<Rect> CollectHoles(TutorialStep step, out HashSet<(int, int)> allowed)
    {
        var holes = new List<Rect>();
        allowed = null;

        if (step.spotGoalPanel)
        {
            var gp = FindAnyObjectByType<GoalPanel>();
            if (gp != null) AddIfValid(holes, ScreenRectOf(gp.transform), 10f);
        }
        if (step.spotToolQueue && _queue != null)
        {
            AddIfValid(holes, ScreenRectOf(_queue.QueueContainer != null ? _queue.QueueContainer : _queue.transform), 10f);
            // вместе с очередью — стрелка со счётчиком оставшихся инструментов (стрелка чуть больше текста)
            if (_queue.RemainingCountLabel != null)
                AddIfValid(holes, ScreenRectOf(_queue.RemainingCountLabel.transform), PlayFrame().width * 0.03f);
        }
        bool spotTool = step.spotActiveTool || step.kind == TutorialStepKind.Action; // на шаге-действии виден инструмент, которым ходим
        if (spotTool && _queue != null && _queue.ActiveIcon != null)
            AddIfValid(holes, ScreenRectOf(_queue.ActiveIcon), 14f);

        if (_grid != null)
        {
            if (step.spotTargetBalls)
                for (int c = 0; c < _grid.Columns; c++)
                for (int r = 0; r < _grid.Rows; r++)
                {
                    var cell = _grid.GetCell(c, r);
                    if (cell != null && cell.isTarget && (cell.IsBall || cell.IsBoost)) holes.Add(CellScreenRect(c, r));
                }

            if (step.spotFog)
                for (int c = 0; c < _grid.Columns; c++)
                for (int r = 0; r < _grid.Rows; r++)
                    if (_grid.IsFogged(c, r)) holes.Add(CellScreenRect(c, r));

            if (step.spotBlocks)
                for (int c = 0; c < _grid.Columns; c++)
                for (int r = 0; r < _grid.Rows; r++)
                {
                    var cell = _grid.GetCell(c, r);
                    if (cell != null && cell.IsIndestructible) holes.Add(CellScreenRect(c, r));
                }

            foreach (var g in step.spotGroups)
                foreach (var (c, r) in GroupOrBirdColumn(g.x, g.y)) holes.Add(CellScreenRect(c, r));

            if (step.kind == TutorialStepKind.Action && step.actionCell.x >= 0)
            {
                allowed = new HashSet<(int, int)>();
                foreach (var cr in _grid.FloodFill(step.actionCell.x, step.actionCell.y))
                {
                    allowed.Add(cr);
                    holes.Add(CellScreenRect(cr.col, cr.row));
                }
            }
        }
        return holes;
    }

    private static void AddIfValid(List<Rect> holes, Rect r, float pad)
    {
        if (r.width <= 0f || r.height <= 0f) return;
        holes.Add(new Rect(r.xMin - pad, r.yMin - pad, r.width + 2 * pad, r.height + 2 * pad));
    }

    /// <summary>Группа шариков по клетке; для птички — птичка и столбец над ней.</summary>
    private List<(int col, int row)> GroupOrBirdColumn(int col, int row)
    {
        var res = new List<(int, int)>();
        var cell = _grid.GetCell(col, row);
        if (cell == null) return res;
        if (cell.IsBird)
        {
            for (int r = 0; r <= row; r++) res.Add((col, r));
            return res;
        }
        foreach (var cr in _grid.FloodFill(col, row)) res.Add(cr);
        if (res.Count == 0) res.Add((col, row));
        return res;
    }

    private Vector3 CellScreenPos(int col, int row)
    {
        var cam = Camera.main;
        return cam != null ? cam.WorldToScreenPoint(_grid.CellWorldPos(col, row)) : Vector3.zero;
    }

    private Rect CellScreenRect(int col, int row)
    {
        var cam = Camera.main;
        if (cam == null) return new Rect();
        Vector3 c = cam.WorldToScreenPoint(_grid.CellWorldPos(col, row));
        Vector3 e = cam.WorldToScreenPoint(_grid.CellWorldPos(col, row) + Vector3.right * _grid.Step * 0.5f);
        float half = Mathf.Abs(e.x - c.x) * 1.04f; // на всю клетку — соседние клетки группы сливаются в одну область
        return new Rect(c.x - half, c.y - half, half * 2f, half * 2f);
    }

    /// <summary>Экранный прямоугольник объекта: UI (RectTransform в канвасе) или спрайты/рендереры.</summary>
    private Rect ScreenRectOf(Transform t)
    {
        bool any = false;
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        var corners = new Vector3[4];

        foreach (var g in t.GetComponentsInChildren<Graphic>())
        {
            if (!g.enabled || !g.gameObject.activeInHierarchy) continue;
            var canvas = g.canvas != null ? g.canvas.rootCanvas : null;
            Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            g.rectTransform.GetWorldCorners(corners);
            foreach (var w in corners)
            {
                Vector2 s = RectTransformUtility.WorldToScreenPoint(uiCam, w);
                min = Vector2.Min(min, s); max = Vector2.Max(max, s); any = true;
            }
        }
        var cam = Camera.main;
        if (cam != null)
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                var b = r.bounds;
                Vector2 a = cam.WorldToScreenPoint(b.min), c = cam.WorldToScreenPoint(b.max);
                min = Vector2.Min(min, Vector2.Min(a, c)); max = Vector2.Max(max, Vector2.Max(a, c)); any = true;
            }
        return any ? Rect.MinMaxRect(min.x, min.y, max.x, max.y) : new Rect();
    }

    /// <summary>
    /// Затемнение — текстура в 1/4 разрешения экрана: тёмная везде, прозрачная (с мягким краем
    /// и скруглением) внутри вырезов. Перерисовывается один раз на шаг.
    /// </summary>
    private void DrawDim(List<Rect> holes)
    {
        int w = Mathf.Max(16, Screen.width / 4), h = Mathf.Max(16, Screen.height / 4);
        if (_dimTex == null || _dimTex.width != w || _dimTex.height != h)
        {
            if (_dimTex != null) Destroy(_dimTex);
            _dimTex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            _dim.texture = _dimTex;
        }
        float sx = (float)w / Screen.width, sy = (float)h / Screen.height;
        var px = new Color32[w * h];
        byte baseA = (byte)(_dimColor.a * 255f);
        Color32 dc = new Color32((byte)(_dimColor.r * 255), (byte)(_dimColor.g * 255), (byte)(_dimColor.b * 255), baseA);

        // вырезы в координатах текстуры
        var hr = new List<Rect>(holes.Count);
        foreach (var r in holes) hr.Add(new Rect(r.x * sx, r.y * sy, r.width * sx, r.height * sy));
        // Единая область выреза: закрашиваем все вырезы в маску, размываем и режем по середине размытия.
        // Получается цельная фигура: ровные края, скруглённые внешние углы и плавно залитые внутренние —
        // без швов и «зубцов» на стыках соседних клеток.
        float cellTex = float.MaxValue; // размер самого мелкого выреза (обычно клетка поля)
        foreach (var r in hr) cellTex = Mathf.Min(cellTex, Mathf.Min(r.width, r.height));
        if (cellTex == float.MaxValue) cellTex = 8f;
        int blurR = Mathf.Max(1, Mathf.RoundToInt(cellTex * 0.22f));

        var mask = new float[w * h];
        foreach (var r in hr)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt(r.xMin)), x1 = Mathf.Min(w - 1, Mathf.CeilToInt(r.xMax));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(r.yMin)), y1 = Mathf.Min(h - 1, Mathf.CeilToInt(r.yMax));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                mask[y * w + x] = 1f;
        }
        // два прохода «бокс»-размытия по каждой оси ≈ гауссово
        var tmp = new float[w * h];
        for (int pass = 0; pass < 2; pass++)
        {
            BoxBlur(mask, tmp, w, h, blurR, horizontal: true);
            BoxBlur(tmp, mask, w, h, blurR, horizontal: false);
        }

        for (int i = 0; i < w * h; i++)
        {
            float inside = Mathf.Clamp01((mask[i] - 0.35f) / 0.3f);
            inside = inside * inside * (3f - 2f * inside);  // мягкий, но чёткий край
            float k = 1f - inside;                           // 1 — темно, 0 — вырез
            px[i] = new Color32(dc.r, dc.g, dc.b, (byte)(baseA * k));
        }
        _dimTex.SetPixels32(px);
        _dimTex.Apply();
    }

    /// <summary>Скользящее среднее по строкам или столбцам (радиус r) — для размытия маски выреза.</summary>
    private static void BoxBlur(float[] src, float[] dst, int w, int h, int r, bool horizontal)
    {
        int len = horizontal ? w : h, lines = horizontal ? h : w;
        float inv = 1f / (2 * r + 1);
        for (int line = 0; line < lines; line++)
        {
            float acc = 0f;
            for (int i = -r; i <= r; i++)
            {
                int j = Mathf.Clamp(i, 0, len - 1);
                acc += src[horizontal ? line * w + j : j * w + line];
            }
            for (int i = 0; i < len; i++)
            {
                dst[horizontal ? line * w + i : i * w + line] = acc * inv;
                int add = Mathf.Clamp(i + r + 1, 0, len - 1), sub = Mathf.Clamp(i - r, 0, len - 1);
                acc += src[horizontal ? line * w + add : add * w + line] - src[horizontal ? line * w + sub : sub * w + line];
            }
        }
    }

    private static float RoundedRectDistance(Vector2 p, Rect r, float radius)
    {
        radius = Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f);
        Vector2 c = r.center;
        Vector2 half = new Vector2(r.width * 0.5f - radius, r.height * 0.5f - radius);
        Vector2 q = new Vector2(Mathf.Abs(p.x - c.x) - half.x, Mathf.Abs(p.y - c.y) - half.y);
        Vector2 outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f));
        return outside.magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
    }

    // ─────────────────────────────────────────
    // МАСКОТ И ОБЛАЧКО
    // ─────────────────────────────────────────

    /// <summary>Маскот — внизу (над очередью) или вверху (под целями): там, где он меньше закрывает вырезы.</summary>
    /// <summary>
    /// Эталонная область 9:16 (1080×1920), вписанная в экран целиком и по центру — та же, под которую
    /// GameManager подгоняет камеру и UI. На вытянутом телефоне сверху/снизу остаются поля,
    /// на широком экране — по бокам. От неё считаются размеры и позиции обучения и отладочных стрелок.
    /// </summary>
    public static Rect PlayFrame()
    {
        float W = Screen.width, H = Screen.height;
        float fw = Mathf.Min(W, H * 9f / 16f);
        float fh = fw * 16f / 9f;
        return new Rect((W - fw) * 0.5f, (H - fh) * 0.5f, fw, fh);
    }

    /// <summary>Маскот — внизу (над очередью) или вверху (под целями): там, где он меньше закрывает вырезы.</summary>
    private void PlaceMascot(List<Rect> holes)
    {
        Rect  f  = PlayFrame();
        float W  = f.width, H = f.height, x0 = f.x, y0 = f.y;
        float mw = W * _mascotWidth;
        float mh = _sTalk != null ? mw * _sTalk.rect.height / _sTalk.rect.width : mw;
        _mascotRt.sizeDelta = new Vector2(mw, mh);

        float margin = W * 0.03f;

        // облачко справа от маскота: размеры по тексту
        float bx = x0 + margin + mw + W * 0.02f;
        float bw = x0 + W - bx - margin;
        _text.fontSize = W * 0.043f;
        _hint.fontSize = W * 0.03f;
        float tw  = bw - W * 0.07f;
        string msg = _current != null ? _current.message : "";
        float th  = Mathf.Max(_text.GetPreferredValues(msg, tw, 0f).y, _text.fontSize * 1.2f);
        float pad = W * 0.035f;
        bool  hint = _current != null && _current.kind == TutorialStepKind.Info;
        float bh  = pad + th + (hint ? _hint.fontSize * 1.6f : 0f) + pad * 0.8f;

        // где встать: вплотную к тому, что показываем (сверху или снизу от подсвеченного), чтобы
        // взгляд шёл от птички прямо к нужному месту. Блок «маскот + облачко» относительно y (низ маскота):
        float blockBot = Mathf.Min(0f, mh * 0.62f - bh * 0.5f), blockTop = Mathf.Max(mh, mh * 0.62f + bh * 0.5f);
        float y = PickMascotY(holes, x0 + margin, W - 2f * margin, blockBot, blockTop, W * 0.03f, margin);
        if (float.IsNaN(y))
        {
            // подсвечено почти всё поле (или ничего) — внизу или вверху, где меньше перекрытие с вырезами
            float lowY = y0 + H * 0.14f, highY = y0 + H * 0.62f;
            Rect low  = new Rect(x0 + margin, lowY + blockBot,  W - 2 * margin, blockTop - blockBot);
            Rect high = new Rect(x0 + margin, highY + blockBot, W - 2 * margin, blockTop - blockBot);
            y = Overlap(low, holes) <= Overlap(high, holes) ? lowY : highY;
        }

        // облачко центром на уровне «головы» маскота; не вылезать за верх/низ экрана
        float by = y + mh * 0.62f;
        float overTop = by + bh * 0.5f - (Screen.height - margin);
        if (overTop > 0f) { y -= overTop; by -= overTop; }
        float underBottom = margin - (by - bh * 0.5f);
        if (underBottom > 0f) { y += underBottom; by += underBottom; }

        _mascotRt.position = new Vector3(x0 + margin + mw * 0.5f, y, 0f); // pivot — низ по центру
        _bubbleRt.sizeDelta = new Vector2(bw, bh);
        _text.rectTransform.sizeDelta = new Vector2(tw, th);
        _text.rectTransform.anchoredPosition = new Vector2(0f, -pad);
        _hint.rectTransform.offsetMin = new Vector2(pad, pad * 0.6f);
        _hint.rectTransform.offsetMax = new Vector2(-pad, pad * 0.6f + _hint.fontSize * 1.3f);
        _bubbleRt.position = new Vector3(bx + bw * 0.5f, by, 0f);
        _bubbleTail.rectTransform.sizeDelta = Vector2.one * W * 0.045f;
    }

    /// <summary>
    /// Высота низа маскота, при которой блок «маскот + облачко» стоит вплотную под или над подсвеченной
    /// областью и помещается на экран. Из двух вариантов — с меньшим перекрытием вырезов, при равенстве —
    /// ближе к центру экрана (под верхним объектом, над нижним). NaN — подходящего места рядом нет.
    /// </summary>
    private static float PickMascotY(List<Rect> holes, float bx, float bw, float blockBot, float blockTop, float gap, float margin)
    {
        if (holes == null || holes.Count == 0) return float.NaN;
        Rect focus = holes[0];
        foreach (var h in holes) focus = Rect.MinMaxRect(Mathf.Min(focus.xMin, h.xMin), Mathf.Min(focus.yMin, h.yMin),
                                                         Mathf.Max(focus.xMax, h.xMax), Mathf.Max(focus.yMax, h.yMax));
        float below = focus.yMin - gap - blockTop;
        float above = focus.yMax + gap - blockBot;
        bool okBelow = below + blockBot >= margin;
        bool okAbove = above + blockTop <= Screen.height - margin;
        if (!okBelow && !okAbove) return float.NaN;
        if (okBelow != okAbove) return okBelow ? below : above;
        float ovB = Overlap(new Rect(bx, below + blockBot, bw, blockTop - blockBot), holes);
        float ovA = Overlap(new Rect(bx, above + blockBot, bw, blockTop - blockBot), holes);
        if (Mathf.Abs(ovB - ovA) > 1f) return ovB < ovA ? below : above;
        return focus.center.y > Screen.height * 0.5f ? below : above;
    }

    private IEnumerator MascotMove(Vector3 from, Vector3 to)
    {
        float t = 0f, dur = 0.3f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float p = EaseInOut(t / dur);
            _mascotRt.position = Vector3.Lerp(from, to, p) + Vector3.up * Mathf.Sin(p * Mathf.PI) * Screen.height * 0.02f; // лёгкая дуга
            yield return null;
        }
        _mascotRt.position = to;
    }

    private static float Overlap(Rect a, List<Rect> holes)
    {
        float s = 0f;
        foreach (var h in holes)
        {
            float w = Mathf.Min(a.xMax, h.xMax) - Mathf.Max(a.xMin, h.xMin);
            float hh = Mathf.Min(a.yMax, h.yMax) - Mathf.Max(a.yMin, h.yMin);
            if (w > 0 && hh > 0) s += w * hh;
        }
        return s;
    }

    private void SetPose(MascotPose pose, bool mouthOpen)
    {
        _mascotImg.sprite = pose switch
        {
            MascotPose.Happy => _sHappy,
            MascotPose.Angry => _sAngry,
            _ => mouthOpen ? _sTalkOpen : _sTalk,
        };
    }

    /// <summary>Печать текста; пока печатается — маскот «говорит» (клюв открывается-закрывается).</summary>
    private IEnumerator TypeRoutine(TutorialStep step)
    {
        _text.text = step.message;
        _text.maxVisibleCharacters = 0;
        _text.ForceMeshUpdate();
        int total = _text.textInfo.characterCount;
        float shown = 0f, beakT = 0f;
        while (_text.maxVisibleCharacters < total)
        {
            shown += Time.deltaTime * _typeSpeed;
            _text.maxVisibleCharacters = Mathf.Max(_text.maxVisibleCharacters, Mathf.Min(total, (int)shown));
            beakT += Time.deltaTime;
            if (step.mascot == MascotPose.Talk) SetPose(MascotPose.Talk, ((int)(beakT * _beakFps)) % 2 == 1);
            yield return null;
        }
        SetPose(step.mascot, mouthOpen: false);

        // подсказка «нажми, чтобы продолжить» мигает
        float t = 0f;
        while (true)
        {
            t += Time.deltaTime;
            var c = _hint.color; c.a = 0.45f + 0.45f * Mathf.Sin(t * 4f); _hint.color = c;
            yield return null;
        }
    }

    /// <summary>Живость позы: радость — подпрыгивает, сердитость — потряхивает, поясняет — дышит.</summary>
    private void StartPoseAnim(MascotPose pose)
    {
        StopAnim(ref _poseAnim);
        _poseAnim = StartCoroutine(PoseRoutine(pose));
    }

    private IEnumerator PoseRoutine(MascotPose pose)
    {
        Vector3 basePos = _mascotRt.position;
        float t = 0f;
        float unit = PlayFrame().width * 0.01f;
        while (true)
        {
            t += Time.deltaTime;
            switch (pose)
            {
                case MascotPose.Happy:
                    float jump = Mathf.Abs(Mathf.Sin(t * 6f));
                    _mascotRt.position = basePos + Vector3.up * jump * unit * 3f;
                    _mascotRt.localScale = new Vector3(1f + (1f - jump) * 0.06f, 1f - (1f - jump) * 0.06f, 1f);
                    break;
                case MascotPose.Angry:
                    float shake = t < 0.5f ? Mathf.Sin(t * 60f) * (0.5f - t) * 2f : 0f;
                    _mascotRt.position = basePos + Vector3.right * shake * unit * 1.5f;
                    _mascotRt.localScale = Vector3.one * (1f + Mathf.Sin(t * 3f) * 0.015f);
                    break;
                default:
                    _mascotRt.position = basePos;
                    _mascotRt.localScale = new Vector3(1f, 1f + Mathf.Sin(t * 2.5f) * 0.02f, 1f);
                    break;
            }
            yield return null;
        }
    }

    private IEnumerator MascotEnter(MascotPose pose)
    {
        _mascotShown = true;
        SetPose(pose, false);
        _mascotRt.gameObject.SetActive(true);
        Vector3 target = _mascotRt.position;
        Vector3 from = target + Vector3.down * Screen.height * 0.25f;
        float t = 0f, dur = 0.35f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / dur);
            float e = 1f + 2.2f * Mathf.Pow(p - 1f, 3) + 1.2f * Mathf.Pow(p - 1f, 2); // easeOutBack
            _mascotRt.position = Vector3.LerpUnclamped(from, target, e);
            yield return null;
        }
        _mascotRt.position = target;
    }

    private IEnumerator MascotExit()
    {
        StopAnim(ref _poseAnim); StopAnim(ref _talk);
        _bubbleRt.gameObject.SetActive(false);
        Vector3 from = _mascotRt.position;
        Vector3 to = from + Vector3.down * Screen.height * 0.3f;
        float t = 0f, dur = 0.3f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / dur);
            _mascotRt.position = Vector3.Lerp(from, to, p * p);
            yield return null;
        }
        _mascotRt.gameObject.SetActive(false);
        _mascotShown = false;
    }

    // ─────────────────────────────────────────
    // ИНДИКАТОР НАЖАТИЯ
    // ─────────────────────────────────────────

    // Кончик пальца на спрайте Tutorial/Hand (352×306): x 42, y 93 от верха → доли от левого-нижнего угла
    private static readonly Vector2 HandTip = new Vector2(42f / 352f, 1f - 93f / 306f);
    private const float HandAngle  = -35f;  // спрайт указывает влево; поворот — палец смотрит вверх-влево, кисть снизу-справа
    private const float TapCycle   = 1.8f;  // нажатие + волна
    private const float TapPause   = 0.45f; // пауза между повторами

    private static float EaseOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x); }
    private static float EaseInOut(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    private static float EaseOutCubic(float x) { x = 1f - Mathf.Clamp01(x); return 1f - x * x * x; }
    private static float EaseInCubic(float x) { x = Mathf.Clamp01(x); return x * x * x; }

    /// <summary>
    /// Рука подъезжает к клетке, нажимает пальцем (сжимается), от точки касания расходятся две белые волны
    /// и вспышка; рука отпускает и отходит назад. Цикл с небольшой паузой. Точка касания = центр индикатора.
    /// </summary>
    private IEnumerator TapIndicatorRoutine()
    {
        float size = PlayFrame().width * 0.13f;           // ≈ клетка
        _tapRt.sizeDelta = Vector2.one * size;
        _tapDot.rectTransform.sizeDelta = Vector2.one * size * 0.7f;
        bool hasHand = _tapHand.sprite != null;
        var handRt = _tapHand.rectTransform;
        if (hasHand)
        {
            float w = size * 2.1f;
            handRt.sizeDelta = new Vector2(w, w * _tapHand.sprite.rect.height / _tapHand.sprite.rect.width);
            handRt.localRotation = Quaternion.Euler(0f, 0f, HandAngle);
        }
        // направление «от пальца к кисти» — откуда рука подъезжает
        float ang = HandAngle * Mathf.Deg2Rad;
        Vector2 back = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
        Vector2 perp = new Vector2(-back.y, back.x);                    // поперёк — для дуги подлёта/ухода

        float t = 0f;
        while (true)
        {
            t += Time.deltaTime;
            float tc = t % (TapCycle + TapPause);
            float p = tc / TapCycle; // 0..1 — нажатие и волна, дальше пауза

            // 0.00–0.28 подлёт по дуге с торможением, 0.28–0.36 замах (палец чуть приподнимается),
            // 0.36–0.43 быстрое касание, 0.43–0.50 дожим, 0.50–0.68 пружинистый отскок, 0.68–0.90 уход с ускорением
            // lift — «высота» руки над экраном: 1 = парит, 0 = касание, <0 = дожим. Из неё — масштаб, наклон и сдвиг.
            float lift;
            Vector2 travel = Vector2.zero;
            if (p < 0.28f)
            {
                float d = 1f - EaseOutCubic(p / 0.28f);                        // оставшийся путь 1→0
                travel = (back * 0.8f + perp * 0.25f * Mathf.Sin(Mathf.PI * d)) * d;
                lift = 1f + 0.3f * d;
            }
            else if (p < 0.36f) lift = 1f + 0.08f * EaseInOut((p - 0.28f) / 0.08f);
            else if (p < 0.43f) lift = 1.08f * (1f - EaseInOut((p - 0.36f) / 0.07f)); // мягкое касание, без удара
            else if (p < 0.50f) lift = -0.08f * Mathf.Sin(Mathf.PI * 0.5f * (p - 0.43f) / 0.07f);
            else if (p < 0.68f)
            {
                float tau = (p - 0.50f) / 0.16f;                               // плавный подъём −0.08 → 1, едва заметный перелёт
                lift = 1f - 1.08f * Mathf.Exp(-4.5f * tau) * Mathf.Cos(4.2f * tau);
            }
            else
            {
                float e = EaseInCubic((p - 0.68f) / 0.22f);
                travel = (back * 0.65f - perp * 0.15f * Mathf.Sin(Mathf.PI * e)) * e;
                lift = 1f + 0.4f * e;
            }
            float alpha = Mathf.Clamp01(p / 0.12f) * (1f - Mathf.Clamp01((p - 0.74f) / 0.16f));
            if (hasHand)
            {
                // приподнятая рука чуть больше и сдвинута к кисти; при касании кончик пальца точно в центре
                handRt.anchoredPosition = (travel + back * 0.07f * Mathf.Max(lift, 0f)) * size;
                handRt.localScale = Vector3.one * (0.95f + 0.11f * lift);
                handRt.localRotation = Quaternion.Euler(0f, 0f, HandAngle + 3f * (lift - 1f)); // при нажатии кисть опускается
                _tapHand.color = new Color(1f, 1f, 1f, alpha);
            }

            // волны от точки касания: стартуют в момент касания (p = 0.43)
            float w1 = (p - 0.43f) / 0.55f, w2 = (p - 0.54f) / 0.55f;
            SetWave(_tapRing,  w1, 0.25f, 1.7f, 1f);
            SetWave(_tapRing2, w2, 0.25f, 1.4f, 0.6f);
            float f = (p - 0.42f) / 0.25f;                                       // короткая мягкая вспышка под пальцем
            _tapDot.gameObject.SetActive(f > 0f && f < 1f);
            if (f > 0f && f < 1f)
            {
                _tapDot.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.5f, 1.2f, EaseOut(f));
                _tapDot.color = new Color(1f, 1f, 1f, 0.8f * (1f - f));
            }
            yield return null;
        }
    }

    private static void SetWave(Image img, float x, float s0, float s1, float a0)
    {
        bool on = x > 0f && x < 1f;
        img.gameObject.SetActive(on);
        if (!on) return;
        img.rectTransform.localScale = Vector3.one * Mathf.Lerp(s0, s1, EaseOut(x));
        img.color = new Color(1f, 1f, 1f, a0 * (1f - x) * (1f - x * 0.3f));
    }

    // ─────────────────────────────────────────
    // ПОСТРОЕНИЕ UI
    // ─────────────────────────────────────────

    private void BuildUI()
    {
        if (_canvas != null) return;

        var sheet = Resources.LoadAll<Sprite>("Tutorial/Mascot");
        foreach (var s in sheet)
        {
            if (s.name == "Mascot_talk")      _sTalk = s;
            if (s.name == "Mascot_talk_open") _sTalkOpen = s;
            if (s.name == "Mascot_happy")     _sHappy = s;
            if (s.name == "Mascot_angry")     _sAngry = s;
        }
        if (_sTalkOpen == null) _sTalkOpen = _sTalk;
        if (_sHappy == null) _sHappy = _sTalk;
        if (_sAngry == null) _sAngry = _sTalk;

        _sCircle = MakeCircle(64, ring: false);
        _sRing   = MakeCircle(128, ring: true);
        _sBubble = MakeBubble(64, 22);
        _sSquare = MakeSquare();

        var go = new GameObject("TutorialCanvas", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 500; // поверх игрового UI, но под полётом звёздочек/птичек (999)
        _root = (RectTransform)go.transform;

        // затемнение
        _dim = NewChild<RawImage>("Dim");
        Stretch(_dim.rectTransform);
        _dim.raycastTarget = false;

        // индикатор нажатия
        var tapGo = new GameObject("TapIndicator", typeof(RectTransform));
        tapGo.transform.SetParent(_root, false);
        _tapRt = (RectTransform)tapGo.transform;
        _tapRing = NewChild<Image>("Ring", _tapRt); _tapRing.sprite = _sRing; Stretch(_tapRing.rectTransform); _tapRing.raycastTarget = false;
        _tapRing2 = NewChild<Image>("Ring2", _tapRt); _tapRing2.sprite = _sRing; Stretch(_tapRing2.rectTransform); _tapRing2.raycastTarget = false;
        _tapDot  = NewChild<Image>("Dot", _tapRt);  _tapDot.sprite  = _sCircle; _tapDot.raycastTarget = false;
        _tapHand = NewChild<Image>("Hand", _tapRt); _tapHand.raycastTarget = false;
        var handTex = Resources.Load<Texture2D>("Tutorial/Hand");
        if (handTex != null)
        {
            handTex.wrapMode = TextureWrapMode.Clamp;
            // опорная точка — подушечка указательного пальца: рука жмёт ровно туда, откуда идёт волна
            _tapHand.sprite = Sprite.Create(handTex, new Rect(0, 0, handTex.width, handTex.height), HandTip, 100f);
            _tapHand.rectTransform.pivot = HandTip;
            _tapHand.rectTransform.anchorMin = _tapHand.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _tapHand.rectTransform.anchoredPosition = Vector2.zero;
        }
        else _tapHand.gameObject.SetActive(false);

        // маскот
        _mascotImg = NewChild<Image>("Mascot");
        _mascotImg.preserveAspect = true;
        _mascotImg.raycastTarget = false;
        _mascotRt = _mascotImg.rectTransform;
        _mascotRt.pivot = new Vector2(0.5f, 0f);
        _mascotRt.anchorMin = _mascotRt.anchorMax = Vector2.zero;

        // облачко
        var bubble = NewChild<Image>("Bubble");
        bubble.sprite = _sBubble; bubble.type = Image.Type.Sliced; bubble.raycastTarget = false;
        _bubbleRt = bubble.rectTransform;
        _bubbleRt.anchorMin = _bubbleRt.anchorMax = Vector2.zero;
        _bubbleTail = NewChild<Image>("Tail", _bubbleRt);
        _bubbleTail.sprite = _sSquare; _bubbleTail.raycastTarget = false;
        _bubbleTail.rectTransform.anchorMin = _bubbleTail.rectTransform.anchorMax = new Vector2(0f, 0.35f);
        _bubbleTail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        _bubbleTail.transform.SetAsFirstSibling();

        _text = NewChild<TextMeshProUGUI>("Text", _bubbleRt);
        _text.color = new Color(0.22f, 0.16f, 0.08f);
        _text.alignment = TextAlignmentOptions.TopLeft;
        _text.textWrappingMode = TextWrappingModes.Normal;
        _text.raycastTarget = false;
        _text.rectTransform.anchorMin = _text.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        _text.rectTransform.pivot = new Vector2(0.5f, 1f);
        _text.rectTransform.anchoredPosition = new Vector2(0f, -Screen.width * 0.035f);

        _hint = NewChild<TextMeshProUGUI>("Hint", _bubbleRt);
        _hint.text = "tap to continue";
        _hint.color = new Color(0.45f, 0.35f, 0.2f, 0.8f);
        _hint.alignment = TextAlignmentOptions.BottomRight;
        _hint.raycastTarget = false;
        _hint.rectTransform.anchorMin = new Vector2(0f, 0f);
        _hint.rectTransform.anchorMax = new Vector2(1f, 0f);
        _hint.rectTransform.pivot = new Vector2(0.5f, 0f);
        _hint.rectTransform.offsetMin = new Vector2(Screen.width * 0.03f, Screen.width * 0.015f);
        _hint.rectTransform.offsetMax = new Vector2(-Screen.width * 0.035f, Screen.width * 0.06f);

        // порядок отрисовки: затемнение < индикатор < маскот < облачко
        _dim.transform.SetSiblingIndex(0);
    }

    private T NewChild<T>(string name, Transform parent = null) where T : Component
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent != null ? parent : _root, false);
        return go.AddComponent<T>();
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    private void HideAll(bool instant)
    {
        if (_canvas == null) return;
        _dim.gameObject.SetActive(false);
        _tapRt.gameObject.SetActive(false);
        _mascotRt.gameObject.SetActive(false);
        _bubbleRt.gameObject.SetActive(false);
        _mascotShown = false;
    }

    private void StopAnim(ref Coroutine c)
    {
        if (c != null) StopCoroutine(c);
        c = null;
    }

    // ─────────────────────────────────────────
    // ПРОЦЕДУРНЫЕ СПРАЙТЫ
    // ─────────────────────────────────────────

    private static Sprite MakeCircle(int size, bool ring)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
            float a = ring ? Mathf.Clamp01(1f - Mathf.Abs(d - 0.88f) / 0.1f) : Mathf.Clamp01((1f - d) * r * 0.5f);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>Скруглённый прямоугольник облачка (9-slice): светлая заливка, тёплая обводка.</summary>
    private static Sprite MakeBubble(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        Color fill = new Color(1f, 0.99f, 0.93f, 1f), border = new Color(0.55f, 0.38f, 0.12f, 1f);
        var rect = new Rect(0, 0, size, size);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = RoundedRectDistance(new Vector2(x + 0.5f, y + 0.5f), rect, radius);
            float alpha = Mathf.Clamp01(0.5f - d);
            Color c = d > -3.5f ? border : fill;
            c.a = alpha;
            tex.SetPixel(x, y, c);
        }
        tex.Apply();
        float b = radius + 2;
        return Sprite.Create(tex, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
    }

    private static Sprite MakeSquare()
    {
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color[16];
        for (int i = 0; i < 16; i++) px[i] = new Color(1f, 0.99f, 0.93f, 1f);
        tex.SetPixels(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
    }

}

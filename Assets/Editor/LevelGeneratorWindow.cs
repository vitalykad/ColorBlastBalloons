#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Editor-инструмент для генерации уровней «Краски».
/// Открывается через меню: PaintBalls → Level Generator
///
/// Что умеет:
/// - Создать новый LevelData asset с заполненной сеткой, очередями пополнения,
///   очередью инструментов и целями — по формулам из GameConfig.
/// - Открыть существующий asset для редактирования.
/// - Быстро заполнить сетку: случайно, паттерном, вставить блоки/бусты.
/// - Регенерировать только очередь инструментов или только цели.
/// - Сохранить в Assets/Resources/Levels/Level_XXX.asset
/// </summary>
public class LevelGeneratorWindow : EditorWindow
{
    // ── Настройки генерации ──────────────────
    private int    _levelNumber      = 1;
    private int    _columns          = 9;
    private int    _rows             = 13;
    private int    _refillQueueSize  = 100; // с запасом на длинные уровни (иначе пополнение уходит в случайные цвета)
    private GravityOverride  _gravity     = GravityOverride.Up;
    private GameModeLevelOverride _mode   = GameModeLevelOverride.Balloons;
    private IndestructibleFillOverride _fillMode = IndestructibleFillOverride.FlowThrough; // блоки во всей игре работают одинаково: шарики проходят сквозь

    // ── Параметры целей ──────────────────────
    private int _targetColorCount = 2;
    private int _totalTargetBalls = 10;
    private int _prevLevelNumber  = -1;   // для авто-обновления при смене номера уровня

    // ── Настройки очереди инструментов ──────
    private int _needleCount = 4;

    // ── Параметры неразрушаемых ──────────────
    private bool _addIndestructibles  = false;
    private int  _indestructibleCount = 2;

    // ── Птички ───────────────────────────────
    private int  _birdCount = 0;   // 0 = без птичек

    // ── Туман ────────────────────────────────
    private FogShape _fogShape  = FogShape.None;  // форма тумана
    private int      _fogAmount = 1;              // сила 1..3 (площадь)

    // ── Параметры бустов ─────────────────────
    private bool _addBomb            = false;
    private int  _bombCount          = 1;
    private bool _addPaintRow        = false;
    private int  _paintRowCount      = 1;
    private bool _addPaintCol        = false;
    private int  _paintColCount      = 1;
    private bool _addPaintSameColor  = false;
    private int  _paintSameColorCount = 1;
    private BoostActivationMode _boostActivation = BoostActivationMode.DirectClick;

    // ── Состояние окна ───────────────────────
    private LevelData _targetAsset = null;   // редактируемый asset (null = создать новый)
    private Vector2   _scroll;
    private string    _statusMessage = "";
    private bool      _statusIsError = false;

    // ── Пакетная генерация ───────────────────
    private int _batchFromLevel = 1;
    private int _batchToLevel   = 50;

    private GameConfig _config => GameConfig.Instance;

    // ────────────────────────────────────────
    [MenuItem("PaintBalls/Level Generator")]
    public static void Open()
    {
        var wnd = GetWindow<LevelGeneratorWindow>("Level Generator");
        wnd.minSize = new Vector2(420, 580);
    }

    private void OnEnable()
    {
        _levelNumber = FindNextLevelNumber();
        RefreshGoalDefaults();
    }

    private void RefreshGoalDefaults()
    {
        if (_config == null) return;
        _targetColorCount = _config.GetTargetColorCount(_levelNumber);
        _totalTargetBalls = _config.GetTotalTargetBalls(_levelNumber);
        _prevLevelNumber  = _levelNumber;
    }

    private int FindNextLevelNumber()
    {
        string folder = "Assets/Resources/Levels";
        if (!Directory.Exists(folder)) return 1;

        var existing = new HashSet<int>();
        foreach (string file in Directory.GetFiles(folder, "Level_???.asset"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.StartsWith("Level_") && int.TryParse(name.Substring(6), out int n))
                existing.Add(n);
        }

        for (int i = 1; ; i++)
            if (!existing.Contains(i)) return i;
    }

    // ────────────────────────────────────────
    private void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);

        DrawHeader();
        DrawTargetAsset();
        EditorGUILayout.Space(6);
        DrawGridSettings();
        EditorGUILayout.Space(6);
        DrawObstaclesAndBoosts();
        EditorGUILayout.Space(6);
        DrawToolQueueSettings();
        EditorGUILayout.Space(6);
        DrawActions();
        EditorGUILayout.Space(6);
        DrawStatus();

        EditorGUILayout.EndScrollView();
    }

    // ── UI секции ───────────────────────────

    private void DrawHeader()
    {
        EditorGUILayout.LabelField("🎨  Paint Balls — Level Generator", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Генерирует LevelData.asset по формулам GameConfig", EditorStyles.miniLabel);
        EditorGUILayout.Space(4);
    }

    private void DrawTargetAsset()
    {
        EditorGUILayout.LabelField("Asset", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            _targetAsset = (LevelData)EditorGUILayout.ObjectField(
                "Редактировать существующий", _targetAsset, typeof(LevelData), false);

            if (_targetAsset != null)
            {
                if (GUILayout.Button("Загрузить настройки", GUILayout.Width(140)))
                    LoadFromAsset(_targetAsset);
            }
        }

        if (_targetAsset == null)
            EditorGUILayout.HelpBox("Поле пустое → будет создан новый asset.", MessageType.Info);
    }

    private void DrawGridSettings()
    {
        EditorGUILayout.LabelField("Параметры сетки", EditorStyles.boldLabel);

        int newLevelNumber = EditorGUILayout.IntField("Номер уровня", _levelNumber);
        if (newLevelNumber != _levelNumber)
        {
            _levelNumber = newLevelNumber;
            RefreshGoalDefaults();
        }
        _columns         = EditorGUILayout.IntField("Столбцов", _columns);
        _rows            = EditorGUILayout.IntField("Строк", _rows);
        _refillQueueSize = EditorGUILayout.IntField("Размер очереди пополнения", _refillQueueSize);
        // Гравитация — только Up / Down
        {
            string[] gravOpts = { "Up", "Down" };
            int gravIdx = _gravity == GravityOverride.Up ? 0 : 1;
            gravIdx  = EditorGUILayout.Popup("Гравитация", gravIdx, gravOpts);
            _gravity = gravIdx == 0 ? GravityOverride.Up : GravityOverride.Down;
        }

        _mode     = (GameModeLevelOverride)EditorGUILayout.EnumPopup("Режим игры", _mode);
        _fillMode = (IndestructibleFillOverride)EditorGUILayout.EnumPopup("Поведение блоков", _fillMode);

        // Редактируемые параметры целей (предзаполнены по формулам GameConfig)
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Параметры целей", EditorStyles.boldLabel);

        if (_config != null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _targetColorCount = EditorGUILayout.IntField("Целевых цветов", _targetColorCount);
                if (GUILayout.Button("↺", GUILayout.Width(24)))
                    _targetColorCount = _config.GetTargetColorCount(_levelNumber);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                _totalTargetBalls = EditorGUILayout.IntField("Целевых шаров (всего)", _totalTargetBalls);
                if (GUILayout.Button("↺", GUILayout.Width(24)))
                    _totalTargetBalls = _config.GetTotalTargetBalls(_levelNumber);
            }
        }
        else
        {
            _targetColorCount = EditorGUILayout.IntField("Целевых цветов", _targetColorCount);
            _totalTargetBalls = EditorGUILayout.IntField("Целевых шаров (всего)", _totalTargetBalls);
            EditorGUILayout.HelpBox("GameConfig не найден в Resources!", MessageType.Warning);
        }
    }

    private void DrawObstaclesAndBoosts()
    {
        EditorGUILayout.LabelField("Неразрушаемые объекты", EditorStyles.boldLabel);
        _addIndestructibles = EditorGUILayout.Toggle("Добавить в сетку", _addIndestructibles);
        if (_addIndestructibles)
            _indestructibleCount = EditorGUILayout.IntField("  Количество", _indestructibleCount);

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Птички (цель «выпусти N птичек»)", EditorStyles.boldLabel);
        _birdCount = Mathf.Clamp(EditorGUILayout.IntField("Птичек (0 = нет)", _birdCount), 0, _columns);
        if (_birdCount > 0)
            EditorGUILayout.HelpBox("Не больше одной птички в столбце; в столбцах с птичками блоков нет. " +
                                    "Цель «птички» добавляется к цветным целям.", MessageType.None);

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Туман (шарики серые, пока туман не снят краской или бустом)", EditorStyles.boldLabel);
        _fogShape = (FogShape)EditorGUILayout.EnumPopup("Форма", _fogShape);
        if (_fogShape != FogShape.None)
            _fogAmount = EditorGUILayout.IntSlider("Сила (площадь)", _fogAmount, 1, 3);

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("Бусты в стартовой сетке", EditorStyles.boldLabel);

        _addBomb = EditorGUILayout.Toggle("Бомба (3×3 + 4)", _addBomb);
        if (_addBomb)
            _bombCount = EditorGUILayout.IntField("  Количество", _bombCount);

        _addPaintRow = EditorGUILayout.Toggle("Покраска строки", _addPaintRow);
        if (_addPaintRow)
            _paintRowCount = EditorGUILayout.IntField("  Количество", _paintRowCount);

        _addPaintCol = EditorGUILayout.Toggle("Покраска столбца", _addPaintCol);
        if (_addPaintCol)
            _paintColCount = EditorGUILayout.IntField("  Количество", _paintColCount);

        _addPaintSameColor = EditorGUILayout.Toggle("Покраска всех того же цвета", _addPaintSameColor);
        if (_addPaintSameColor)
            _paintSameColorCount = EditorGUILayout.IntField("  Количество", _paintSameColorCount);

        if (_addBomb || _addPaintRow || _addPaintCol || _addPaintSameColor)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Активация бустов", EditorStyles.boldLabel);
            _boostActivation = (BoostActivationMode)EditorGUILayout.EnumPopup(
                "Режим активации", _boostActivation);
            EditorGUILayout.HelpBox(
                _boostActivation == BoostActivationMode.DirectClick
                    ? "Буст сработает только при клике краской прямо по нему."
                    : "Буст сработает при перекраске любого шара из той же группы.",
                MessageType.None);
        }
    }

    private void DrawToolQueueSettings()
    {
        EditorGUILayout.LabelField("Tool queue", EditorStyles.boldLabel);
        _needleCount = EditorGUILayout.IntField("Игл в кандидат-очереди", _needleCount);
        EditorGUILayout.HelpBox(
            "Это ЗАПАС для решателя (LevelSolver). Каждая игла — отдельный сегмент очереди, перед ней " +
            "случайное число красок (GameConfig: 3–5 при 5 цветах, 2–3 при 4 цветах) — длина " +
            "очереди НЕ задаётся отдельно, она чисто следствие числа игл × красок в сегменте. После " +
            "генерации решатель находит минимум игл до победы (k) и обрезает очередь до (k+4)-й иглы: " +
            "до k+1 игл = 3 звезды, k+2 = 2 звезды, k+3..k+4 = 1 звезда (пороги — в GameConfig, раздел Stars). " +
            "Ставьте «Игл в кандидат-очереди» с запасом (минимум оптимум+4), иначе не хватит сегментов " +
            "под 2 и 1 звезду. Последний инструмент всегда иголка.",
            MessageType.None);
    }

    private bool LevelFileExists()
    {
        string path = $"Assets/Resources/Levels/Level_{_levelNumber:D3}.asset";
        return File.Exists(path);
    }

    private void DrawActions()
    {
        EditorGUILayout.LabelField("Действия", EditorStyles.boldLabel);

        bool fileExists = LevelFileExists();

        if (fileExists)
        {
            var current = AssetDatabase.LoadAssetAtPath<LevelData>($"Assets/Resources/Levels/Level_{_levelNumber:D3}.asset");
            if (current != null && current.lockedForGenerator)
                EditorGUILayout.HelpBox($"🔒 Уровень {_levelNumber} зафиксирован — генерация его не изменит " +
                                        "(галочка «Locked For Generator» в инспекторе уровня).", MessageType.Warning);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(fileExists ? "♻ Регенерировать всё" : "✨ Создать уровень"))
                GenerateLevel(fullRegen: true);

            if (fileExists && GUILayout.Button("🔀 Только очередь"))
                GenerateLevel(fullRegen: false);
        }

        if (fileExists && _targetAsset != null)
        {
            EditorGUILayout.Space(4);
            if (GUILayout.Button("💾 Сохранить asset"))
                SaveAsset(_targetAsset);

            if (GUILayout.Button("🔧 Пересчитать оптимум (очередь не трогает)"))
                RecalcOptimalForAsset(_targetAsset);
        }

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("Пакетная генерация (прогрессия сложности и механик)", EditorStyles.boldLabel);
        using (new EditorGUILayout.HorizontalScope())
        {
            _batchFromLevel = EditorGUILayout.IntField("С уровня", _batchFromLevel);
            _batchToLevel   = EditorGUILayout.IntField("По уровень", _batchToLevel);
        }
        EditorGUILayout.HelpBox(
            "Генерирует каждый уровень диапазона заново по формулам GameConfig (цвета/шары/блоки/режим " +
            "заполнения растут с номером уровня), прогоняет решатель, при провале — увеличивает запас игл " +
            "и перегенерирует (до 5 попыток). Уровень 1 — особый случай: очередь переставляется под туториал, " +
            "сам туториал (3 шага) восстанавливается автоматически. ПЕРЕЗАПИСЫВАЕТ существующие Level_XXX.asset.",
            MessageType.Warning);
        if (GUILayout.Button("📦 Сгенерировать диапазон"))
        {
            if (EditorUtility.DisplayDialog(
                "Пакетная генерация уровней",
                $"Это перезапишет Level_{_batchFromLevel:D3}..{_batchToLevel:D3}.asset " +
                $"(зафиксированные уровни — с обучением — будут пропущены). Продолжить?",
                "Да, генерировать", "Отмена"))
            {
                GenerateBatch(_batchFromLevel, _batchToLevel);
            }
        }
    }

    private void DrawStatus()
    {
        if (!string.IsNullOrEmpty(_statusMessage))
        {
            EditorGUILayout.HelpBox(_statusMessage,
                _statusIsError ? MessageType.Error : MessageType.Info);
        }
    }

    // ── Логика генерации ─────────────────────

    private void GenerateLevel(bool fullRegen)
    {
        if (_config == null)
        {
            SetStatus("GameConfig не найден в Resources/GameConfig.asset", error: true);
            return;
        }

        string filePath  = $"Assets/Resources/Levels/Level_{_levelNumber:D3}.asset";
        bool   fileExists = File.Exists(filePath);

        LevelData data;
        if (fileExists)
        {
            data = AssetDatabase.LoadAssetAtPath<LevelData>(filePath);
            if (data == null)
            {
                SetStatus($"Не удалось загрузить {filePath}", error: true);
                return;
            }
            if (data.lockedForGenerator)
            {
                string msg = $"Уровень {_levelNumber} зафиксирован (спроектирован вручную, например с обучением) — " +
                             "генерация остановлена, файл не изменён. Чтобы всё-таки перегенерировать, снимите " +
                             "галочку «Locked For Generator» в инспекторе уровня.";
                SetStatus(msg, error: true);
                EditorUtility.DisplayDialog("Уровень зафиксирован", msg, "OK");
                return;
            }
            _targetAsset = data;
        }
        else
        {
            data = ScriptableObject.CreateInstance<LevelData>();
        }

        data.levelNumber                = _levelNumber;
        data.columns                    = _columns;
        data.rows                       = _rows;
        data.gravityOverride            = _gravity;
        data.gameModeOverride           = _mode;
        data.indestructibleFillOverride = _fillMode;
        data.boostActivationMode        = _boostActivation;

        if (fullRegen)
        {
            GenerateGrid(data);
            GenerateRefillQueues(data);
            GenerateGoals(data);
        }

        GenerateBoostSpawnQueues(data);
        GenerateToolQueue(data);
        string solverInfo = RunSolverAndTrim(data, out _);

        if (!fileExists)
        {
            string savedPath = SaveAssetToFile(data, _levelNumber);
            if (savedPath != null)
            {
                _targetAsset = data;
                SetStatus($"Уровень создан: {savedPath}\n{solverInfo}");
            }
        }
        else
        {
            SaveAsset(data);
            SetStatus($"{(fullRegen ? "Уровень регенерирован." : "Очередь инструментов обновлена.")}\n{solverInfo}");
        }
    }

    // ── Калибровка звёзд решателем ───────────

    /// <summary>
    /// Прогоняет LevelSolver по только что сгенерированной (заведомо большой) очереди,
    /// находит минимум игл до победы (k) и обрезает очередь до (k + GameConfig.queueExtraNeedles)-й иглы включительно.
    /// k сохраняется в data.optimalNeedleCount для новой системы звёзд в GameManager.
    /// </summary>
    private string RunSolverAndTrim(LevelData data, out bool success)
    {
        int candidateNeedles = CountNeedles(data.toolQueue);
        var result = LevelSolver.Solve(data, _config, data.toolQueue);

        if (!result.success)
        {
            data.optimalNeedleCount = 0;
            success = false;
            return $"⚠ Решатель НЕ прошёл уровень даже с полной кандидат-очередью " +
                   $"({candidateNeedles} игл, {data.toolQueue.Count} инструментов). " +
                   $"Увеличьте «Игл в кандидат-очереди» и перегенерируйте очередь.";
        }

        string refillWarn = result.refillExhausted
            ? " ⚠ В решении кончилась очередь пополнения столбца — дальше цвета случайные, оптимум может не совпасть с игрой. Увеличьте «Размер очереди пополнения»."
            : "";

        int keepNeedles = result.needlesUsed + _config.queueExtraNeedles + (data.HasFog() ? _config.fogExtraNeedles : 0);
        data.toolQueue = TrimAfterNeedle(data.toolQueue, keepNeedles);
        data.optimalNeedleCount = result.needlesUsed;
        success = true;

        string warn = keepNeedles > candidateNeedles
            ? $" ⚠ Запаса под 2 и 1 звезду не хватает (нужно {keepNeedles} игл, сгенерировано только {candidateNeedles}) — увеличьте «Игл в кандидат-очереди»."
            : "";

        return $"Оптимум (решатель): {result.needlesUsed} игл(ы) на 3 звезды. " +
               $"Очередь обрезана до {data.toolQueue.Count} инструментов ({CountNeedles(data.toolQueue)} игл).{warn}{refillWarn}";
    }

    /// <summary>Ручной пересчёт оптимума для уже сохранённого asset-а — очередь НЕ меняется.</summary>
    private void RecalcOptimalForAsset(LevelData data)
    {
        if (_config == null) { SetStatus("GameConfig не найден в Resources/GameConfig.asset", error: true); return; }
        if (data.toolQueue == null || data.toolQueue.Count == 0)
        {
            SetStatus("У уровня пустая очередь инструментов — нечего анализировать.", error: true);
            return;
        }

        var result = LevelSolver.Solve(data, _config, data.toolQueue);
        if (!result.success)
        {
            SetStatus($"⚠ Решатель не смог пройти уровень с текущей очередью " +
                      $"({CountNeedles(data.toolQueue)} игл). Оптимум не рассчитан — " +
                      $"будет использована старая система звёзд (по доле очереди).", error: true);
            return;
        }

        data.optimalNeedleCount = result.needlesUsed;
        SaveAsset(data);
        SetStatus($"Оптимум пересчитан: {result.needlesUsed} игл(ы) на 3 звезды " +
                  $"(из {CountNeedles(data.toolQueue)} игл в текущей очереди). Сохранено в asset.");
    }

    private List<ToolEntry> TrimAfterNeedle(List<ToolEntry> queue, int needleCountToKeep)
    {
        var result = new List<ToolEntry>();
        int needlesSeen = 0;
        foreach (var entry in queue)
        {
            result.Add(entry);
            if (entry.toolType == ToolType.Needle)
            {
                needlesSeen++;
                if (needlesSeen >= needleCountToKeep) break;
            }
        }
        return result;
    }

    private int CountNeedles(List<ToolEntry> queue)
    {
        int n = 0;
        foreach (var e in queue)
            if (e.toolType == ToolType.Needle) n++;
        return n;
    }

    // ── Пакетная генерация диапазона уровней ─

    /// <summary>
    /// Генерирует/перегенерирует все уровни в диапазоне [fromLevel..toLevel] по формулам
    /// прогрессии сложности из GameConfig (цвета/шары/блоки/режим заполнения растут с уровнем).
    /// Для каждого уровня прогоняет решатель; при провале — увеличивает запас игл и
    /// перегенерирует уровень заново (до 5 попыток), иначе помечает его в отчёте как
    /// требующий ручной проверки, но продолжает батч. Уровень 1 — особый случай: очередь
    /// переставляется под заранее написанный туториал, сам туториал восстанавливается.
    /// </summary>
    private void GenerateBatch(int fromLevel, int toLevel)
    {
        if (_config == null)
        {
            SetStatus("GameConfig не найден в Resources/GameConfig.asset", error: true);
            return;
        }

        var report = new System.Text.StringBuilder();
        report.AppendLine($"=== Пакетная генерация уровней {fromLevel}..{toLevel} ===");

        int successCount = 0, failCount = 0, lockedCount = 0;

        for (int level = fromLevel; level <= toLevel; level++)
        {
            // Зафиксированные (спроектированные вручную) уровни пропускаем целиком
            var existing = AssetDatabase.LoadAssetAtPath<LevelData>($"Assets/Resources/Levels/Level_{level:D3}.asset");
            if (existing != null && existing.lockedForGenerator)
            {
                lockedCount++;
                report.AppendLine($"Level {level:D3}: зафиксирован — пропущен (не изменён).");
                continue;
            }

            bool solved = false;
            int  attempts = 0;
            string solverInfo = "";
            _refillQueueSize = Mathf.Max(_refillQueueSize, 100); // длинные уровни не должны упираться в конец пополнения
            int  needleBudget = _config.GetCandidateNeedleCount(level);
            LevelData data = null;
            float ballBoost = 1f;  // поднимается, если уровень раз за разом получается слишком лёгким
            int   easyCount = 0;
            bool  tooEasy   = false;
            const int MAX_ATTEMPTS = 10;

            while (attempts < MAX_ATTEMPTS)
            {
                attempts++;

                string filePath  = $"Assets/Resources/Levels/Level_{level:D3}.asset";
                bool   fileExists = File.Exists(filePath);

                if (fileExists)
                {
                    data = AssetDatabase.LoadAssetAtPath<LevelData>(filePath);
                    if (data == null)
                    {
                        report.AppendLine($"Level {level:D3}: НЕ УДАЛОСЬ загрузить существующий asset — пропущен.");
                        break;
                    }
                }
                else
                {
                    data = ScriptableObject.CreateInstance<LevelData>();
                }

                // ── Параметры из прогрессии сложности/механик ──
                _levelNumber      = level;
                _columns          = _config.targetColumns;
                _rows             = _config.rows;
                _gravity          = GravityOverride.Up;
                _mode             = GameModeLevelOverride.Balloons;
                _targetColorCount = _config.GetTargetColorCount(level);
                _totalTargetBalls = _config.GetTotalTargetBalls(level);

                // Птички: на уровнях с птичками цветных целей меньше (1–2), шаров — пропорционально
                _birdCount = _config.GetBirdCount(level);
                if (_birdCount > 0)
                {
                    int colorsWithBirds = Mathf.Min(_targetColorCount, _config.GetTargetColorCountWithBirds(level));
                    // Шариков-целей почти столько же, сколько на обычном уровне (меньше цветов — больше шариков на цвет),
                    // иначе цель на птичьих уровнях закрывалась слишком легко (решение пользователя 2026-12-01)
                    _totalTargetBalls   = Mathf.Max(colorsWithBirds * _config.minBallsPerTargetColor,
                                                    Mathf.RoundToInt(_totalTargetBalls * _config.birdLevelBallsFactor));
                    _targetColorCount   = colorsWithBirds;
                }
                _totalTargetBalls = Mathf.CeilToInt(_totalTargetBalls * ballBoost);

                _fogShape  = _config.GetFogShape(level);
                _fogAmount = _config.GetFogAmount(level);

                int blockCount = _config.GetIndestructibleCount(level);
                _addIndestructibles  = blockCount > 0;
                _indestructibleCount = blockCount;
                _fillMode            = _config.GetFillModeForLevel(level);

                // Бусты входят в игру только через награду за большую группу — в стартовой сетке их не размещаем.
                _addBomb = _addPaintRow = _addPaintCol = _addPaintSameColor = false;
                _boostActivation = BoostActivationMode.GroupRepaint;

                _needleCount = needleBudget;

                data.levelNumber                = _levelNumber;
                data.columns                    = _columns;
                data.rows                       = _rows;
                data.gravityOverride             = _gravity;
                data.gameModeOverride            = _mode;
                data.indestructibleFillOverride  = _fillMode;
                data.boostActivationMode         = _boostActivation;

                GenerateGrid(data);
                _fogActionCell = new Vector2Int(-1, -1);
                if (level == _config.fogMinLevel && _fogShape != FogShape.None)
                    CarveFogTutorialGroup(data); // группа из 3 шариков у края облаков — ход снимает сразу 2–3 облачка
                GenerateRefillQueues(data);
                GenerateGoals(data);
                GenerateBoostSpawnQueues(data);
                GenerateToolQueue(data);

                if (level == 1)
                    ReorderQueueForTutorial(data);
                if (GetIntroBoosts(level).Count > 0)
                    ReorderQueueForBoostIntro(data);
                if (level == _config.fogMinLevel && _fogShape != FogShape.None)
                    ReorderQueueForFogIntro(data);

                solverInfo = RunSolverAndTrim(data, out solved);

                if (!solved) { needleBudget += 4; continue; }

                // Слишком лёгкий (оптимум меньше минимума) — пересобираем; каждые 3 такие попытки поднимаем цели на 15%
                tooEasy = data.optimalNeedleCount < _config.minOptimalNeedles && level > 1;
                if (!tooEasy) break;
                easyCount++;
                if (easyCount % 3 == 0) ballBoost *= 1.15f;
            }

            if (data == null) continue; // не удалось даже загрузить существующий asset

            if (level == 1)
            {
                ApplyTutorialSteps(data);
            }
            else if (level == _config.birdsMinLevel && _birdCount > 0)
            {
                ApplyBirdTutorialStep(data);
            }
            else if (GetIntroBoosts(level).Count > 0)
            {
                ApplyBoostIntroTutorial(data);
            }
            else if (level == _config.fogMinLevel && _fogShape != FogShape.None)
            {
                ApplyFogTutorial(data);
            }
            else if (_config.GetIndestructibleCount(level) > 0 && _config.GetIndestructibleCount(level - 1) == 0)
            {
                ApplyBlockTutorial(data);
            }
            else
            {
                data.hasTutorial   = false;
                data.tutorialSteps = new List<TutorialStep>();
            }

            string finalPath = $"Assets/Resources/Levels/Level_{level:D3}.asset";
            if (!File.Exists(finalPath))
                SaveAssetToFile(data, level);
            else
                SaveAsset(data);

            if (solved) successCount++; else failCount++;
            string statusWord = !solved ? "ТРЕБУЕТ РУЧНОЙ ПРОВЕРКИ"
                              : tooEasy ? $"OK, но слишком лёгкий (оптимум < {_config.minOptimalNeedles})"
                              : "OK";

            report.AppendLine(
                $"Level {level:D3}: цветов={_targetColorCount} шаров={_totalTargetBalls} " +
                $"блоков={_config.GetIndestructibleCount(level)} птичек={_birdCount} туман={(_fogShape == FogShape.None ? "нет" : $"{_fogShape}/{_fogAmount}")} режим={_fillMode} попыток={attempts} " +
                $"оптимум={data.optimalNeedleCount} очередь={data.toolQueue.Count} — {statusWord}" +
                (solverInfo.Contains("кончилась очередь пополнения") ? " ⚠ кончилось пополнение (цвета дальше случайные)" : "") +
                (GetIntroBoosts(level).Count > 0 ? $" стартовый буст: {string.Join(", ", GetIntroBoosts(level))}" : ""));
        }

        report.AppendLine($"=== Готово: {successCount} успешно, {failCount} требуют ручной проверки, " +
                          $"{lockedCount} зафиксированных пропущено ===");
        Debug.Log(report.ToString());

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        SetStatus(
            $"Пакетная генерация {fromLevel}..{toLevel} завершена: {successCount} успешно, " +
            $"{failCount} требуют ручной проверки, {lockedCount} зафиксированных пропущено. Подробности — в Console.",
            error: failCount > 0);
    }

    /// <summary>
    /// Переставляет первый сегмент очереди (всё до первой иглы включительно) под туториал:
    /// позиция 0 = первая НЕ целевая краска, позиция 1 = первая целевая краска, позиция 2 = игла.
    /// Остальные инструменты первого сегмента (если были) переносятся сразу после иглы.
    /// Остальные сегменты очереди не трогает. Если очередь не подходящей формы (нет и целевой,
    /// и нецелевой краски до первой иглы) — ничего не делает, оставляет как сгенерировано.
    /// </summary>
    private void ReorderQueueForTutorial(LevelData data)
    {
        var queue = data.toolQueue;
        if (queue == null || queue.Count == 0) return;

        var targetColors = new HashSet<int>();
        foreach (var g in data.goals) targetColors.Add(g.colorIndex);

        int firstNeedleIdx = queue.FindIndex(e => e.toolType == ToolType.Needle);
        if (firstNeedleIdx < 0) return;

        var segment = queue.GetRange(0, firstNeedleIdx + 1);
        var needle  = segment.Find(e => e.toolType == ToolType.Needle);
        var paints  = segment.FindAll(e => e.toolType == ToolType.Paint);

        var nonTargetPaint = paints.Find(e => !targetColors.Contains(e.colorIndex));
        var targetPaint    = paints.Find(e => targetColors.Contains(e.colorIndex));
        if (nonTargetPaint == null || targetPaint == null) return;

        var newSegment = new List<ToolEntry> { nonTargetPaint, targetPaint, needle };
        foreach (var e in paints)
            if (e != nonTargetPaint && e != targetPaint)
                newSegment.Add(e);

        var newQueue = new List<ToolEntry>(newSegment);
        newQueue.AddRange(queue.GetRange(firstNeedleIdx + 1, queue.Count - (firstNeedleIdx + 1)));
        data.toolQueue = newQueue;
    }

    /// <summary>Фиксированный 3-шаговый туториал уровня 1 (тот же текст, что уже используется в игре).</summary>
    private void ApplyTutorialSteps(LevelData data)
    {
        data.hasTutorial = true;
        data.tutorialSteps = new List<TutorialStep>
        {
            new TutorialStep
            {
                highlightTarget = TutorialHighlightTarget.ToolQueue,
                title   = "Tool queue",
                message = "Use the tools in order: paint, then pop.",
                buttonText = "Got it!",
                trigger = TutorialTrigger.OnLevelStart,
            },
            new TutorialStep
            {
                highlightTarget = TutorialHighlightTarget.GoalPanel,
                title   = "Level goal",
                message = "This paint is your goal color. Use it!",
                buttonText = "Let's paint!",
                trigger = TutorialTrigger.OnFirstPaint,
            },
            new TutorialStep
            {
                highlightTarget = TutorialHighlightTarget.Grid,
                title   = "Needle",
                message = "Now pop a goal-color group!",
                buttonText = "Pop it!",
                trigger = TutorialTrigger.OnFirstNeedle,
            },
        };
    }

    // ── Обучение к новому бусту (уровень, где буст открывается; генерируется автоматически) ──

    /// <summary>Клетки стартовых бустов типов, новых на этом уровне.</summary>
    private List<(BoostType type, Vector2Int cell, int color)> FindIntroBoostCells(LevelData data)
    {
        var intro  = GetIntroBoosts(data.levelNumber);
        var result = new List<(BoostType, Vector2Int, int)>();
        foreach (var type in intro)
        {
            int baseCode = BoostBaseCode(type);
            for (int c = 0; c < data.columns; c++)
            for (int r = 0; r < data.rows; r++)
            {
                int code = data.GetCell(c, r);
                if (code >= baseCode && code < baseCode + 10) result.Add((type, new Vector2Int(c, r), code - baseCode));
            }
        }
        return result;
    }

    /// <summary>
    /// Первым инструментом должна идти краска НЕ того цвета, что группа с новым бустом (иначе в обучении
    /// нечем перекрасить). Берём подходящую краску из первого сегмента и ставим в начало; если такой нет —
    /// добавляем краску другого цвета палитры.
    /// </summary>
    private void ReorderQueueForBoostIntro(LevelData data)
    {
        var boosts = FindIntroBoostCells(data);
        if (boosts.Count == 0 || data.toolQueue == null || data.toolQueue.Count == 0) return;
        int boostColor = boosts[0].color;

        int firstNeedle = data.toolQueue.FindIndex(e => e.toolType == ToolType.Needle);
        if (firstNeedle < 0) firstNeedle = data.toolQueue.Count;
        int idx = data.toolQueue.FindIndex(0, firstNeedle, e => e.toolType == ToolType.Paint && e.colorIndex != boostColor);
        if (idx > 0)
        {
            var e = data.toolQueue[idx];
            data.toolQueue.RemoveAt(idx);
            data.toolQueue.Insert(0, e);
        }
        else if (idx < 0)
        {
            int col = _activePalette.Find(c => c != boostColor);
            data.toolQueue.Insert(0, new ToolEntry { toolType = ToolType.Paint, colorIndex = col });
        }
    }

    private static string BoostName(BoostType t) => t switch
    {
        BoostType.Bomb           => "the Bomb",
        BoostType.PaintDiagonal  => "the Diagonal",
        BoostType.PaintRow       => "the Row",
        BoostType.PaintColumn    => "the Column",
        BoostType.PaintSameColor => "the Color Splash",
        BoostType.PaintCross     => "the Cross",
        _                        => "a boost",
    };

    private static string BoostDescription(BoostType t) => t switch
    {
        BoostType.Bomb           => "It paints the balloons around it.",
        BoostType.PaintDiagonal  => "It paints both diagonal lines that cross it.",
        BoostType.PaintRow       => "It paints a whole row.",
        BoostType.PaintColumn    => "It paints a whole column.",
        BoostType.PaintSameColor => "It repaints all balloons of its color.",
        BoostType.PaintCross     => "It paints a row and a column.",
        _                        => "",
    };

    private static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

    /// <summary>
    /// Короткое обучение: маскот представляет буст → игрок перекрашивает его группу → итог с порогом группы
    /// (числа берутся из GameConfig.boostSpawnRules, поэтому всегда совпадают с настройками).
    /// </summary>
    private void ApplyBoostIntroTutorial(LevelData data)
    {
        var boosts = FindIntroBoostCells(data);
        if (boosts.Count == 0) { data.hasTutorial = false; data.tutorialSteps = new List<TutorialStep>(); return; }

        int level = data.levelNumber;
        int firstBoostLevel = int.MaxValue;
        foreach (var r in _config.boostSpawnRules) firstBoostLevel = Mathf.Min(firstBoostLevel, r.minLevel);
        bool isFirstBoost = level == firstBoostLevel;

        var types = new List<BoostType>();
        foreach (var b in boosts) if (!types.Contains(b.type)) types.Add(b.type);
        var main = boosts[0];

        // 1. знакомство
        string intro;
        if (types.Count == 1)
            intro = (isFirstBoost ? $"Your first boost: {BoostName(main.type)}! " : $"New boost: {BoostName(main.type)}! ")
                    + BoostDescription(main.type);
        else if (types.Count == 2 && types.Contains(BoostType.PaintRow) && types.Contains(BoostType.PaintColumn))
            intro = "New boosts: the Row and the Column!";
        else
        {
            var names = new List<string>();
            foreach (var ty in types) names.Add(BoostName(ty));
            intro = $"New boosts: {string.Join(" and ", names)}!";
        }

        // 3. итог — порог группы для этого буста и все бусты, открытые с тем же порогом
        int threshold = 0;
        foreach (var r in _config.boostSpawnRules) if (r.boostType == main.type) { threshold = r.minGroupSize; break; }
        var same = new List<string>();
        foreach (var r in _config.boostSpawnRules)
            if (r.minLevel <= level && r.minGroupSize == threshold)
            {
                string n = BoostName(r.boostType).Replace("the ", "a ");
                if (!same.Contains(n)) same.Add(n);
            }
        string outro;
        if (isFirstBoost)
            outro = $"Pop {threshold}+ balloons at once to earn a boost!";
        else
        {
            outro = "";
            if (types.Count > 1)
                { }
            outro += $"Pop {threshold}+ to get {string.Join(" or ", same)}.";
            if (main.type == BoostType.PaintDiagonal) outro += " Diagonal balloons don't join into one group, so plan carefully.";
        }

        var spots = new List<Vector2Int>();
        foreach (var b in boosts) spots.Add(b.cell);

        data.hasTutorial = true;
        data.tutorialSteps = new List<TutorialStep>
        {
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Happy, message = intro, spotGroups = spots, buttonText = "" },
            new TutorialStep { kind = TutorialStepKind.Action, mascot = MascotPose.Talk, actionCell = main.cell, buttonText = "",
                               message = "Paint its group!" },
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Happy, dim = false, delayBefore = 0.3f,
                               message = outro, buttonText = "" },
        };
    }

    // ── Обучение туману (первый уровень с туманом) ──

    private Vector2Int _fogActionCell = new Vector2Int(-1, -1);

    /// <summary>
    /// Обучение облакам: у края облаков — группа ровно из 3 открытых шариков (в ряд или столбик), касающаяся 2–3
    /// облачных клеток (лучше 3), ближе к центру. Цвет — такой, которого нет у соседей, чтобы группа не разрослась.
    /// Средняя клетка группы — клетка обучающего хода.
    /// </summary>
    private void CarveFogTutorialGroup(LevelData data)
    {
        int cols = data.columns, rows = data.rows;
        bool Open(int c, int r) => c >= 0 && c < cols && r >= 0 && r < rows && !data.IsFogged(c, r)
                                   && data.GetCell(c, r) >= 0 && data.GetCell(c, r) < GameConfig.COLOR_COUNT;
        Vector2Int[] best = null; float bestScore = float.MaxValue;
        foreach (var step in new[] { new Vector2Int(1, 0), new Vector2Int(0, 1) })
        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
        {
            var cells = new[] { new Vector2Int(c, r), new Vector2Int(c, r) + step, new Vector2Int(c, r) + step * 2 };
            bool ok = true;
            foreach (var p in cells) if (!Open(p.x, p.y)) { ok = false; break; }
            if (!ok) continue;
            var fog = new HashSet<Vector2Int>();
            foreach (var p in cells)
                foreach (var d in new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down })
                    if (data.IsFogged(p.x + d.x, p.y + d.y)) fog.Add(p + d);
            if (fog.Count < 2) continue;
            var mid = cells[1];
            float score = (fog.Count == 3 ? 0f : fog.Count == 2 ? 6f : 3f * (fog.Count - 3))
                        + Mathf.Abs(mid.x - (cols - 1) / 2f) + Mathf.Abs(mid.y - rows / 2f) * 0.3f;
            if (score < bestScore) { bestScore = score; best = cells; }
        }
        if (best == null) return;

        var inGroup = new HashSet<Vector2Int>(best);
        var neighbourColors = new HashSet<int>();
        foreach (var p in best)
            foreach (var d in new[] { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down })
            {
                var q = p + d;
                if (!inGroup.Contains(q) && Open(q.x, q.y)) neighbourColors.Add(data.GetCell(q.x, q.y));
            }
        int color = _activePalette.Find(col => !neighbourColors.Contains(col));
        if (neighbourColors.Contains(color) || !_activePalette.Contains(color)) color = data.GetCell(best[1].x, best[1].y);
        foreach (var p in best) data.SetCell(p.x, p.y, color);
        _fogActionCell = best[1];
    }

    /// <summary>Клетка для обучающего хода: подготовленная группа у облаков, иначе — открытый шарик рядом с ними, ближе к центру.</summary>
    private Vector2Int FindFogActionCell(LevelData data)
    {
        if (_fogActionCell.x >= 0 && !data.IsFogged(_fogActionCell.x, _fogActionCell.y)) return _fogActionCell;
        var best = new Vector2Int(-1, -1);
        float bestD = float.MaxValue;
        for (int c = 0; c < data.columns; c++)
        for (int r = 0; r < data.rows; r++)
        {
            int code = data.GetCell(c, r);
            if (code < 0 || code >= GameConfig.COLOR_COUNT || data.IsFogged(c, r)) continue;
            bool nearFog = data.IsFogged(c - 1, r) || data.IsFogged(c + 1, r) || data.IsFogged(c, r - 1) || data.IsFogged(c, r + 1);
            if (!nearFog) continue;
            float d = Mathf.Abs(c - data.columns / 2f) + Mathf.Abs(r - data.rows / 2f) * 0.5f;
            if (d < bestD) { bestD = d; best = new Vector2Int(c, r); }
        }
        return best;
    }

    /// <summary>Первой краской — цвет, отличный от группы обучающего хода (иначе её нечем перекрасить).</summary>
    private void ReorderQueueForFogIntro(LevelData data)
    {
        var cell = FindFogActionCell(data);
        if (cell.x < 0 || data.toolQueue == null || data.toolQueue.Count == 0) return;
        int groupColor = data.GetCell(cell.x, cell.y);
        int firstNeedle = data.toolQueue.FindIndex(e => e.toolType == ToolType.Needle);
        if (firstNeedle < 0) firstNeedle = data.toolQueue.Count;
        int idx = data.toolQueue.FindIndex(0, firstNeedle, e => e.toolType == ToolType.Paint && e.colorIndex != groupColor);
        if (idx > 0)
        {
            var e = data.toolQueue[idx];
            data.toolQueue.RemoveAt(idx);
            data.toolQueue.Insert(0, e);
        }
        else if (idx < 0)
            data.toolQueue.Insert(0, new ToolEntry { toolType = ToolType.Paint, colorIndex = _activePalette.Find(c => c != groupColor) });
    }

    /// <summary>Знакомство с облаками (в коде — туман): что это → перекрасить группу рядом → чем туман снимается, а чем нет.</summary>
    private void ApplyFogTutorial(LevelData data)
    {
        var cell = FindFogActionCell(data);
        if (cell.x < 0) { data.hasTutorial = false; data.tutorialSteps = new List<TutorialStep>(); return; }
        data.hasTutorial = true;
        data.tutorialSteps = new List<TutorialStep>
        {
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Angry, spotFog = true, buttonText = "",
                               message = "Clouds hide balloons. You can't use them." },
            new TutorialStep { kind = TutorialStepKind.Action, mascot = MascotPose.Talk, actionCell = cell, buttonText = "",
                               message = "Paint this group to blow the clouds away!" },
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Happy, dim = false, delayBefore = 0.4f, buttonText = "",
                               message = "Paint, pops and boosts clear the clouds." },
        };
    }

    /// <summary>Первый уровень с блоками: что такое блок → его ломает только бомба (бомбы уже знакомы с ур. 3).</summary>
    private void ApplyBlockTutorial(LevelData data)
    {
        data.hasTutorial = true;
        data.tutorialSteps = new List<TutorialStep>
        {
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Angry, spotBlocks = true, buttonText = "",
                               message = BlockTutorialText1 },
            new TutorialStep { kind = TutorialStepKind.Info, mascot = MascotPose.Happy, dim = false, buttonText = "",
                               message = BlockTutorialText2 },
        };
    }

    private const string BlockTutorialText1 = "This is a block. It can't be painted or popped, and it splits groups apart.";
    private const string BlockTutorialText2 = "Balloons float right through it. Only a Bomb blast can break it!";

    /// <summary>Одна подсказка на первом уровне с птичками.</summary>
    private void ApplyBirdTutorialStep(LevelData data)
    {
        data.hasTutorial = true;
        data.tutorialSteps = new List<TutorialStep>
        {
            new TutorialStep
            {
                highlightTarget = TutorialHighlightTarget.Grid,
                title   = "Birds",
                message = "Pop balloons above a bird to let it fly away!",
                buttonText = "Got it!",
                trigger = TutorialTrigger.OnLevelStart,
            },
        };
    }

    // ── Активная палитра уровня (ограничение числа цветов на поле) ──

    private List<int> _activePalette = new List<int> { 0, 1, 2, 3, 4 };

    /// <summary>
    /// Выбирает случайное подмножество цветов размера GetPaletteSize(level) — именно эти
    /// цвета будут использоваться во ВСЕЙ сетке и очередях пополнения этого уровня.
    /// Вызывается один раз в начале генерации (из GenerateGrid), переиспользуется
    /// GenerateRefillQueues/GenerateGoals той же генерации.
    /// </summary>
    private void RefreshActivePalette(int level)
    {
        int size = Mathf.Clamp(_config != null ? _config.GetPaletteSize(level) : GameConfig.COLOR_COUNT,
                                1, GameConfig.COLOR_COUNT);
        var all = new List<int> { 0, 1, 2, 3, 4 };
        Shuffle(all);
        _activePalette = all.GetRange(0, size);
    }

    private int GetRandomPaletteColor() => _activePalette[Random.Range(0, _activePalette.Count)];

    // ── Генерация сетки ──────────────────────

    private void GenerateGrid(LevelData data)
    {
        RefreshActivePalette(data.levelNumber);

        int cols = data.columns;
        int rows = data.rows;

        data.gridCells = new int[cols * rows];

        // Заполняем случайными цветами из активной палитры уровня
        for (int c = 0; c < cols; c++)
            for (int r = 0; r < rows; r++)
                data.SetCell(c, r, GetRandomPaletteColor());

        // Сначала птички (по одной в столбец), потом блоки — только в столбцах БЕЗ птичек,
        // чтобы птичке ничего не мешало подняться до верха.
        var birdColumns = PlaceBirds(data, _birdCount);

        // Вставляем неразрушаемые блоки
        if (_addIndestructibles && _indestructibleCount > 0)
            PlaceIndestructibles(data, _indestructibleCount, birdColumns);

        // Вставляем бусты (новый формат: базовый_код + colorIndex).
        // boostedColors — цвета уже занятых ячеек; PaintSameColor исключает их из кандидатов.
        var boostedColors = new HashSet<int>();
        if (_addBomb           && _bombCount           > 0) PlaceBoostsOfType(data, GameConfig.CELL_BOOST_BOMB_BASE,           _bombCount,           usedColorsOut: boostedColors);
        if (_addPaintRow       && _paintRowCount       > 0) PlaceBoostsOfType(data, GameConfig.CELL_BOOST_PAINTROW_BASE,       _paintRowCount,        usedColorsOut: boostedColors);
        if (_addPaintCol       && _paintColCount       > 0) PlaceBoostsOfType(data, GameConfig.CELL_BOOST_PAINTCOLUMN_BASE,    _paintColCount,        usedColorsOut: boostedColors);
        if (_addPaintSameColor && _paintSameColorCount > 0) PlaceBoostsOfType(data, GameConfig.CELL_BOOST_PAINTSAMECOLOR_BASE, _paintSameColorCount,  excludeColors: boostedColors);

        // Уровень, где буст открывается впервые, — этот буст сразу стоит на стартовом поле
        PlaceIntroBoosts(data);

        BuildFogMask(data);
    }

    /// <summary>
    /// Туман по форме и силе. Сверху — «потолок» с неровным краем (шарики всплывают вверх и сереют в нём);
    /// по бокам — столбцы у краёв с выступами внутрь, нижние строки открыты; углами — прямоугольники в верхних углах.
    /// На блоках тумана нет.
    /// </summary>
    private void BuildFogMask(LevelData data)
    {
        int cols = data.columns, rows = data.rows;
        data.fogMask = new int[cols * rows];
        if (_fogShape == FogShape.None) return;
        int a = Mathf.Clamp(_fogAmount, 1, 3);

        void Fog(int c, int r)
        {
            if (c < 0 || c >= cols || r < 0 || r >= rows) return;
            if (data.GetCell(c, r) == GameConfig.CELL_INDESTRUCTIBLE) return;
            data.fogMask[c * rows + r] = 1;
        }

        switch (_fogShape)
        {
            case FogShape.Top:
            {
                int depth = a == 1 ? 4 : a == 2 ? 6 : rows - 4;      // 4 → 6 → всё, кроме 4 нижних строк
                for (int c = 0; c < cols; c++)
                {
                    int d = depth + (Random.value < 0.35f ? 1 : 0) - (Random.value < 0.2f ? 1 : 0); // неровный край
                    for (int r = 0; r < d; r++) Fog(c, r);
                }
                break;
            }
            case FogShape.Sides:
            {
                int width   = a == 3 ? 3 : 2;                         // столбцов с каждого края
                int open    = a == 1 ? 4 : a == 2 ? 3 : 2;            // нижние строки открыты
                float bulge = a == 1 ? 0.25f : a == 2 ? 0.4f : 0.5f;  // шанс выступа на столбец внутрь
                for (int r = 0; r < rows - open; r++)
                {
                    for (int w = 0; w < width; w++) { Fog(w, r); Fog(cols - 1 - w, r); }
                    if (Random.value < bulge) Fog(width, r);
                    if (Random.value < bulge) Fog(cols - 1 - width, r);
                }
                break;
            }
            case FogShape.Corners:
            {
                int w = a == 3 ? 4 : 3;
                int h = a == 1 ? 4 : a == 2 ? 6 : 8;
                for (int r = 0; r < h; r++)
                {
                    int ww = w + (r < h - 1 && Random.value < 0.3f ? 1 : 0);
                    for (int c = 0; c < ww; c++) { Fog(c, r); Fog(cols - 1 - c, r); }
                }
                break;
            }
        }
    }

    /// <summary>Типы бустов, которые впервые открываются на этом уровне (minLevel == уровень).</summary>
    private List<BoostType> GetIntroBoosts(int level)
    {
        var result = new List<BoostType>();
        if (_config == null || _config.boostSpawnRules == null) return result;
        foreach (var rule in _config.boostSpawnRules)
            if (rule.minLevel == level && !result.Contains(rule.boostType)) result.Add(rule.boostType);
        return result;
    }

    private static int BoostBaseCode(BoostType type) => type switch
    {
        BoostType.Bomb           => GameConfig.CELL_BOOST_BOMB_BASE,
        BoostType.PaintRow       => GameConfig.CELL_BOOST_PAINTROW_BASE,
        BoostType.PaintColumn    => GameConfig.CELL_BOOST_PAINTCOLUMN_BASE,
        BoostType.PaintSameColor => GameConfig.CELL_BOOST_PAINTSAMECOLOR_BASE,
        BoostType.PaintDiagonal  => GameConfig.CELL_BOOST_PAINTDIAGONAL_BASE,
        BoostType.PaintCross     => GameConfig.CELL_BOOST_PAINTCROSS_BASE,
        _                        => -1,
    };

    /// <summary>
    /// Новый на этом уровне буст ставится в стартовую сетку: в средней части поля, внутрь небольшой
    /// группы своего цвета (2–6 шариков) — его легко задействовать краской и хорошо видно эффект.
    /// Несколько новых бустов (строка + столбец на одном уровне) — не вплотную друг к другу.
    /// Блоки, птички и уже стоящие бусты не трогаются.
    /// </summary>
    private void PlaceIntroBoosts(LevelData data)
    {
        var intro = GetIntroBoosts(data.levelNumber);
        if (intro.Count == 0) return;

        int cols = data.columns, rows = data.rows;
        var placed = new List<(int c, int r)>();
        foreach (var type in intro)
        {
            int baseCode = BoostBaseCode(type);
            if (baseCode < 0) continue;

            var good = new List<(int, int)>();
            var any  = new List<(int, int)>();
            for (int c = 2; c <= cols - 3; c++)
            for (int r = rows / 3; r <= rows * 2 / 3; r++)
            {
                int code = data.GetCell(c, r);
                if (code < 0 || code >= GameConfig.COLOR_COUNT) continue;           // только обычный шарик
                bool near = false;
                foreach (var (pc, pr) in placed) if (Mathf.Abs(pc - c) + Mathf.Abs(pr - r) < 3) { near = true; break; }
                if (near) continue;
                any.Add((c, r));
                int size = ColorGroupSize(data, c, r);
                if (size >= 2 && size <= 6) good.Add((c, r));
            }
            var pool = good.Count > 0 ? good : any;
            if (pool.Count == 0) continue;
            var (bc, br) = pool[Random.Range(0, pool.Count)];
            data.SetCell(bc, br, baseCode + data.GetCell(bc, br)); // цвет буста = цвет шарика, на месте которого он стоит
            placed.Add((bc, br));
        }
    }

    /// <summary>Размер одноцветной группы шариков (по 4 соседям) в стартовой сетке.</summary>
    private static int ColorGroupSize(LevelData data, int col, int row)
    {
        int color = data.GetCell(col, row);
        var seen  = new HashSet<(int, int)> { (col, row) };
        var stack = new Stack<(int, int)>();
        stack.Push((col, row));
        while (stack.Count > 0)
        {
            var (c, r) = stack.Pop();
            foreach (var (dc, dr) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int nc = c + dc, nr = r + dr;
                if (nc < 0 || nc >= data.columns || nr < 0 || nr >= data.rows || seen.Contains((nc, nr))) continue;
                int code = data.GetCell(nc, nr);
                bool same = code == color || (code >= 200 && code < 260 && code % 10 == color); // буст того же цвета — в той же группе
                if (!same) continue;
                seen.Add((nc, nr)); stack.Push((nc, nr));
            }
        }
        return seen.Count;
    }

    private void PlaceIndestructibles(LevelData data, int count, HashSet<int> excludeColumns = null)
    {
        // Размещаем случайно, избегая первой и последней строк (чтобы не блокировать весь столбец)
        // и столбцов с птичками (птичка не должна застрять под блоком)
        var positions = GetRandomFreeCells(data, count, minRow: 2, maxRow: data.rows - 3,
                                           excludeColumns: excludeColumns);
        foreach (var (c, r) in positions)
            data.SetCell(c, r, GameConfig.CELL_INDESTRUCTIBLE);
    }

    /// <summary>
    /// Ставит count птичек: каждая в своём столбце, в нижней половине поля (но не в самом низу) —
    /// чтобы до верха ей было далеко. Возвращает занятые столбцы.
    /// </summary>
    private HashSet<int> PlaceBirds(LevelData data, int count)
    {
        var used = new HashSet<int>();
        if (count <= 0) return used;

        var cols = new List<int>();
        for (int c = 0; c < data.columns; c++) cols.Add(c);
        Shuffle(cols);

        int minRow = data.rows / 2;          // 6 при 13 строках
        int maxRow = data.rows - 2;          // не самая нижняя строка
        for (int i = 0; i < Mathf.Min(count, cols.Count); i++)
        {
            int c = cols[i];
            data.SetCell(c, Random.Range(minRow, maxRow + 1), GameConfig.CELL_BIRD);
            used.Add(c);
        }
        return used;
    }

    private void PlaceBoostsOfType(LevelData data, int cellCode, int count,
                                    HashSet<int> excludeColors = null,
                                    HashSet<int> usedColorsOut = null)
    {
        var positions = GetRandomFreeCells(data, count, minRow: 0, maxRow: data.rows - 1,
                                           excludeColors: excludeColors);
        foreach (var (c, r) in positions)
        {
            int originalColor = data.GetCell(c, r); // цвет до перезаписи (0–4)
            usedColorsOut?.Add(originalColor);
            data.SetCell(c, r, cellCode + originalColor); // кодируем цвет: baseCode + colorIndex
        }
    }

    private List<(int col, int row)> GetRandomFreeCells(LevelData data, int count,
                                                         int minRow, int maxRow,
                                                         HashSet<int> excludeColors = null,
                                                         HashSet<int> excludeColumns = null)
    {
        var result = new List<(int, int)>();
        var candidates = new List<(int, int)>();

        for (int c = 0; c < data.columns; c++)
        {
            if (excludeColumns != null && excludeColumns.Contains(c)) continue;
            for (int r = minRow; r <= maxRow; r++)
            {
                int code = data.GetCell(c, r);
                if (code < 0 || code >= GameConfig.COLOR_COUNT) continue;
                if (excludeColors != null && excludeColors.Contains(code)) continue;
                candidates.Add((c, r));
            }
        }

        // Перемешиваем и берём первые count
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            var tmp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = tmp;
        }

        for (int i = 0; i < Mathf.Min(count, candidates.Count); i++)
            result.Add(candidates[i]);

        return result;
    }

    // ── Генерация очередей появления бустов (детерминизм) ────

    /// <summary>
    /// Предрассчитывает по одной случайной последовательности типов буста-награды на КАЖДЫЙ
    /// уникальный набор одновременно доступных бустов (пул), который может возникнуть для этого
    /// уровня (см. GameConfig.boostSpawnRules — level+размер группы определяют пул). Наполнение
    /// случайно один раз здесь, в игре читается строго по порядку (LevelData.DequeueBoostType) —
    /// так прохождение конкретного уровня становится детерминированным.
    /// </summary>
    private void GenerateBoostSpawnQueues(LevelData data)
    {
        data.boostSpawnQueues = new List<BoostPoolQueue>();
        if (_config == null || _config.boostSpawnRules == null || _config.boostSpawnRules.Count == 0)
            return;

        // Перебираем все возможные размеры групп, вплоть до всего поля: группа больше открытых диапазонов
        // получает «самый сильный открытый» буст (GameConfig.GetEligibleBoostTypes) — для таких наборов
        // тоже нужна предрассчитанная очередь.
        int maxSize = Mathf.Max(2, data.columns * data.rows);

        const int QUEUE_LENGTH = 20; // с запасом на любой реалистичный уровень, к тому же Dequeue зациклен

        var seenPools = new List<List<BoostType>>();
        for (int size = 1; size <= maxSize; size++)
        {
            var pool = _config.GetEligibleBoostTypes(size, data.levelNumber);
            if (pool.Count <= 1) continue; // 0 — буста нет, 1 — уже детерминировано, очередь не нужна

            bool alreadySeen = false;
            foreach (var p in seenPools)
                if (BoostPoolsEqual(p, pool)) { alreadySeen = true; break; }
            if (alreadySeen) continue;

            seenPools.Add(pool);

            var seq = new List<BoostType>(QUEUE_LENGTH);
            for (int i = 0; i < QUEUE_LENGTH; i++)
                seq.Add(pool[Random.Range(0, pool.Count)]);

            data.boostSpawnQueues.Add(new BoostPoolQueue { poolTypes = pool, sequence = seq });
        }
    }

    private bool BoostPoolsEqual(List<BoostType> a, List<BoostType> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
    }

    // ── Генерация очередей пополнения ────────

    private void GenerateRefillQueues(LevelData data)
    {
        data.refillQueues = new List<ColumnRefillQueue>();

        for (int c = 0; c < data.columns; c++)
        {
            var q = new ColumnRefillQueue();
            q.cells = new int[_refillQueueSize];
            for (int i = 0; i < _refillQueueSize; i++)
                q.cells[i] = GetRandomPaletteColor();
            data.refillQueues.Add(q);
        }
    }

    // ── Генерация целей ───────────────────────

    private void GenerateGoals(LevelData data)
    {
        // Целевые цвета берём только из активной палитры этого уровня (GenerateGrid её уже выбрал) —
        // иначе цель могла бы ссылаться на цвет, которого на поле вообще нет.
        int colorCount = Mathf.Clamp(_targetColorCount, 1, _activePalette.Count);
        int totalBalls = Mathf.Max(colorCount, _totalTargetBalls);
        int minPer     = _config.minBallsPerTargetColor;

        var allColors = new List<int>(_activePalette);
        Shuffle(allColors);
        var chosen = allColors.GetRange(0, colorCount);

        // Распределяем totalBalls между цветами (минимум minPer на каждый)
        int[] counts = new int[colorCount];
        for (int i = 0; i < colorCount; i++) counts[i] = minPer;
        int remaining = totalBalls - minPer * colorCount;
        for (int i = 0; i < remaining; i++)
            counts[Random.Range(0, colorCount)]++;

        data.goals = new List<GoalEntry>();
        for (int i = 0; i < colorCount; i++)
            data.goals.Add(new GoalEntry { colorIndex = chosen[i], count = counts[i] });

        // Цель «птички» — по числу реально поставленных в сетку птичек
        int birds = 0;
        foreach (int code in data.gridCells) if (code == GameConfig.CELL_BIRD) birds++;
        if (birds > 0)
            data.goals.Add(new GoalEntry { colorIndex = GameConfig.GOAL_BIRD, count = birds });
    }

    // ── Генерация очереди инструментов ───────

    /// <summary>
    /// Очередь инструментов: сегменты «несколько красок → игла». Правила (решения пользователя 2026-12-03):
    ///  • в сегменте все краски РАЗНЫХ цветов (никаких двух одинаковых подряд);
    ///  • ровно одна целевая краска: прямо перед иглой, а с вероятностью targetPaintEarlyChance — на позицию раньше;
    ///    целевые цвета чередуются по сегментам;
    ///  • остальные краски — по возможности НЕцелевых цветов палитры уровня;
    ///  • красок в сегменте: 2–3 при 4 цветах, 2–4 при 5, на уровнях с птичками 3–4 (не больше, чем цветов в палитре).
    /// needles — кандидат-бюджет для решателя (он выберет минимум и обрежет лишнее).
    /// </summary>
    private void GenerateToolQueue(LevelData data)
    {
        if (_config == null) return;

        var targetColors = new List<int>();
        foreach (var g in data.goals)
            if (g.colorIndex != GameConfig.GOAL_BIRD && !targetColors.Contains(g.colorIndex))
                targetColors.Add(g.colorIndex);
        if (targetColors.Count == 0) targetColors.Add(GetRandomPaletteColor()); // только птички — краски любые

        bool hasBirds = System.Array.IndexOf(data.gridCells, GameConfig.CELL_BIRD) >= 0;
        var (segMin, segMax) = hasBirds ? (_config.birdSegmentMinPaints, _config.birdSegmentMaxPaints)
                                        : _config.GetSegmentPaintRange(data.levelNumber);
        int maxPaints = Mathf.Clamp(segMax, 1, _activePalette.Count);
        int minPaints = Mathf.Clamp(segMin, 1, maxPaints);
        int needles   = Mathf.Max(1, _needleCount);

        var queue = new List<ToolEntry>();
        int tIdx  = 0;
        for (int seg = 0; seg < needles; seg++)
        {
            int n          = Random.Range(minPaints, maxPaints + 1);
            int targetSlot = (n >= 2 && Random.value < _config.targetPaintEarlyChance) ? n - 2 : n - 1;
            int target     = targetColors[tIdx++ % targetColors.Count];

            var colors = new int[n];
            var used   = new HashSet<int> { target };
            colors[targetSlot] = target;
            for (int i = 0; i < n; i++)
            {
                if (i == targetSlot) continue;
                var pool = _activePalette.FindAll(c => !used.Contains(c) && !targetColors.Contains(c)); // нецелевые
                if (pool.Count == 0) pool = _activePalette.FindAll(c => !used.Contains(c));           // любые неповторяющиеся
                int prev = i > 0 ? colors[i - 1] : -1;
                if (pool.Count == 0) pool = _activePalette.FindAll(c => c != prev && c != target);      // запасной вариант
                int col = pool[Random.Range(0, pool.Count)];
                colors[i] = col;
                used.Add(col);
            }
            foreach (int col in colors) queue.Add(new ToolEntry { toolType = ToolType.Paint, colorIndex = col });
            queue.Add(new ToolEntry { toolType = ToolType.Needle });
        }
        data.toolQueue = queue;
    }

    // ── Загрузка настроек из существующего asset ──

    private void LoadFromAsset(LevelData asset)
    {
        _levelNumber     = asset.levelNumber;
        _columns         = asset.columns > 0 ? asset.columns : (_config != null ? _config.targetColumns : 9);
        _rows            = asset.rows > 0 ? asset.rows : (_config != null ? _config.rows : 13);
        _gravity         = asset.gravityOverride;
        _mode            = asset.gameModeOverride;
        _fillMode        = asset.indestructibleFillOverride;
        _addIndestructibles = asset.HasIndestructibles();
        _birdCount = 0;
        foreach (int code in asset.gridCells) if (code == GameConfig.CELL_BIRD) _birdCount++;
        _fogShape = asset.HasFog() ? FogShape.Top : FogShape.None; // форму по маске не восстанавливаем — только признак
        _boostActivation    = asset.boostActivationMode;
        // Определяем наличие каждого типа буста по ячейкам сетки
        _addBomb           = HasBoostType(asset, GameConfig.CELL_BOOST_BOMB_BASE,           GameConfig.CELL_BOOST_BOMB);
        _addPaintRow       = HasBoostType(asset, GameConfig.CELL_BOOST_PAINTROW_BASE,       GameConfig.CELL_BOOST_PAINTROW);
        _addPaintCol       = HasBoostType(asset, GameConfig.CELL_BOOST_PAINTCOLUMN_BASE,    GameConfig.CELL_BOOST_PAINTCOLUMN);
        _addPaintSameColor = HasBoostType(asset, GameConfig.CELL_BOOST_PAINTSAMECOLOR_BASE, GameConfig.CELL_BOOST_PAINTSAMECOLOR);
        // Заполняем параметры целей из загруженного asset-а
        if (asset.goals != null && asset.goals.Count > 0)
        {
            _targetColorCount = 0;
            _totalTargetBalls = 0;
            foreach (var g in asset.goals)
            {
                if (g.colorIndex == GameConfig.GOAL_BIRD) continue;
                _targetColorCount++;
                _totalTargetBalls += g.count;
            }
        }
        else
        {
            RefreshGoalDefaults();
        }
        _prevLevelNumber = _levelNumber;
        SetStatus("Настройки загружены из asset.");
    }

    // ── Сохранение ───────────────────────────

    private string SaveAssetToFile(LevelData data, int levelNumber)
    {
        string folder = $"Assets/Resources/Levels";
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        string fileName = $"Level_{levelNumber:D3}.asset";
        string path = Path.Combine(folder, fileName);

        // Если файл уже есть — добавляем суффикс
        if (File.Exists(path))
        {
            string newName = $"Level_{levelNumber:D3}_{System.DateTime.Now:HHmmss}.asset";
            path = Path.Combine(folder, newName);
        }

        AssetDatabase.CreateAsset(data, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = data;
        return path;
    }

    private void SaveAsset(LevelData data)
    {
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
    }

    // ── Утилиты ─────────────────────────────

    // Проверяет наличие буста: newBase — новый формат (диапазон base..base+4),
    // oldCode — старый формат (точное совпадение, для совместимости).
    private bool HasBoostType(LevelData data, int newBase, int oldCode)
    {
        if (data.gridCells == null) return false;
        foreach (int code in data.gridCells)
            if ((code >= newBase && code < newBase + GameConfig.COLOR_COUNT) || code == oldCode)
                return true;
        return false;
    }

    private void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private int GetRandomFromSet(HashSet<int> set)
    {
        int idx = Random.Range(0, set.Count);
        foreach (int v in set)
            if (idx-- == 0) return v;
        return 0;
    }

    private void SetStatus(string msg, bool error = false)
    {
        _statusMessage = msg;
        _statusIsError = error;
        Repaint();
    }
}
#endif

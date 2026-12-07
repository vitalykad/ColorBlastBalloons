// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Data/LevelData.cs                               │
// │                                                                      │
// │ НЕ добавлять на объект сцены — это ScriptableObject.                 │
// │                                                                      │
// │ ЧТО СДЕЛАТЬ:                                                         │
// │  1. Положи скрипт в Assets/Scripts/Data/LevelData.cs                │
// │  2. Уровни создаются через окно PaintBalls → Level Generator        │
// │     (скрипт LevelGeneratorWindow.cs) — сохраняются автоматически    │
// │     в Assets/Resources/Levels/Level_001.asset и т.д.                │
// │  3. Можно открыть любой Level_XXX.asset в инспекторе и              │
// │     вручную поменять сетку, добавить блоки или бусты                │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Данные одного уровня игры «Краски».
/// Хранится как ScriptableObject в Assets/Resources/Levels/Level_XXX.asset
///
/// Сетка: gridCells[col * rows + row], row 0 = верхняя строка.
/// Коды: 0–4 = цвет шарика, 10 = неразрушаемый блок, 20+ = буст, -1 = пусто.
/// </summary>
[CreateAssetMenu(fileName = "Level_001", menuName = "PaintBalls/LevelData")]
public class LevelData : ScriptableObject
{
    // ─────────────────────────────────────────
    // МЕТА
    // ─────────────────────────────────────────
    [Header("Meta")]
    [Tooltip("Номер уровня (1-based)")]
    public int levelNumber = 1;

    [Tooltip("Отображаемое название (опционально)")]
    public string levelDisplayName = "";

    [Tooltip("Переопределить режим игры для этого уровня")]
    public GameModeLevelOverride gameModeOverride = GameModeLevelOverride.Default;

    [Tooltip("Переопределить гравитацию для этого уровня")]
    public GravityOverride gravityOverride = GravityOverride.Default;

    [Tooltip("Уровень спроектирован вручную (например, с обучением) — генератор его НЕ трогает: " +
             "одиночная генерация останавливается с предупреждением, пакетная — пропускает уровень.")]
    public bool lockedForGenerator = false;

    // ─────────────────────────────────────────
    // РАЗМЕР СЕТКИ
    // ─────────────────────────────────────────
    [Header("Grid Size")]
    [Tooltip("Столбцов. 0 = адаптивное из GameConfig")]
    public int columns = 0;

    [Tooltip("Строк. 0 = из GameConfig")]
    public int rows = 0;

    // ─────────────────────────────────────────
    // СТАРТОВАЯ СЕТКА
    // ─────────────────────────────────────────
    [Header("Starting Grid")]
    [Tooltip("Стартовые коды ячеек. Размер: columns * rows. Индекс: col * rows + row.")]
    public int[] gridCells = new int[0];

    [Tooltip("Туман: 1 — клетка в тумане (шарик в ней серый и недоступен, пока туман не снят краской или бустом). " +
             "Индекс как у gridCells: col * rows + row. Пусто — тумана нет.")]
    public int[] fogMask = new int[0];

    public bool IsFogged(int col, int row)
    {
        if (rows <= 0 || fogMask == null) return false;
        int idx = col * rows + row;
        return idx >= 0 && idx < fogMask.Length && fogMask[idx] != 0;
    }

    public bool HasFog()
    {
        if (fogMask == null) return false;
        foreach (int f in fogMask) if (f != 0) return true;
        return false;
    }

    public int GetCell(int col, int row)
    {
        if (rows <= 0) return 0;
        int idx = col * rows + row;
        if (idx < 0 || idx >= gridCells.Length) return 0;
        return gridCells[idx];
    }

    public void SetCell(int col, int row, int value)
    {
        if (rows <= 0) return;
        int idx = col * rows + row;
        if (idx >= 0 && idx < gridCells.Length)
            gridCells[idx] = value;
    }

    // ─────────────────────────────────────────
    // ОЧЕРЕДИ ПОПОЛНЕНИЯ ПО СТОЛБЦАМ
    // ─────────────────────────────────────────
    [Header("Refill Queues (per column)")]
    [Tooltip("Очередь пополнения для каждого столбца. Количество = columns.")]
    public List<ColumnRefillQueue> refillQueues = new List<ColumnRefillQueue>();

    /// <summary>
    /// Следующий код шара для столбца col.
    /// Возвращает -1 если очередь исчерпана — GridManager сгенерирует случайный.
    /// </summary>
    public int DequeueRefill(int col)
    {
        if (col < 0 || col >= refillQueues.Count) return -1;
        return refillQueues[col].Dequeue();
    }

    public void ResetRefillQueues()
    {
        foreach (var q in refillQueues)
            q.Reset();
    }

    // ─────────────────────────────────────────
    // ОЧЕРЕДЬ ПОЯВЛЕНИЯ БУСТОВ (детерминизм)
    // ─────────────────────────────────────────
    [Header("Boost Spawn Queues (генерируется автоматически)")]
    [Tooltip("Предрассчитанные (в LevelGeneratorWindow) последовательности типов буста-награды — " +
             "по одной на каждый уникальный набор одновременно доступных бустов (см. GameConfig.boostSpawnRules). " +
             "Наполнение случайно на этапе генерации уровня, но в игре читается строго по порядку — " +
             "прохождение детерминировано, RNG в рантайме не используется.")]
    public List<BoostPoolQueue> boostSpawnQueues = new List<BoostPoolQueue>();

    public void ResetBoostQueues()
    {
        foreach (var q in boostSpawnQueues)
            q.Reset();
    }

    /// <summary>
    /// Следующий тип буста-награды для группы данного размера — читает предрассчитанную
    /// очередь (см. LevelGeneratorWindow.GenerateBoostSpawnQueues), НЕ бросает кубик в рантайме.
    /// Возвращает BoostType.None, если для этого размера/уровня буст не положен вовсе.
    /// </summary>
    public BoostType DequeueBoostType(int groupSize, int level, GameConfig config)
    {
        var pool = config.GetEligibleBoostTypes(groupSize, level);
        if (pool.Count == 0) return BoostType.None;
        if (pool.Count == 1) return pool[0]; // единственный кандидат — очередь не нужна

        foreach (var q in boostSpawnQueues)
            if (q.MatchesPool(pool))
                return q.Dequeue();

        // Нет предрассчитанной очереди для этого набора бустов (уровень не перегенерирован
        // после правки GameConfig.boostSpawnRules) — безопасный детерминированный запасной вариант.
        return pool[0];
    }

    // ─────────────────────────────────────────
    // ОЧЕРЕДЬ ИНСТРУМЕНТОВ
    // ─────────────────────────────────────────
    [Header("Tool Queue")]
    [Tooltip("Последовательность инструментов уровня.")]
    public List<ToolEntry> toolQueue = new List<ToolEntry>();

    [Tooltip("Минимальное число игл для прохождения уровня — рассчитывается LevelSolver в LevelGeneratorWindow.\n" +
             "0 = не рассчитано (для таких уровней GameManager использует старую систему звёзд по доле оставшейся очереди).\n" +
             "Если рассчитано: 3 звезды = до +1 иглы, 2 звезды = +2, 1 звезда = +3..+4 (пороги — GameConfig, раздел Stars).")]
    public int optimalNeedleCount = 0;

    // ─────────────────────────────────────────
    // ЦЕЛИ УРОВНЯ
    // ─────────────────────────────────────────
    [Header("Goals")]
    [Tooltip("Цвета и количество шаров, которые нужно уничтожить.")]
    public List<GoalEntry> goals = new List<GoalEntry>();

    // ─────────────────────────────────────────
    // НЕРАЗРУШАЕМЫЕ ОБЪЕКТЫ
    // ─────────────────────────────────────────
    [Header("Indestructible Settings")]
    [Tooltip("Вариант 1 (SplitColumn): шары не пересекают блок, столбец делится на секции.\n" +
             "Вариант 2 (LeaveGaps): пустые ячейки остаются дырками.\n" +
             "Default = значение из GameConfig.")]
    public IndestructibleFillOverride indestructibleFillOverride = IndestructibleFillOverride.Default;

    // ─────────────────────────────────────────
    // БУСТЫ
    // ─────────────────────────────────────────
    [Header("Boost Settings")]
    [Tooltip("DirectClick — буст активируется только при клике краской прямо по нему.\n" +
             "GroupRepaint — срабатывает при перекраске любого шара из той же группы.")]
    public BoostActivationMode boostActivationMode = BoostActivationMode.DirectClick;

    // ─────────────────────────────────────────
    // ФОН (небо)
    // ─────────────────────────────────────────
    [Header("Background")]
    [Tooltip("Переопределить цвет неба для этого уровня. " +
             "Если Use Level Sky = false — используются цвета из BackgroundController.")]
    public bool useLevelSky = false;
    public Color skyTopColor    = new Color(0.53f, 0.81f, 0.98f);
    public Color skyBottomColor = new Color(0.87f, 0.95f, 1.00f);

    // ─────────────────────────────────────────
    // ТУТОРИАЛ
    // ─────────────────────────────────────────
    [Header("Tutorial")]
    [Tooltip("Включить туториал на этом уровне. Показывается только один раз " +
             "(запоминается через PlayerPrefs по ключу tutorial_done_level_N).")]
    public bool hasTutorial = false;

    [Tooltip("Шаги туториала — показываются по порядку.")]
    public List<TutorialStep> tutorialSteps = new List<TutorialStep>();

    /// <summary>Уникальный ключ PlayerPrefs для этого туториала.</summary>
    public string TutorialDoneKey => $"tutorial_v2_done_level_{levelNumber}"; // v2 — сценарное обучение с маскотом

    // ─────────────────────────────────────────
    // ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ
    // ─────────────────────────────────────────

    public int GetColumns(GameConfig cfg) => columns > 0 ? columns : cfg.targetColumns;
    public int GetRows(GameConfig cfg)    => rows > 0 ? rows : cfg.rows;

    public GravityDirection GetGravity(GameConfig cfg)
    {
        if (gravityOverride == GravityOverride.Down) return GravityDirection.Down;
        if (gravityOverride == GravityOverride.Up)   return GravityDirection.Up;
        return cfg.gravityDirection;
    }

    public IndestructibleFillMode GetFillMode(GameConfig cfg)
    {
        if (indestructibleFillOverride == IndestructibleFillOverride.SplitColumn) return IndestructibleFillMode.SplitColumn;
        if (indestructibleFillOverride == IndestructibleFillOverride.LeaveGaps)   return IndestructibleFillMode.LeaveGaps;
        if (indestructibleFillOverride == IndestructibleFillOverride.FlowThrough) return IndestructibleFillMode.FlowThrough;
        return cfg.indestructibleFillMode;
    }

    public bool HasIndestructibles()
    {
        foreach (int c in gridCells)
            if (c == GameConfig.CELL_INDESTRUCTIBLE) return true;
        return false;
    }

    public bool HasBoosts()
    {
        foreach (int c in gridCells)
            if (c >= 20 && c < 30) return true;
        return false;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// ВСПОМОГАТЕЛЬНЫЕ КЛАССЫ
// ─────────────────────────────────────────────────────────────────────────────

[System.Serializable]
public class ColumnRefillQueue
{
    [Tooltip("Коды шаров в порядке появления. -1 = случайный.")]
    public int[] cells = new int[50];

    private int _head = 0;

    public int Dequeue()
    {
        if (_head >= cells.Length) return -1;
        return cells[_head++];
    }

    public void Reset() => _head = 0;

    public int Remaining => Mathf.Max(0, cells.Length - _head);
}

/// <summary>
/// Предрассчитанная последовательность типов буста для ОДНОГО конкретного набора
/// одновременно доступных бустов (например [PaintRow, PaintColumn] для группы 20-30 на уровне 15+).
/// poolTypes — отсортированный ключ набора (см. GameConfig.GetEligibleBoostTypes), sequence —
/// сами значения, случайно сгенерированные один раз в LevelGeneratorWindow.
/// </summary>
[System.Serializable]
public class BoostPoolQueue
{
    [Tooltip("Отсортированный набор типов буста, которым принадлежит эта очередь — служит ключом поиска.")]
    public List<BoostType> poolTypes = new List<BoostType>();

    [Tooltip("Предрассчитанная последовательность — читается по порядку, без RNG в рантайме.")]
    public List<BoostType> sequence = new List<BoostType>();

    private int _head = 0;

    public bool MatchesPool(List<BoostType> candidatePool)
    {
        if (candidatePool.Count != poolTypes.Count) return false;
        for (int i = 0; i < candidatePool.Count; i++)
            if (candidatePool[i] != poolTypes[i]) return false;
        return true;
    }

    public BoostType Dequeue()
    {
        if (sequence == null || sequence.Count == 0) return BoostType.None;
        if (_head >= sequence.Count) _head = 0; // цикл — подстраховка на случай нехватки длины очереди
        return sequence[_head++];
    }

    public void Reset() => _head = 0;
}

[System.Serializable]
public class ToolEntry
{
    public ToolType toolType = ToolType.Paint;

    [Tooltip("Индекс цвета краски (0–4). Только для Paint.")]
    public int colorIndex = 0;

    [Tooltip("Тип буста. Только для Boost.")]
    public BoostType boostType = BoostType.None;
}

[System.Serializable]
public class GoalEntry
{
    [Tooltip("Индекс цвета (0=Red, 1=Blue, 2=Green, 3=Yellow, 4=Purple)")]
    public int colorIndex = 0;

    [Tooltip("Сколько шаров этого цвета нужно уничтожить")]
    public int count = 10;
}

// ─────────────────────────────────────────────────────────────────────────────
// ENUMS
// ─────────────────────────────────────────────────────────────────────────────

public enum ToolType
{
    Paint,
    Needle,
    Boost,
}

public enum GameModeLevelOverride
{
    Default,
    PaintBalls,
    Balloons,
}

public enum GravityOverride
{
    Default,
    Down,
    Up,
}

/// <summary>
/// Поведение столбца при наличии неразрушаемого блока.
/// Можно переключать галочкой прямо в инспекторе уровня.
/// </summary>
public enum IndestructibleFillOverride
{
    Default,
    /// <summary>Вариант 1: столбец делится на независимые секции выше и ниже блока.</summary>
    SplitColumn,
    /// <summary>Вариант 2: пустые ячейки остаются дырками.</summary>
    LeaveGaps,
    /// <summary>Вариант 3: шарики снизу поднимаются сквозь блок на пустые места выше.</summary>
    FlowThrough,
}

// ─────────────────────────────────────────────────────────────────────────────
// ТУТОРИАЛ
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Один шаг туториала.
/// Настраивается в инспекторе LevelData — просто добавь элемент в список.
/// </summary>
[System.Serializable]
public class TutorialStep
{
    [Tooltip("Что подсветить на экране")]
    public TutorialHighlightTarget highlightTarget = TutorialHighlightTarget.None;

    [Tooltip("Заголовок подсказки")]
    public string title = "";

    [TextArea(2, 5)]
    [Tooltip("Текст объяснения")]
    public string message = "";

    [Tooltip("Текст кнопки продолжения")]
    public string buttonText = "Понятно!";

    [Tooltip("Ждать конкретного игрового события прежде чем показать этот шаг. " +
             "None = показать сразу при старте уровня.")]
    public TutorialTrigger trigger = TutorialTrigger.OnLevelStart;

    [Tooltip("Для триггера OnFirstNeedleInQueue — показать когда иголка первая в очереди")]
    public bool triggerOnNeedleFirst = false;

    // ── Сценарное обучение (шаги идут строго по порядку) ──

    [Tooltip("Info — объяснение, продолжить тапом в любом месте.\n" +
             "Action — игрок должен применить текущий инструмент к группе в Action Cell (нажать можно только туда).\n" +
             "Auto — показать и через Auto Duration сек перейти дальше самому.")]
    public TutorialStepKind kind = TutorialStepKind.Info;

    [Tooltip("Поза маскота-птички (None — без маскота)")]
    public MascotPose mascot = MascotPose.Talk;

    [Tooltip("Затемнять всё, кроме подсвеченных мест")]
    public bool dim = true;

    [Header("Что подсветить (вырезы в затемнении)")]
    public bool spotGoalPanel;
    public bool spotToolQueue;
    [Tooltip("Только активный (первый) инструмент очереди")]
    public bool spotActiveTool;
    [Tooltip("Все шарики со звёздочкой (цвета цели)")]
    public bool spotTargetBalls;
    [Tooltip("Группы шариков по клеткам (x = столбец, y = строка, с 0, строка 0 — верхняя). " +
             "Группа вычисляется в момент показа. Клетка с птичкой — птичка и столбец над ней.")]
    public List<Vector2Int> spotGroups = new List<Vector2Int>();
    [Tooltip("Подсветить все клетки с туманом")]
    public bool spotFog;
    [Tooltip("Подсветить все блоки (неразрушаемые шарики)")]
    public bool spotBlocks;

    [Header("Действие (для Action)")]
    [Tooltip("Клетка группы, к которой нужно применить инструмент; нажатие разрешено только по этой группе")]
    public Vector2Int actionCell = new Vector2Int(-1, -1);

    [Header("Время")]
    [Tooltip("Пауза перед показом шага, сек (например, дождаться полёта звёздочек)")]
    public float delayBefore = 0f;
    [Tooltip("Для Auto: сколько секунд держать шаг")]
    public float autoDuration = 2f;
}

public enum TutorialStepKind
{
    Info,    // объяснение — тап, чтобы продолжить
    Action,  // нужно сделать ход в подсвеченную группу
    Auto,    // само уходит через autoDuration
}

public enum MascotPose
{
    None,
    Talk,    // поясняет (клюв открывается-закрывается, пока «говорит»)
    Happy,   // радуется
    Angry,   // сердится
}

/// <summary>Что подсвечивается во время шага туториала.</summary>
public enum TutorialHighlightTarget
{
    None,           // ничего не подсвечивать (просто диалог по центру)
    GoalPanel,      // верхняя панель с целями
    ToolQueue,      // нижняя панель с очередью инструментов
    Grid,           // игровое поле (сетка шариков)
    ActiveTool,     // только активный (первый) инструмент
    SpecificCell,   // конкретная ячейка сетки (задаётся col/row ниже)
}

/// <summary>Когда показывается шаг туториала.</summary>
public enum TutorialTrigger
{
    OnLevelStart,       // сразу при старте уровня
    OnFirstNeedle,      // когда иголка впервые становится активным инструментом
    OnFirstDestroy,     // после первого уничтожения группы
    OnFirstPaint,       // после первого перекрашивания
    OnBoostAppear,      // когда на поле появляется буст
    OnBoostInQueue,     // когда буст-инструмент становится активным
}
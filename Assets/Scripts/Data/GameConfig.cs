// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Resources/GameConfig.cs                                 │
// │                                                                      │
// │ НЕ добавлять на объект сцены — это ScriptableObject.                 │
// │                                                                      │
// │ ЧТО СДЕЛАТЬ:                                                         │
// │  1. Положи скрипт в Assets/Scripts/Data/GameConfig.cs               │
// │  2. В меню Unity: Assets → Create → PaintBalls → GameConfig         │
// │  3. Созданный asset перемести в Assets/Resources/                   │
// │     и назови строго «GameConfig» (GameConfig.asset)                  │
// │  4. Настрой цвета, размеры и тайминги в инспекторе                  │
// └──────────────────────────────────────────────────────────────────────┘

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Центральный конфиг игры «Краски» / «Воздушные шары».
/// Все константы, цвета, переключатели режимов и формулы уровней — здесь.
/// Положите asset в Assets/Resources/GameConfig.asset
/// </summary>
[CreateAssetMenu(fileName = "GameConfig", menuName = "PaintBalls/GameConfig")]
public class GameConfig : ScriptableObject
{
    // ─────────────────────────────────────────
    // SINGLETON
    // ─────────────────────────────────────────
    private static GameConfig _instance;
    public static GameConfig Instance
    {
        get
        {
            if (_instance == null)
                _instance = Resources.Load<GameConfig>("GameConfig");
            return _instance;
        }
    }

    // ─────────────────────────────────────────
    // РЕЖИМ ИГРЫ
    // ─────────────────────────────────────────
    [Header("Game Mode")]
    [Tooltip("Режим игры — влияет на тему визуала и направление гравитации")]
    public GameMode gameMode = GameMode.PaintBalls;

    // ─────────────────────────────────────────
    // ГРАВИТАЦИЯ
    // ─────────────────────────────────────────
    [Header("Gravity")]
    [Tooltip("Down = шары падают вниз (стакан), Up = летят вверх (воздушные шары)")]
    public GravityDirection gravityDirection = GravityDirection.Down;

    /// <summary>True если шары летят вверх (режим воздушных шаров).</summary>
    public bool IsGravityUp => gravityDirection == GravityDirection.Up;

    /// <summary>
    /// Индекс строки, с которой спавнятся новые шары.
    /// Down → строка 0 (верхняя); Up → строка rows-1 (нижняя).
    /// </summary>
    public int GetSpawnRowIndex(int rows) => IsGravityUp ? rows - 1 : 0;

    /// <summary>
    /// Направление движения шаров при падении (+1 = вниз, -1 = вверх).
    /// </summary>
    public int GravitySign => IsGravityUp ? -1 : 1;

    // ─────────────────────────────────────────
    // СЕТКА
    // ─────────────────────────────────────────
    [Header("Grid Settings")]
    public int targetColumns = 9;
    public int rows          = 13;

    public float minBallSizePx = 28f;
    public float maxBallSizePx = 50f;

    [Range(0f, 0.2f)]
    [Tooltip("Зазор между шариками как доля от размера шарика")]
    public float ballSpacingFraction = 0.05f;

    [Tooltip("Кол-во шаров в очереди пополнения на один столбец (из данных уровня)")]
    public int columnRefillQueueSize = 50;

    // ─────────────────────────────────────────
    // ЦВЕТА ШАРИКОВ
    // ─────────────────────────────────────────
    [Header("Ball Colors")]
    public Color colorRed    = new Color(0.93f, 0.23f, 0.23f);
    public Color colorBlue   = new Color(0.20f, 0.47f, 0.95f);
    public Color colorGreen  = new Color(0.18f, 0.75f, 0.38f);
    public Color colorYellow = new Color(0.98f, 0.82f, 0.10f);
    public Color colorPurple = new Color(0.65f, 0.35f, 0.90f);

    public const int COLOR_COUNT = 5;

    public Color GetColor(int index)
    {
        switch (index)
        {
            case 0: return colorRed;
            case 1: return colorBlue;
            case 2: return colorGreen;
            case 3: return colorYellow;
            case 4: return colorPurple;
            default:
                Debug.LogWarning($"[GameConfig] GetColor: неверный индекс {index}");
                return Color.white;
        }
    }

    public int GetRandomColorIndex() => Random.Range(0, COLOR_COUNT);

    // ─────────────────────────────────────────
    // КОДЫ ЯЧЕЕК (для LevelData)
    // ─────────────────────────────────────────
    // Диапазоны кодов в массиве данных уровня:
    //   0–4   → цвет шарика (индекс цвета)
    //   10    → неразрушаемый объект
    //   20–29 → буст (20=Bomb, 21=Rainbow, ...)
    //   -1    → пусто (Empty — только рядом с неразрушаемым)
    public const int CELL_INDESTRUCTIBLE     = 10;
    /// <summary>Птичка в стартовой сетке (в очередях пополнения не встречается).</summary>
    public const int CELL_BIRD               = 30;
    /// <summary>Псевдо-«цвет» цели «выпусти N птичек» в LevelData.goals (не настоящий цвет шарика).</summary>
    public const int GOAL_BIRD               = 100;

    // Старый формат (без цвета, colorIndex = 0) — оставлен для совместимости
    public const int CELL_BOOST_BOMB            = 20;
    public const int CELL_BOOST_PAINTROW        = 21;
    public const int CELL_BOOST_PAINTCOLUMN     = 22;
    public const int CELL_BOOST_PAINTSAMECOLOR  = 23;

    // Новый формат: базовый_код + colorIndex (0–4), цвет шарика сохраняется в коде
    public const int CELL_BOOST_BOMB_BASE           = 200; // 200–204
    public const int CELL_BOOST_PAINTROW_BASE       = 210; // 210–214
    public const int CELL_BOOST_PAINTCOLUMN_BASE    = 220; // 220–224
    public const int CELL_BOOST_PAINTSAMECOLOR_BASE = 230; // 230–234
    public const int CELL_BOOST_PAINTDIAGONAL_BASE  = 240; // 240–244
    public const int CELL_BOOST_PAINTCROSS_BASE     = 250; // 250–254

    public static CellType GetCellType(int code)
    {
        if (code >= 0 && code < COLOR_COUNT)             return CellType.Ball;
        if (code == CELL_INDESTRUCTIBLE)                 return CellType.Indestructible;
        if (code == CELL_BIRD)                           return CellType.Bird;
        if (code >= 20  && code < 30)                    return CellType.Boost; // старый формат
        if (code >= 200 && code < 260)                   return CellType.Boost; // новый формат
        if (code == -1)                                  return CellType.Empty;
        Debug.LogWarning($"[GameConfig] Неизвестный код ячейки: {code}");
        return CellType.Ball;
    }

    // ─────────────────────────────────────────
    // НЕРАЗРУШАЕМЫЕ ОБЪЕКТЫ
    // ─────────────────────────────────────────
    [Header("Indestructible Objects")]
    [Tooltip("Как заполняются пустоты рядом с неразрушаемым блоком")]
    public IndestructibleFillMode indestructibleFillMode = IndestructibleFillMode.SplitColumn;

    // ─────────────────────────────────────────
    // ЭФФЕКТЫ ВЗРЫВА БОМБЫ (BoostVfx)
    // ─────────────────────────────────────────
    [Header("Bomb VFX")]
    public bool  bombVfxEnabled     = true;
    [Tooltip("Длительность белой вспышки в центре, сек")]
    public float bombFlashDuration  = 0.18f;
    [Tooltip("Длительность расходящейся ударной волны (кольца), сек")]
    public float bombRingDuration   = 0.38f;
    [Tooltip("Количество искр цвета краски")]
    public int   bombSparkCount     = 20;
    [Tooltip("Амплитуда тряски камеры в мировых единицах (0 — без тряски)")]
    public float bombShakeAmplitude = 0.12f;
    public float bombShakeDuration  = 0.25f;
    [Tooltip("Количество осколков, когда бомба превращает блок в шарик")]
    public int   blockShardCount    = 7;

    [Header("Line / Same-color boost VFX")]
    [Tooltip("Эффекты бустов строки, столбца и «весь цвет»")]
    public bool  boostVfxEnabled     = true;
    [Tooltip("Длительность светящейся полосы вдоль строки/столбца, сек")]
    public float lineBeamDuration    = 0.4f;
    [Tooltip("Тряска камеры для строки/столбца/всего цвета (0 — без тряски)")]
    public float lineShakeAmplitude  = 0.05f;
    [Tooltip("Искр на каждой клетке, до которой дошла волна буста")]
    public int   cellBurstSparkCount = 3;

    [Header("Bird fly-out VFX")]
    [Tooltip("Пёрышек при вылете птички")]
    public int   birdFeatherCount = 9;
    [Tooltip("Искр-звёздочек при вылете птички")]
    public int   birdSparkCount   = 14;
    [Tooltip("Подлёт «к игроку» (немного вверх, с увеличением), сек")]
    public float birdApproachDuration = 0.45f;
    [Tooltip("Во сколько раз птичка увеличивается при подлёте")]
    public float birdApproachScale    = 2.2f;
    [Tooltip("Зависание перед полётом к цели, сек")]
    public float birdHoverDuration    = 0.25f;
    [Tooltip("Полёт от точки зависания в иконку цели, сек")]
    public float birdToGoalDuration   = 0.6f;
    [Tooltip("Размер птички в момент прибытия в иконку (доля исходного)")]
    public float birdArriveScale      = 0.7f;

    // ─────────────────────────────────────────
    // БУСТЫ
    // ─────────────────────────────────────────
    [Header("Boosts")]
    [Tooltip("Правила выбора типа буста по уровню и размеру уничтоженной группы. maxGroupSize = 0 означает «без верхней границы». Если под размер группы и уровень подходит НЕСКОЛЬКО правил (диапазоны пересекаются), тип буста выбирается из всех подходящих — см. LevelData.boostSpawnQueues (предрассчитанная в редакторе очередь, детерминированная в игре).")]
    // Пороги групп подобраны по реальному распределению размеров групп у иглы (решатель, уровни 5–100, 2026-12-01):
    // <14 — без буста (~28% игл), 14–23 бомба/диагональ (~42%), 24–33 строка/столбец (~23%), 34+ весь цвет/крест (~7–10%). Пересчитано после очередей 2–3/3–5.
    public List<BoostSpawnRule> boostSpawnRules = new List<BoostSpawnRule>
    {
        new BoostSpawnRule { boostType = BoostType.Bomb,           minLevel = 3,  minGroupSize = 14, maxGroupSize = 23 },
        new BoostSpawnRule { boostType = BoostType.PaintRow,       minLevel = 5,  minGroupSize = 14, maxGroupSize = 23 }, // заняла место диагонали (2026-12-04)
        new BoostSpawnRule { boostType = BoostType.PaintColumn,    minLevel = 8, minGroupSize = 24, maxGroupSize = 33 },
        new BoostSpawnRule { boostType = BoostType.PaintSameColor, minLevel = 14, minGroupSize = 34, maxGroupSize = 0  },
        new BoostSpawnRule { boostType = BoostType.PaintCross,     minLevel = 20, minGroupSize = 34, maxGroupSize = 0  },
    };

    /// <summary>
    /// Список типов буста, допустимых для данного уровня и размера уничтоженной группы
    /// (все правила, подходящие по level >= minLevel и по размеру группы), отсортирован
    /// по значению enum — стабильный порядок нужен, чтобы его можно было использовать
    /// как ключ для поиска предрассчитанной очереди в LevelData.boostSpawnQueues.
    /// НЕ содержит рандома — сам выбор конкретного элемента детерминирован через
    /// LevelData.DequeueBoostType (очередь генерируется один раз в LevelGeneratorWindow).
    /// </summary>
    public List<BoostType> GetEligibleBoostTypes(int groupSize, int level)
    {
        var result = new List<BoostType>();
        foreach (var rule in boostSpawnRules)
        {
            if (level < rule.minLevel) continue;
            if (groupSize < rule.minGroupSize) continue;
            if (rule.maxGroupSize > 0 && groupSize > rule.maxGroupSize) continue;
            if (!result.Contains(rule.boostType)) result.Add(rule.boostType);
        }

        // Группа больше всех диапазонов, открытых на этом уровне (например, 25 шариков на 7-м уровне,
        // где строка/столбец за 20–30 ещё закрыты) — даём самый сильный из уже открытых бустов:
        // правила с наибольшим minGroupSize среди тех, чей порог группа превысила. Без этого за самый
        // крутой ход игрок не получал бы ничего.
        if (result.Count == 0)
        {
            int best = -1;
            foreach (var rule in boostSpawnRules)
                if (level >= rule.minLevel && groupSize >= rule.minGroupSize && rule.minGroupSize > best)
                    best = rule.minGroupSize;
            if (best >= 0)
                foreach (var rule in boostSpawnRules)
                    if (level >= rule.minLevel && rule.minGroupSize == best && !result.Contains(rule.boostType))
                        result.Add(rule.boostType);
        }

        result.Sort((a, b) => ((int)a).CompareTo((int)b));
        return result;
    }

    [Tooltip("DirectClick — буст срабатывает при клике краской прямо на него; GroupRepaint — при перекраске любого шара из его группы")]
    public BoostActivationMode boostActivationMode = BoostActivationMode.GroupRepaint;

    // ─────────────────────────────────────────
    // ЦЕЛИ УРОВНЯ
    // ─────────────────────────────────────────
    [Header("Level Goals")]
    public int minBallsPerTargetColor = 4;

    public int GetTargetColorCount(int level)
    {
        if (level <= 5)  return 2;
        if (level <= 20) return 3;
        return 4;
    }

    /// <summary>
    /// Сколько цветов шариков вообще участвует в генерации уровня (палитра сетки/пополнения),
    /// из 5 возможных. На ранних уровнях на 1 меньше — меньше визуального шума, объективно проще,
    /// даже если число целевых цветов (GetTargetColorCount) не менялось.
    /// </summary>
    public int GetPaletteSize(int level)
    {
        if (level <= 8) return 4;          // первые уровни — 4 цвета для знакомства (решение пользователя 2026-12-01)
        return GameConfig.COLOR_COUNT;     // 5 — полная палитра
    }

    [Header("Difficulty after level 50 (sawtooth)")]
    [Tooltip("Начиная с этого уровня рост шариков сменяется «пилой»: волны по Wave Multipliers, пик растёт медленно")]
    public int   sawtoothFromLevel   = 51;
    [Tooltip("Пик волны на первом уровне «пилы» (≈ уровень 50)")]
    public float sawtoothPeakStart   = 80f;
    [Tooltip("На сколько шариков растёт пик за уровень (1.0 — потолок достигается к уровню 71, с него начинается цикл уровней)")]
    public float sawtoothPeakGrowth  = 1.0f;
    [Tooltip("Потолок пика — длиннее уровни не становятся")]
    public float sawtoothPeakMax     = 100f;
    [Tooltip("Множители волны по порядку: рост сложности, пик, затем уровень-передышка")]
    public float[] sawtoothWave      = { 0.75f, 0.85f, 0.95f, 1.0f, 0.65f };

    [Header("Level loop")]
    [Tooltip("После последнего готового уровня игра идёт по кругу с этого уровня до последнего. Выбран так, чтобы " +
             "все механики уже были открыты (к 45-му) и сложность на потолке (пик «пилы» = sawtoothPeakMax к 71-му). " +
             "Длина цикла (последний − этот + 1) кратна длине волны sawtoothWave — волны сложности не сбиваются.")]
    public int loopFromLevel = 71;

    public int GetTotalTargetBalls(int level)
    {
        // Цели крупнее с самого начала; первые уровни растут быстро, дальше — полого (решение пользователя 2026-12-01)
        if (level == 1) return 30;                                                   // обучение (уровень зафиксирован)
        if (level <= 10) return 40 + Mathf.RoundToInt((level - 2) * 2.5f);           // 2 → 40, 10 → 60
        if (level < sawtoothFromLevel) return 60 + Mathf.RoundToInt((level - 10) * 0.5f); // 50 → 80

        // «Пила»: волна из нескольких уровней с ростом и передышкой в конце; пик медленно растёт до потолка
        int   i    = level - sawtoothFromLevel;
        float peak = Mathf.Min(sawtoothPeakStart + i * sawtoothPeakGrowth, sawtoothPeakMax);
        float mult = sawtoothWave != null && sawtoothWave.Length > 0 ? sawtoothWave[i % sawtoothWave.Length] : 1f;
        return Mathf.RoundToInt(peak * mult);
    }

    /// <summary>
    /// Сколько неразрушаемых блоков ставить на уровне — прогрессия сложности.
    /// Интервалы сжаты в начале (новое знакомят быстрее, пока внимание игрока ещё "свежее"),
    /// к концу растягиваются — там уже не нужно вводить что-то новое так часто.
    /// </summary>
    public int GetIndestructibleCount(int level)
    {
        if (level <= 3)  return 0;   // первые уровни — без блоков, знакомство с основной механикой
        if (level <= 8)  return 1;
        if (level <= 14) return 2;
        if (level <= 25) return 3;
        if (level <= 38) return 4;
        return 5;
    }

    /// <summary>
    /// Какой режим заполнения вокруг блоков использовать на уровне — прогрессия механик.
    /// Интервалы сжаты в начале, см. GetIndestructibleCount.
    /// </summary>
    public IndestructibleFillOverride GetFillModeForLevel(int level)
    {
        // Блоки во всей игре работают одинаково: шарики проходят сквозь блок, блок мешает только
        // перекрашивать и собирать группы (так объясняет обучение на ур. 4). SplitColumn и LeaveGaps не используются.
        return IndestructibleFillOverride.FlowThrough;
    }

    /// <summary>
    /// Генеросный запас игл для решателя при автогенерации — реальная длина считается решателем.
    /// Раньше зависел только от числа целевых цветов (фиксированные 16 на уровнях с 4 цветами) —
    /// этого не хватало на поздних уровнях с большим числом целевых шаров (там реальный оптимум
    /// доходил до ~30 игл). Теперь берём максимум с долей от общего числа целевых шаров.
    /// </summary>
    public int GetCandidateNeedleCount(int level) =>
        Mathf.Max(GetTargetColorCount(level) * 4, GetTotalTargetBalls(level) / 2);

    // ─────────────────────────────────────────
    // ПТИЧКИ (цель «выпусти N птичек»)
    // ─────────────────────────────────────────
    [Header("Birds")]
    [Tooltip("Первый уровень с птичками (на нём же — подсказка о птичках)")]
    public int birdsMinLevel = 12;
    [Tooltip("Зерно расписания уровней с птичками. Смена зерна = другое чередование «с птичками / без».")]
    public int birdScheduleSeed = 1207;

    /// <summary>
    /// Есть ли птички на уровне. Начиная с birdsMinLevel уровни идут «пачками»: 1–2 уровня с птичками,
    /// затем 1–2 без (длины пачек случайные, но детерминированные зерном — расписание одинаково при
    /// каждой генерации). Первый уровень с птичками — ровно birdsMinLevel.
    /// </summary>
    public bool HasBirds(int level)
    {
        if (level < birdsMinLevel) return false;
        var rng = new System.Random(birdScheduleSeed);
        int l = birdsMinLevel;
        bool withBirds = true;
        bool first = true;
        while (true)
        {
            int run = rng.Next(1, 3); // 1 или 2 уровня подряд
            // Первая пачка — всегда 2 уровня: на birdsMinLevel обучение, на следующем
            // уровне птички обязательно должны встретиться снова (закрепление).
            if (first) { run = 2; first = false; }
            if (level < l + run) return withBirds;
            l += run;
            withBirds = !withBirds;
        }
    }

    /// <summary>Сколько птичек на уровне с птичками: 1 (только 12–13, знакомство) → 2 с 16-го → 3 с 40-го (не больше одной на столбец).</summary>
    public int GetBirdCount(int level)
    {
        if (!HasBirds(level)) return 0;
        if (level < 16) return 1;
        if (level < 40) return 2;
        return 3;
    }

    /// <summary>Сколько цветных целей на уровне с птичками (вместе с птичками — не больше 4 целей).</summary>
    [Tooltip("Доля шариков-целей на уровне с птичками от обычного уровня того же номера (цветов меньше — шариков на цвет больше)")]
    public float birdLevelBallsFactor = 0.75f;

    /// <summary>Цветных целей на уровне с птичками: 2 (с птичками — 3 цели, не 4). Объём — birdLevelBallsFactor.</summary>
    public int GetTargetColorCountWithBirds(int level) => 2;

    [Tooltip("Красок между иглами на уровнях с птичками (цветных целей там меньше — красок можно больше)")]
    public int birdSegmentMinPaints = 3;
    public int birdSegmentMaxPaints = 4;

    // ─────────────────────────────────────────
    // ТУМАН (клетки поля, где шарики серые и недоступны)
    // ─────────────────────────────────────────
    [Header("Fog")]
    [Tooltip("Первый уровень с туманом (на нём же — обучение). Птички к этому моменту и все бусты уже знакомы.")]
    public int fogMinLevel = 22;
    [Tooltip("Зерно расписания уровней с туманом (пачки по 1–2 уровня с/без)")]
    public int fogScheduleSeed = 2203;
    [Tooltip("Сколько игл добавить к порогам звёзд на уровнях с туманом: решатель видит скрытые цвета, игрок — нет")]
    public int fogExtraNeedles = 1;

    /// <summary>
    /// Есть ли туман на уровне. С fogMinLevel — пачками по 1–2 уровня (первая пачка — 2: обучение + закрепление),
    /// детерминированно по зерну. На уровнях с птичками тумана нет (механики пока не совмещаем).
    /// </summary>
    public bool HasFog(int level)
    {
        if (level < fogMinLevel || HasBirds(level)) return false;
        if (level == fogMinLevel) return true;
        var rng = new System.Random(fogScheduleSeed);
        int l = fogMinLevel;
        bool withFog = true, first = true;
        while (true)
        {
            int run = rng.Next(1, 3);
            if (first) { run = 2; first = false; }
            if (level < l + run) return withFog;
            l += run;
            withFog = !withFog;
        }
    }

    /// <summary>
    /// Форма тумана на уровне: первый уровень с туманом — всегда «сверху» (понятнее для обучения),
    /// дальше формы чередуются по порядку уровней с туманом: сверху → по бокам → углами.
    /// </summary>
    public FogShape GetFogShape(int level)
    {
        if (!HasFog(level)) return FogShape.None;
        int idx = 0;
        for (int l = fogMinLevel; l < level; l++) if (HasFog(l)) idx++;
        return idx switch { 0 => FogShape.Top, _ => (FogShape)(1 + (idx - 1) % 3) };
    }

    /// <summary>Сила тумана 1..3 (площадь растёт с уровнем): до 30-го — 1, до 45-го — 2, дальше — 3.</summary>
    public int GetFogAmount(int level)
    {
        if (!HasFog(level)) return 0;
        if (level < 30) return 1;
        if (level < 45) return 2;
        return 3;
    }

    // ─────────────────────────────────────────
    // ОЧЕРЕДЬ ИНСТРУМЕНТОВ
    // ─────────────────────────────────────────
    [Header("Tool Queue")]
    [Tooltip("Сколько красок в одном сегменте очереди (между соседними иглами) — случайное число в этом диапазоне (палитра из 5 цветов).")]
    public int segmentMinPaints = 2;
    public int segmentMaxPaints = 4;
    [Tooltip("То же для уровней с палитрой из 4 цветов (ранние уровни): при меньшем числе цветов нужный приходит быстрее, " +
             "поэтому красок между иглами меньше — иначе уровень решается в лоб.")]
    public int segmentMinPaintsSmallPalette = 2;
    public int segmentMaxPaintsSmallPalette = 3;

    /// <summary>Диапазон красок между иглами для уровня (зависит от размера палитры).</summary>
    public (int min, int max) GetSegmentPaintRange(int level) =>
        GetPaletteSize(level) <= 4 ? (segmentMinPaintsSmallPalette, segmentMaxPaintsSmallPalette)
                                   : (segmentMinPaints, segmentMaxPaints);

    [Tooltip("Целевая краска стоит прямо перед иглой; с этой вероятностью — на одну позицию раньше")]
    [Range(0f, 1f)] public float targetPaintEarlyChance = 0.3f;

    [Tooltip("Минимальный оптимум (игл на 3 звезды): уровни проще пакетная генерация пересобирает, при повторной лёгкости — поднимая цели")]
    public int minOptimalNeedles = 3;

    // ─────────────────────────────────────────
    // ХРАНЕНИЕ УРОВНЕЙ
    // ─────────────────────────────────────────
    [Header("Level Storage")]
    [Tooltip("Способ хранения данных уровней")]
    public LevelStorageMode levelStorageMode = LevelStorageMode.ScriptableObjects;

    [Tooltip("Папка в Resources для LevelData assets")]
    public string levelDataResourcesFolder = "Levels";

    [Tooltip("Папка в StreamingAssets для JSON файлов")]
    public string levelDataStreamingAssetsFolder = "Levels";

    // ─────────────────────────────────────────
    // ЗВЁЗДЫ (экран победы)
    // ─────────────────────────────────────────
    [Header("Stars — по иглам сверх оптимума решателя (уровни с optimalNeedleCount > 0)")]
    [Tooltip("3 звезды, если потрачено игл не больше чем оптимум + это число")]
    public int threeStarsExtraNeedles = 0;

    [Tooltip("2 звезды, если потрачено игл не больше чем оптимум + это число")]
    public int twoStarsExtraNeedles = 1;

    [Tooltip("Сколько игл сверх оптимума всего в очереди уровня. Иглы после порога 2 звёзд дают 1 звезду, " +
             "дальше очередь заканчивается (генератор обрезает её на оптимум + это число)")]
    public int queueExtraNeedles = 3;

    [Header("Stars — по доле очереди (старые уровни без optimalNeedleCount)")]
    [Tooltip("Доля оставшейся очереди для 3 звёзд (0.5 = осталось >50%)")]
    [Range(0f, 1f)]
    public float threeStarsQueueFraction = 0.5f;

    [Tooltip("Доля оставшейся очереди для 2 звёзд")]
    [Range(0f, 1f)]
    public float twoStarsQueueFraction = 0.2f;

    // ─────────────────────────────────────────
    // АНИМАЦИИ
    // ─────────────────────────────────────────
    [Header("Animations")]
    public float fallDuration        = 0.35f;
    public float paintFlashDuration  = 0.25f;
    public float explosionDuration   = 0.30f;
    public float boostExplosionDelay = 0.15f;
    [Tooltip("Масштаб в момент «хлопка» перед взрывом")]
    public float explosionBurstScale    = 1.35f;
    [Tooltip("Длительность фазы увеличения перед взрывом (сек)")]
    public float explosionBurstDuration = 0.08f;
    [Tooltip("Длительность полёта звёздочки к иконке цели (сек)")]
    public float starFlyDuration        = 0.45f;

    [Tooltip("Задержка между волнами перекраски (сек на шаг BFS)")]
    public float paintWaveStepDelay  = 0.06f;
    [Tooltip("Пиковый масштаб шарика при перекраске (1.0 = без увеличения)")]
    public float paintScalePeak      = 1.25f;
    [Tooltip("Длительность анимации масштаба при перекраске")]
    public float paintScaleDuration  = 0.14f;

    [Tooltip("Скорость движения шариков в режиме FlowThrough (мировых юнит/сек)")]
    public float flowThroughSpeed    = 6f;

    [Tooltip("Пиковый масштаб шарика при полёте мимо блока (1.0 = без эффекта, 1.2 = +20%)")]
    [Range(1f, 2f)]
    public float flowThroughScalePeak = 1.2f;

    // ─────────────────────────────────────────
    // СЧЁТ
    // ─────────────────────────────────────────
    [Header("Scoring")]
    public int pointsPerBall = 10;

    // ─────────────────────────────────────────
    // АДАПТИВНАЯ РАСКЛАДКА
    // ─────────────────────────────────────────
    public void CalcGridLayout(float screenWidthPx,
                               out int outColumns,
                               out float outBallSizePx)
    {
        float sizeForTarget = screenWidthPx / targetColumns;
        sizeForTarget = Mathf.Clamp(sizeForTarget, minBallSizePx, maxBallSizePx);

        int cols = Mathf.FloorToInt(screenWidthPx / sizeForTarget);
        cols = Mathf.Max(cols, 1);

        outColumns    = cols;
        outBallSizePx = Mathf.Clamp(screenWidthPx / cols, minBallSizePx, maxBallSizePx);
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// ENUMS
// ─────────────────────────────────────────────────────────────────────────────

public enum GameMode
{
    PaintBalls, // Шарики в стакане
    Balloons,   // Воздушные шары
}

public enum GravityDirection
{
    Down, // Шары падают вниз, новые спавнятся сверху
    Up,   // Шары летят вверх, новые спавнятся снизу
}

/// <summary>Форма тумана на поле.</summary>
public enum FogShape
{
    None,
    Top,      // верхние строки с неровным краем — «потолок», который нужно расчищать
    Sides,    // столбцы по краям, местами с выступами внутрь
    Corners,  // верхние углы
}

public enum CellType
{
    Ball,
    Indestructible,
    Boost,
    Empty,
    Bird,   // птичка: не красится, не лопается, поднимается вместе с гравитацией, улетает с верхней строки
}

public enum IndestructibleFillMode
{
    /// <summary>Столбец делится на независимые секции — шары не пересекают блок.</summary>
    SplitColumn,
    /// <summary>Пустоты остаются дырками.</summary>
    LeaveGaps,
    /// <summary>Шарики снизу блока поднимаются сквозь него на пустые места выше.</summary>
    FlowThrough,
}

public enum BoostType
{
    None,
    Bomb,           // красит 3×3 вокруг центра + по одной клетке через край по 4 осям
    PaintRow,       // красит весь горизонтальный ряд
    PaintColumn,    // красит весь столбец
    PaintSameColor, // красит все шарики того же цвета что был на бусте
    PaintDiagonal,  // красит обе диагонали через буст до краёв поля (слабый: диагональ не связна)
    PaintCross,     // красит всю строку и весь столбец через буст (сильный)
}

public enum BoostActivationMode
{
    DirectClick,  // буст срабатывает только при клике краской прямо по нему
    GroupRepaint, // буст срабатывает при перекраске любого шара из той же группы
}

/// <summary>Правило: какой буст выдаётся при уничтожении группы данного размера.</summary>
[System.Serializable]
public struct BoostSpawnRule
{
    public BoostType boostType;
    [Tooltip("С какого уровня становится доступен этот буст (включительно)")]
    public int minLevel;
    [Tooltip("Минимальный размер уничтоженной группы (включительно)")]
    public int minGroupSize;
    [Tooltip("Максимальный размер группы (включительно). 0 = без верхней границы")]
    public int maxGroupSize;
}

public enum LevelStorageMode
{
    ScriptableObjects, // LevelData.asset в Resources/Levels/
    JsonFiles,         // level_001.json в StreamingAssets/Levels/
    SingleJsonArray,   // Один levels.json с массивом всех уровней
}
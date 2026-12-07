// ┌─────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Data/BallCell.cs                       │
// │ Это чистая модель данных — НЕ добавляется на объект сцены.  │
// │ Используется GridManager как BallCell[col, row].            │
// └─────────────────────────────────────────────────────────────┘

using UnityEngine;

/// <summary>
/// Модель данных одной ячейки игровой сетки.
/// Не MonoBehaviour — чистые данные без зависимости от Unity Object.
/// GridManager хранит двумерный массив BallCell[col, row].
/// </summary>
[System.Serializable]
public class BallCell
{
    // ─────────────────────────────────────────
    // ДАННЫЕ
    // ─────────────────────────────────────────

    /// <summary>Тип содержимого ячейки.</summary>
    public CellType cellType;

    /// <summary>
    /// Индекс цвета (0–4). Актуален только когда cellType == Ball.
    /// </summary>
    public int colorIndex;

    /// <summary>
    /// Тип буста. Актуален только когда cellType == Boost.
    /// </summary>
    public BoostType boostType;

    /// <summary>
    /// Помечен ли шарик как «целевой» (отображается звёздочка ★).
    /// </summary>
    public bool isTarget;

    /// <summary>
    /// Ссылка на визуальный объект этой ячейки (BallView на сцене).
    /// </summary>
    [System.NonSerialized]
    public BallView view;

    /// <summary>
    /// Буст только что появился после иглы. Пока идёт всплытие после этой иглы, птичка может
    /// пройти сквозь такой буст (поменяться с ним местами). Сбрасывается после гравитации.
    /// Через старые бусты птичка не проходит.
    /// </summary>
    [System.NonSerialized]
    public bool freshBoost;

    // ─────────────────────────────────────────
    // КОНСТРУКТОРЫ / ФАБРИКА
    // ─────────────────────────────────────────

    public BallCell() { }

    public BallCell(CellType type, int colorIndex = 0, BoostType boost = BoostType.None)
    {
        this.cellType   = type;
        this.colorIndex = colorIndex;
        this.boostType  = boost;
    }

    public static BallCell Ball(int colorIndex) =>
        new BallCell(CellType.Ball, colorIndex);

    public static BallCell Indestructible() =>
        new BallCell(CellType.Indestructible);

    public static BallCell Boost(BoostType boost) =>
        new BallCell(CellType.Boost, 0, boost);

    public static BallCell Empty() =>
        new BallCell(CellType.Empty);

    public static BallCell Bird() =>
        new BallCell(CellType.Bird, -1);

    // ─────────────────────────────────────────
    // СВОЙСТВА-ХЕЛПЕРЫ
    // ─────────────────────────────────────────

    public bool IsBall           => cellType == CellType.Ball;
    public bool IsIndestructible => cellType == CellType.Indestructible;
    public bool IsBoost          => cellType == CellType.Boost;
    public bool IsEmpty          => cellType == CellType.Empty;
    /// <summary>Птичка: двигается с гравитацией как шарик, но не красится, не лопается и не входит в группы.</summary>
    public bool IsBird           => cellType == CellType.Bird;

    /// <summary>Участвует ли в flood-fill (обычные шарики и бусты).</summary>
    public bool IsFloodFillable => cellType == CellType.Ball || cellType == CellType.Boost;

    /// <summary>Может ли быть уничтожена иголкой.</summary>
    public bool IsDestructible => cellType == CellType.Ball || cellType == CellType.Boost;

    public bool SameColor(BallCell other) =>
        other != null && (other.IsBall || other.IsBoost) && other.colorIndex == colorIndex;

    // ─────────────────────────────────────────
    // СОЗДАНИЕ ИЗ КОДА УРОВНЯ
    // ─────────────────────────────────────────

    /// <summary>Создать BallCell из кода ячейки LevelData (0–4, 10, 20+, -1).</summary>
    public static BallCell FromCode(int code)
    {
        CellType type = GameConfig.GetCellType(code);
        switch (type)
        {
            case CellType.Ball:           return Ball(code);
            case CellType.Indestructible: return Indestructible();
            case CellType.Bird:           return Bird();
            case CellType.Boost:
                // Новый формат (200–259): последняя цифра = colorIndex
                int colorIdx = code >= 200 ? code % 10 : 0;
                return new BallCell(CellType.Boost, colorIdx, CodeToBoostType(code));
            default:                      return Empty();
        }
    }

    private static BoostType CodeToBoostType(int code)
    {
        // Новый формат (базовый_код + colorIndex)
        if (code >= GameConfig.CELL_BOOST_BOMB_BASE           && code < GameConfig.CELL_BOOST_BOMB_BASE           + 10) return BoostType.Bomb;
        if (code >= GameConfig.CELL_BOOST_PAINTROW_BASE       && code < GameConfig.CELL_BOOST_PAINTROW_BASE       + 10) return BoostType.PaintRow;
        if (code >= GameConfig.CELL_BOOST_PAINTCOLUMN_BASE    && code < GameConfig.CELL_BOOST_PAINTCOLUMN_BASE    + 10) return BoostType.PaintColumn;
        if (code >= GameConfig.CELL_BOOST_PAINTSAMECOLOR_BASE && code < GameConfig.CELL_BOOST_PAINTSAMECOLOR_BASE + 10) return BoostType.PaintSameColor;
        if (code >= GameConfig.CELL_BOOST_PAINTDIAGONAL_BASE  && code < GameConfig.CELL_BOOST_PAINTDIAGONAL_BASE  + 10) return BoostType.PaintDiagonal;
        if (code >= GameConfig.CELL_BOOST_PAINTCROSS_BASE     && code < GameConfig.CELL_BOOST_PAINTCROSS_BASE     + 10) return BoostType.PaintCross;
        // Старый формат (совместимость)
        if (code == GameConfig.CELL_BOOST_BOMB)           return BoostType.Bomb;
        if (code == GameConfig.CELL_BOOST_PAINTROW)       return BoostType.PaintRow;
        if (code == GameConfig.CELL_BOOST_PAINTCOLUMN)    return BoostType.PaintColumn;
        if (code == GameConfig.CELL_BOOST_PAINTSAMECOLOR) return BoostType.PaintSameColor;
        return BoostType.None;
    }

    public override string ToString() =>
        $"[{cellType} c={colorIndex} target={isTarget}]";
}

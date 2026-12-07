// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/GoalPanel.cs                               │
// │                                                                      │
// │ ДОБАВИТЬ НА: GameObject «GoalPanel» внутри Canvas                   │
// │                                                                      │
// │ КАК СОБРАТЬ В UNITY:                                                 │
// │  1. Внутри Canvas создай пустой GameObject → «GoalPanel»            │
// │  2. Добавь компонент GoalPanel.cs                                    │
// │  3. Внутри GoalPanel создай пустой GameObject → «GoalContainer»     │
// │     Это будет горизонтальный ряд иконок целей.                      │
// │     Добавь на него Horizontal Layout Group                           │
// │     (Component → Layout → Horizontal Layout Group)                  │
// │     Настрой: Child Alignment = Middle Center,                        │
// │              Control Child Size = true,                              │
// │              Spacing = 20                                            │
// │  4. Перетащи GoalContainer в поле _goalContainer                    │
// │  5. Создай GoalIconPrefab (см. GoalIconView.cs ниже)                │
// │     Перетащи в поле _goalIconPrefab                                  │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

public class GoalPanel : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform  _goalContainer;
    [SerializeField] private GameObject _goalIconPrefab;

    [Tooltip("Текст с номером уровня (например «Level 1»), справа вверху — зеркально подписи «Goal»")]
    [SerializeField] private TextMeshProUGUI _levelNumberText;

    [Tooltip("Минимальный отступ от правого края экрана до последней цели (px). " +
             "Если цели не помещаются — расстояние между ними автоматически уменьшается.")]
    [SerializeField] private float _rightMargin = 30f;

    // colorIndex → иконка
    private Dictionary<int, GoalIconView> _icons = new Dictionary<int, GoalIconView>();

    private HorizontalLayoutGroup _layout;
    private float                 _baseSpacing;

    /// <summary>Подпись «Level N» — по ней кнопка звука встаёт вплотную левее текста.</summary>
    public static TextMeshProUGUI LevelLabel { get; private set; }

    private void Awake()
    {
        if (_levelNumberText != null) LevelLabel = _levelNumberText;
        _layout = _goalContainer != null ? _goalContainer.GetComponent<HorizontalLayoutGroup>() : null;
        if (_layout != null) _baseSpacing = _layout.spacing;
    }

    /// <summary>
    /// Инициализировать панель целей.
    /// Вызывается GameManager при загрузке уровня.
    /// </summary>
    public void Init(List<GoalEntry> goals, GameConfig config)
    {
        // Удаляем старые иконки. Destroy срабатывает только в конце кадра, поэтому сначала
        // выключаем их — иначе раскладка ниже посчитала бы их вместе с новыми.
        foreach (Transform child in _goalContainer)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        _icons.Clear();

        foreach (var goal in goals)
        {
            if (_goalIconPrefab == null) break;

            var go   = Instantiate(_goalIconPrefab, _goalContainer);
            var view = go.GetComponent<GoalIconView>();
            if (view == null) continue;

            view.Init(goal.colorIndex, goal.count, config);
            _icons[goal.colorIndex] = view;
        }

        FitIconsToScreen();
    }

    /// <summary>
    /// Если последняя цель вылезает за правый край экрана — равномерно сжимает
    /// расстояние между целями ровно настолько, чтобы всё поместилось.
    /// </summary>
    private void FitIconsToScreen()
    {
        if (_layout == null || _icons.Count < 2) return;
        var canvas = GetComponentInParent<Canvas>();
        if (canvas == null) return;

        var canvasRt    = (RectTransform)canvas.rootCanvas.transform;
        var containerRt = (RectTransform)_goalContainer;

        _layout.spacing = _baseSpacing;
        LayoutRebuilder.ForceRebuildLayoutImmediate(containerRt);

        float overflow = RightmostEdge(canvasRt) - (canvasRt.rect.xMax - _rightMargin);
        if (overflow <= 0f) return;

        _layout.spacing = _baseSpacing - overflow / (_icons.Count - 1);
        LayoutRebuilder.ForceRebuildLayoutImmediate(containerRt);
    }

    /// <summary>Самая правая видимая точка всех целей (картинки и реально отрисованный текст) в координатах канваса.</summary>
    private float RightmostEdge(RectTransform canvasRt)
    {
        float maxX    = float.MinValue;
        var   corners = new Vector3[4];

        foreach (var view in _icons.Values)
        {
            foreach (var img in view.GetComponentsInChildren<Image>())
            {
                img.rectTransform.GetWorldCorners(corners);
                maxX = Mathf.Max(maxX, canvasRt.InverseTransformPoint(corners[2]).x);
            }
            foreach (var tmp in view.GetComponentsInChildren<TextMeshProUGUI>())
            {
                tmp.ForceMeshUpdate();
                if (tmp.textInfo.characterCount == 0) continue;
                Vector3 world = tmp.rectTransform.TransformPoint(new Vector3(tmp.textBounds.max.x, 0f, 0f));
                maxX = Mathf.Max(maxX, canvasRt.InverseTransformPoint(world).x);
            }
        }
        return maxX;
    }

    /// <summary>Показать номер текущего уровня (например «Level 1»). Вызывается GameManager при загрузке уровня.</summary>
    public void SetLevelNumber(int levelNumber)
    {
        if (_levelNumberText != null)
            _levelNumberText.text = $"Level {levelNumber}";
    }

    /// <summary>
    /// Обновить счётчик цели после уничтожения шаров.
    /// Вызывается GameManager из OnGroupDestroyed.
    /// </summary>
    public void UpdateGoal(int colorIndex, int remaining)
    {
        if (_icons.TryGetValue(colorIndex, out var view))
            view.SetRemaining(remaining);
    }

    /// <summary>«Подскок» иконки цели (например, когда засчитана птичка).</summary>
    public void PunchGoal(int colorIndex)
    {
        if (_icons.TryGetValue(colorIndex, out var view))
            view.Punch();
    }

    /// <summary>
    /// Мировая позиция иконки цели нужного цвета.
    /// Используется для анимации полёта звёздочки.
    /// </summary>
    public Vector3 GetGoalWorldPos(int colorIndex)
    {
        if (_icons.TryGetValue(colorIndex, out var view))
            return view.GetWorldCenter();
        return Vector3.zero;
    }
}

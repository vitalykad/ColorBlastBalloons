// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/Managers/ToolQueueManager.cs                    │
// │                                                                      │
// │ ДОБАВИТЬ НА: пустой GameObject «ToolQueueManager» на сцене          │
// │                                                                      │
// │ НАСТРОЙКА В ИНСПЕКТОРЕ:                                              │
// │   Queue Container   — Transform панели снизу экрана (родитель       │
// │                        для иконок инструментов). Создай пустой      │
// │                        GameObject «ToolQueuePanel» на сцене,        │
// │                        перетащи сюда.                                │
// │   Paint Prefab      — префаб иконки банки краски                    │
// │                        (Assets/Prefabs/UI/PaintToolPrefab.prefab)   │
// │   Needle Prefab     — префаб иконки иголки                          │
// │                        (Assets/Prefabs/UI/NeedleToolPrefab.prefab)  │
// │   Active Scale      — масштаб активного инструмента (например 1.4)  │
// │   Active Highlight  — цвет подсветки активного (например жёлтый)    │
// │                                                                      │
// │ КАК СОБРАТЬ PaintToolPrefab:                                         │
// │   PaintToolPrefab [GameObject + ToolIconView.cs]                     │
// │     └─ IconSprite [SpriteRenderer] ← перетащи в _iconRenderer       │
// │   Спрайты банок по цветам назначь в массив _paintSprites [0..4]     │
// │                                                                      │
// │ КАК СОБРАТЬ NeedleToolPrefab:                                        │
// │   NeedleToolPrefab [GameObject + ToolIconView.cs]                    │
// │     └─ IconSprite [SpriteRenderer] ← перетащи в _iconRenderer       │
// │   Спрайт иголки назначь в _needleSprite                             │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using TMPro;

public class ToolQueueManager : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("References")]
    [Tooltip("Родительский Transform для иконок очереди")]
    [SerializeField] private Transform  _queueContainer;
    [SerializeField] private GameObject _paintPrefab;
    [SerializeField] private GameObject _needlePrefab;
    [Tooltip("TMP-текст для отображения количества оставшихся инструментов (необязательно)")]
    [SerializeField] private TMP_Text   _remainingCountLabel;

    [Header("Tool Sizes")]
    [Tooltip("Размер первого (активного) инструмента")]
    [SerializeField] private float _activeScale     = 1.4f;
    [Tooltip("Размер остальных инструментов в очереди")]
    [SerializeField] private float _normalScale     = 1f;

    [Header("Active Tool Visual")]
    [Tooltip("Цвет подсветки активного инструмента")]
    [SerializeField] private Color _activeHighlight = new Color(1f, 0.9f, 0.2f);

    [Header("Layout")]
    [Tooltip("Расстояние от первого инструмента до второго")]
    [SerializeField] private float _activeToNextSpacing = 1.3f;
    [Tooltip("Расстояние между остальными инструментами")]
    [SerializeField] private float _normalSpacing       = 1.1f;
    [Tooltip("Сколько инструментов показывать в очереди одновременно")]
    [SerializeField] private int   _visibleCount = 7;

    [Header("Consume Animation")]
    [Tooltip("Длительность затухания использованного инструмента")]
    [SerializeField] private float _fadeDuration  = 0.15f;
    [Tooltip("Длительность сдвига очереди и роста нового первого инструмента")]
    [SerializeField] private float _shiftDuration = 0.2f;

    // ─────────────────────────────────────────
    // СОБЫТИЯ
    // ─────────────────────────────────────────

    /// <summary>Очередь закончилась — GameManager проверит условие поражения.</summary>
    public event System.Action OnQueueEmpty;

    /// <summary>Активный инструмент изменился.</summary>
    public event System.Action<ToolEntry> OnActiveToolChanged;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────

    private List<ToolEntry>     _queue        = new List<ToolEntry>();
    private List<ToolIconView>  _iconViews    = new List<ToolIconView>();
    private int                 _totalInQueue = 0; // исходная длина (для подсчёта звёзд)

    public ToolEntry ActiveTool  => _queue.Count > 0 ? _queue[0] : null;
    public int       Remaining   => _queue.Count;
    public int       TotalInQueue => _totalInQueue;
    public bool      IsEmpty     => _queue.Count == 0;

    /// <summary>Контейнер иконок очереди — для подсветки в обучении.</summary>
    public Transform QueueContainer => _queueContainer;
    /// <summary>Счётчик оставшихся инструментов (на стрелке слева от очереди).</summary>
    public TMP_Text RemainingCountLabel => _remainingCountLabel;
    /// <summary>Иконка активного (первого) инструмента — для подсветки в обучении.</summary>
    public Transform ActiveIcon => _iconViews.Count > 0 && _iconViews[0] != null ? _iconViews[0].transform : null;

    // ─────────────────────────────────────────
    // ИНИЦИАЛИЗАЦИЯ
    // ─────────────────────────────────────────

    /// <summary>
    /// Загрузить очередь из данных уровня и построить визуал.
    /// Вызывается GameManager при загрузке уровня.
    /// </summary>
    public void Init(LevelData levelData)
    {
        if (levelData.toolQueue == null || levelData.toolQueue.Count == 0)
        {
            Debug.LogError("[ToolQueueManager] toolQueue пустой или null! " +
                           "Регенерируй уровень через PaintBalls → Level Generator.");
            _queue = new List<ToolEntry>();
        }
        else
        {
            _queue = new List<ToolEntry>(levelData.toolQueue);
        }

        _totalInQueue = _queue.Count;

        RebuildVisual();
        NotifyActiveChanged();
    }

    // ─────────────────────────────────────────
    // ПОТРЕБЛЕНИЕ ИНСТРУМЕНТА
    // ─────────────────────────────────────────

    /// <summary>
    /// Потребить активный инструмент (вызывается после успешного применения).
    /// Сдвигает очередь, обновляет визуал.
    /// </summary>
    public void ConsumeActive()
    {
        if (_queue.Count == 0) return;

        _queue.RemoveAt(0);

        // Анимируем уход первой иконки и сдвиг остальных
        StartCoroutine(ConsumeAnimationRoutine());
    }

    private IEnumerator ConsumeAnimationRoutine()
    {
        // Отделяем уходящую иконку — она затухает параллельно
        if (_iconViews.Count > 0)
        {
            var leaving = _iconViews[0];
            _iconViews.RemoveAt(0);
            leaving.FadeOut(_fadeDuration, () => Destroy(leaving.gameObject));
        }

        // Сдвиг оставшихся + плавный рост нового первого — всё одновременно
        yield return ShiftAndPromoteRoutine();

        // Добавляем новую иконку в конец если в очереди ещё что-то есть
        int newIndex = _visibleCount - 1;
        if (newIndex < _queue.Count)
            SpawnIconAt(newIndex, append: true);

        UpdateActiveHighlight();
        UpdateRemainingLabel();
        NotifyActiveChanged();

        if (_queue.Count == 0)
            OnQueueEmpty?.Invoke();
    }

    private IEnumerator ShiftAndPromoteRoutine()
    {
        float t = 0f;

        var startPos   = new List<Vector3>();
        var targetPos  = new List<Vector3>();
        var startScale = new List<float>();
        var targetScale = new List<float>();

        for (int i = 0; i < _iconViews.Count; i++)
        {
            startPos.Add(_iconViews[i].transform.localPosition);
            targetPos.Add(IconLocalPos(i));
            startScale.Add(_iconViews[i].transform.localScale.x);
            targetScale.Add(i == 0 ? _activeScale : _normalScale);
        }

        while (t < _shiftDuration)
        {
            t += Time.deltaTime;
            float p = EaseOutQuad(Mathf.Clamp01(t / _shiftDuration));
            for (int i = 0; i < _iconViews.Count; i++)
            {
                _iconViews[i].transform.localPosition = Vector3.Lerp(startPos[i], targetPos[i], p);
                _iconViews[i].transform.localScale    = Vector3.one * Mathf.Lerp(startScale[i], targetScale[i], p);
            }
            yield return null;
        }

        for (int i = 0; i < _iconViews.Count; i++)
        {
            _iconViews[i].transform.localPosition = targetPos[i];
            _iconViews[i].transform.localScale    = Vector3.one * targetScale[i];
        }
    }

    // ─────────────────────────────────────────
    // ПОСТРОЕНИЕ ВИЗУАЛА
    // ─────────────────────────────────────────

    private void RebuildVisual()
    {
        // Уничтожаем старые иконки
        foreach (var v in _iconViews)
            if (v != null) Destroy(v.gameObject);
        _iconViews.Clear();

        // Спавним первые _visibleCount инструментов
        int count = Mathf.Min(_visibleCount, _queue.Count);
        for (int i = 0; i < count; i++)
            SpawnIconAt(i, append: false);

        UpdateActiveHighlight();
        UpdateRemainingLabel();
    }

    private void SpawnIconAt(int queueIndex, bool append)
    {
        if (queueIndex >= _queue.Count) return;

        var entry  = _queue[queueIndex];
        var prefab = entry.toolType == ToolType.Needle ? _needlePrefab : _paintPrefab;

        if (prefab == null)
        {
            Debug.LogWarning($"[ToolQueueManager] Префаб не назначен для {entry.toolType}");
            return;
        }

        var go   = Instantiate(prefab, _queueContainer);
        var view = go.GetComponent<ToolIconView>();
        if (view == null)
        {
            Debug.LogError("[ToolQueueManager] На префабе нет компонента ToolIconView!");
            Destroy(go);
            return;
        }

        view.Init(entry);
        go.transform.localPosition = IconLocalPos(queueIndex);
        go.transform.localScale    = Vector3.one * _normalScale;

        if (append)
            _iconViews.Add(view);
        else
            _iconViews.Add(view); // при RebuildVisual порядок и так правильный
    }

    private void UpdateActiveHighlight()
    {
        for (int i = 0; i < _iconViews.Count; i++)
        {
            bool isActive = (i == 0);
            _iconViews[i].SetActive(isActive, _activeScale, _normalScale, _activeHighlight);
        }
    }

    private void NotifyActiveChanged()
    {
        OnActiveToolChanged?.Invoke(ActiveTool);
    }

    // ─────────────────────────────────────────
    // ПОЗИЦИЯ ИКОНКИ
    // ─────────────────────────────────────────

    /// <summary>Локальная позиция i-й иконки в очереди.</summary>
    private Vector3 IconLocalPos(int index)
    {
        // Очередь горизонтальная, слева направо
        float x = index == 0 ? 0f
                : _activeToNextSpacing + (index - 1) * _normalSpacing;
        return new Vector3(x, 0f, 0f);
    }

    private void UpdateRemainingLabel()
    {
        if (_remainingCountLabel == null) return;
        _remainingCountLabel.text = _queue.Count.ToString();
    }

    // ─────────────────────────────────────────
    // УТИЛИТЫ
    // ─────────────────────────────────────────

    private static float EaseOutQuad(float t) => 1f - (1f - t) * (1f - t);
}
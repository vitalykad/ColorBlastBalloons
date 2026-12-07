// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/ToolIconView.cs                            │
// │                                                                      │
// │ ДОБАВИТЬ НА: PaintToolPrefab и NeedleToolPrefab                     │
// │                                                                      │
// │ КАК СОБРАТЬ PaintToolPrefab:                                         │
// │  1. Создай пустой GameObject → «PaintToolPrefab»                    │
// │  2. Добавь ToolIconView.cs                                           │
// │  3. Дочерний объект «IconSprite» → SpriteRenderer                   │
// │     Перетащи в поле _iconRenderer                                    │
// │  4. В массив _paintSprites [0..4] назначь спрайты банок по цветам   │
// │     (0=Red, 1=Blue, 2=Green, 3=Yellow, 4=Purple)                    │
// │  5. Сохрани в Assets/Prefabs/UI/PaintToolPrefab.prefab              │
// │                                                                      │
// │ КАК СОБРАТЬ NeedleToolPrefab:                                        │
// │  1. Создай пустой GameObject → «NeedleToolPrefab»                   │
// │  2. Добавь ToolIconView.cs                                           │
// │  3. Дочерний объект «IconSprite» → SpriteRenderer                   │
// │     Перетащи в поле _iconRenderer                                    │
// │  4. В поле _needleSprite назначь спрайт иголки                      │
// │  5. Сохрани в Assets/Prefabs/UI/NeedleToolPrefab.prefab             │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections;

public class ToolIconView : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("Renderer")]
    [SerializeField] private SpriteRenderer _iconRenderer;

    [Header("Paint Sprites (0=Red,1=Blue,2=Green,3=Yellow,4=Purple)")]
    [SerializeField] private Sprite[] _paintSprites = new Sprite[5];

    [Header("Needle Sprite")]
    [SerializeField] private Sprite _needleSprite;

    [Header("Highlight")]
    [Tooltip("Дополнительный SpriteRenderer для подсветки (кольцо/свечение). Можно не назначать.")]
    [SerializeField] private SpriteRenderer _highlightRenderer;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private ToolEntry _entry;

    // ─────────────────────────────────────────
    // ИНИЦИАЛИЗАЦИЯ
    // ─────────────────────────────────────────

    public void Init(ToolEntry entry)
    {
        _entry = entry;
        Refresh();
    }

    private void Refresh()
    {
        if (_entry == null || _iconRenderer == null) return;

        switch (_entry.toolType)
        {
            case ToolType.Paint:
                _iconRenderer.sprite = GetPaintSprite(_entry.colorIndex);
                _iconRenderer.color  = Color.white;
                break;

            case ToolType.Needle:
                _iconRenderer.sprite = _needleSprite;
                _iconRenderer.color  = Color.white;
                break;

            case ToolType.Boost:
                // Пока нет отдельного спрайта — используем иголку как заглушку
                _iconRenderer.sprite = _needleSprite;
                _iconRenderer.color  = Color.yellow;
                break;
        }

        // Подсветку скрываем по умолчанию
        if (_highlightRenderer != null)
            _highlightRenderer.gameObject.SetActive(false);
    }

    // ─────────────────────────────────────────
    // АКТИВНЫЙ / НЕАКТИВНЫЙ
    // ─────────────────────────────────────────

    /// <summary>
    /// Установить визуальное состояние — активный (первый) или обычный.
    /// Вызывается ToolQueueManager после каждого сдвига очереди.
    /// </summary>
    public void SetActive(bool isActive, float activeScale, float normalScale, Color highlightColor)
    {
        // Масштаб
        transform.localScale = Vector3.one * (isActive ? activeScale : normalScale);

        // Подсветка
        if (_highlightRenderer != null)
        {
            _highlightRenderer.gameObject.SetActive(isActive);
            if (isActive) _highlightRenderer.color = highlightColor;
        }

        // Яркость иконки (активный — ярче, остальные — чуть приглушены)
        if (_iconRenderer != null)
            _iconRenderer.color = isActive ? Color.white : new Color(0.75f, 0.75f, 0.75f);
    }

    // ─────────────────────────────────────────
    // АНИМАЦИИ
    // ─────────────────────────────────────────

    public void FadeOut(float duration, System.Action onComplete)
    {
        StartCoroutine(FadeOutRoutine(duration, onComplete));
    }

    private IEnumerator FadeOutRoutine(float duration, System.Action onComplete)
    {
        float t = 0f;
        Color iconStart      = _iconRenderer != null ? _iconRenderer.color : Color.white;
        Color highlightStart = _highlightRenderer != null ? _highlightRenderer.color : Color.white;

        while (t < duration)
        {
            t += Time.deltaTime;
            float alpha = Mathf.Lerp(1f, 0f, t / duration);
            if (_iconRenderer      != null) _iconRenderer.color      = new Color(iconStart.r,      iconStart.g,      iconStart.b,      alpha);
            if (_highlightRenderer != null) _highlightRenderer.color = new Color(highlightStart.r, highlightStart.g, highlightStart.b, alpha);
            yield return null;
        }

        onComplete?.Invoke();
    }

    // ─────────────────────────────────────────
    // ГЕТТЕРЫ
    // ─────────────────────────────────────────

    public ToolEntry Entry    => _entry;
    public ToolType  ToolType => _entry?.toolType ?? ToolType.Paint;
    public int       ColorIndex => _entry?.colorIndex ?? 0;

    // ─────────────────────────────────────────
    // УТИЛИТЫ
    // ─────────────────────────────────────────

    private Sprite GetPaintSprite(int colorIndex)
    {
        if (_paintSprites == null || colorIndex < 0 || colorIndex >= _paintSprites.Length)
        {
            Debug.LogWarning($"[ToolIconView] Спрайт краски для цвета {colorIndex} не назначен!");
            return null;
        }
        return _paintSprites[colorIndex];
    }
}

// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/PanelBackground.cs                         │
// │                                                                      │
// │ ДОБАВИТЬ НА: GameObject «GoalPanelBG» и «ToolQueuePanelBG»          │
// │                                                                      │
// │ КАК СОБРАТЬ ПАНЕЛИ В UNITY:                                          │
// │                                                                      │
// │ Панель целей (верх экрана):                                          │
// │   Canvas                                                             │
// │     └─ GoalPanelBG  [Image + PanelBackground.cs]                    │
// │           Anchor: top-stretch (растянуть по верху)                  │
// │           Height: ~120px                                             │
// │           └─ GoalPanel [GoalPanel.cs] ← цели уровня внутри         │
// │                                                                      │
// │ Панель инструментов (низ экрана):                                    │
// │   Canvas                                                             │
// │     └─ ToolQueuePanelBG  [Image + PanelBackground.cs]               │
// │           Anchor: bottom-stretch (растянуть по низу)                │
// │           Height: ~160px                                             │
// │           └─ ToolQueuePanel ← иконки инструментов внутри           │
// │                                                                      │
// │ НАСТРОЙКА:                                                           │
// │   Color      — цвет панели (например тёмный полупрозрачный)         │
// │   Use Sprite — можно назначить спрайт вместо цвета                  │
// │                                                                      │
// │ ЯКОРЯ (Anchors) для верхней панели:                                  │
// │   Min X=0, Max X=1, Min Y=1, Max Y=1                                │
// │   Pivot Y=1                                                          │
// │   Pos Y=0, Height=120                                                │
// │                                                                      │
// │ ЯКОРЯ для нижней панели:                                             │
// │   Min X=0, Max X=1, Min Y=0, Max Y=0                                │
// │   Pivot Y=0                                                          │
// │   Pos Y=0, Height=160                                                │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Простой компонент фоновой панели.
/// Управляет Image компонентом панели — цвет, спрайт, прозрачность.
/// </summary>
[RequireComponent(typeof(Image))]
public class PanelBackground : MonoBehaviour
{
    [Header("Appearance")]
    [Tooltip("Цвет панели")]
    [SerializeField] private Color _panelColor = new Color(0f, 0f, 0f, 0.4f);

    [Tooltip("Спрайт панели (опционально — если нужна текстура вместо цвета)")]
    [SerializeField] private Sprite _panelSprite;

    [Tooltip("Тип отображения Image (Sliced хорош для скруглённых краёв)")]
    [SerializeField] private Image.Type _imageType = Image.Type.Sliced;

    private Image _image;

    private void Awake()
    {
        _image = GetComponent<Image>();
        Apply();
    }

    private void Apply()
    {
        if (_image == null) return;
        _image.color = _panelColor;
        _image.type  = _imageType;

        if (_panelSprite != null)
            _image.sprite = _panelSprite;
    }

    /// <summary>Изменить цвет панели во время игры.</summary>
    public void SetColor(Color color)
    {
        _panelColor = color;
        if (_image != null) _image.color = color;
    }

    /// <summary>Изменить прозрачность панели.</summary>
    public void SetAlpha(float alpha)
    {
        _panelColor.a = alpha;
        if (_image != null)
        {
            var c = _image.color;
            c.a = alpha;
            _image.color = c;
        }
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        _image = GetComponent<Image>();
        Apply();
    }
#endif
}

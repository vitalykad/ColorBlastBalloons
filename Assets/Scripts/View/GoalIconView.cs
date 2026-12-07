// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/GoalIconView.cs                            │
// │                                                                      │
// │ ДОБАВИТЬ НА: префаб GoalIconPrefab                                  │
// │                                                                      │
// │ КАК СОБРАТЬ GoalIconPrefab:                                          │
// │  1. Внутри Canvas создай пустой GameObject → «GoalIconPrefab»       │
// │  2. Добавь компонент GoalIconView.cs                                 │
// │  3. Дочерний объект «BallIcon»:                                      │
// │       Add Component → Image                                          │
// │       Перетащи в поле _ballIcon                                      │
// │       Размер: например 60×60                                         │
// │  4. Дочерний объект «CountText»:                                     │
// │       Add Component → TextMeshPro - Text (UI)                        │
// │       Перетащи в поле _countText                                     │
// │       Настрой шрифт, размер, цвет (белый жирный)                    │
// │  5. Дочерний объект «DoneCheck» (галочка при выполнении):           │
// │       Add Component → Image, назначь спрайт галочки                 │
// │       Перетащи в поле _doneOverlay                                   │
// │       По умолчанию выключен                                          │
// │  6. Перетащи GoalIconPrefab в Assets/Prefabs/UI/                    │
// │     Удали со сцены                                                   │
// │                                                                      │
// │  ВАЖНО: Этот префаб — UI объект, должен быть внутри Canvas!        │
// │  Использует UnityEngine.UI.Image и TMPro.TextMeshProUGUI            │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class GoalIconView : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Image            _ballIcon;     // иконка шарика цвета цели
    [SerializeField] private TextMeshProUGUI  _countText;    // счётчик «осталось N»
    [SerializeField] private GameObject       _doneOverlay;  // галочка при выполнении

    [Header("Ball Sprites (0=Red,1=Blue,2=Green,3=Yellow,4=Purple)")]
    [SerializeField] private Sprite[] _ballSprites = new Sprite[5];

    [Tooltip("Иконка цели «птички» (GameConfig.GOAL_BIRD)")]
    [SerializeField] private Sprite _birdIcon;

    private Vector3 _iconBaseScale = Vector3.one;
    private int _colorIndex;
    private int _total;
    private int _remaining;

    /// <summary>
    /// Инициализировать иконку цели.
    /// Вызывается GoalPanel.Init().
    /// </summary>
    public void Init(int colorIndex, int count, GameConfig config)
    {
        _colorIndex = colorIndex;
        _total      = count;
        _remaining  = count;
        _iconBaseScale = (_ballIcon != null ? _ballIcon.transform : transform).localScale;

        // Спрайт шарика
        if (_ballIcon != null && colorIndex == GameConfig.GOAL_BIRD)
        {
            _ballIcon.sprite         = _birdIcon;
            _ballIcon.preserveAspect = true;
        }
        else if (_ballIcon != null && colorIndex >= 0 && colorIndex < _ballSprites.Length)
            _ballIcon.sprite = _ballSprites[colorIndex];

        // Счётчик
        UpdateDisplay();
    }

    /// <summary>
    /// Обновить оставшееся количество.
    /// Вызывается GameManager после уничтожения группы.
    /// </summary>
    public void SetRemaining(int remaining)
    {
        _remaining = remaining;
        UpdateDisplay();
    }

    /// <summary>
    /// Мировая позиция центра иконки (для анимации полёта звёздочки).
    /// Работает для Canvas в режиме ScreenSpace-Overlay и ScreenSpace-Camera.
    /// </summary>
    public Vector3 GetWorldCenter()
    {
        var cam = Camera.main;
        if (cam == null) return Vector3.zero;

        // Для ScreenSpace-Overlay canvas transform.position уже в экранных пикселях.
        // WorldToScreenPoint с null-камерой обрабатывает это корректно.
        // Для ScreenSpace-Camera нужна worldCamera canvas.
        var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
        Camera uiCam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                       ? canvas.worldCamera
                       : null;

        Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(uiCam, transform.position);
        float   depth     = Mathf.Abs(cam.transform.position.z);
        if (depth < 0.01f) depth = 10f; // fallback для камеры на z=0
        return cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, depth));
    }

    /// <summary>Короткий «подскок» иконки (увеличение и возврат) — когда цель засчитана.</summary>
    public void Punch()
    {
        if (!isActiveAndEnabled) return;
        StopAllCoroutines();
        StartCoroutine(PunchRoutine());
    }

    private System.Collections.IEnumerator PunchRoutine()
    {
        var tf = _ballIcon != null ? _ballIcon.transform : transform;
        const float dur = 0.35f;
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / dur);
            // быстрый рост до 1.4, затем пружинистый возврат
            float s = 1f + 0.4f * Mathf.Sin(p * Mathf.PI) * (1f - p * 0.5f);
            tf.localScale = _iconBaseScale * s;
            tf.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(p * Mathf.PI * 3f) * 12f * (1f - p));
            yield return null;
        }
        tf.localScale    = _iconBaseScale;
        tf.localRotation = Quaternion.identity;
    }

    private void UpdateDisplay()
    {
        bool done = _remaining <= 0;

        if (_countText != null)
        {
            int collected = _total - _remaining;
            _countText.text  = $"{collected}/{_total}";
            _countText.color = done ? new Color(0.15f, 0.8f, 0.15f) : Color.white;
        }

        if (_doneOverlay != null)
            _doneOverlay.SetActive(done);

        // Затемняем иконку при выполнении
        if (_ballIcon != null)
            _ballIcon.color = done ? new Color(0.5f, 0.5f, 0.5f) : Color.white;
    }
}

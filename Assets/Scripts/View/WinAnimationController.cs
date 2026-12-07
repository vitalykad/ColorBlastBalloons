// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/WinAnimationController.cs                  │
// │                                                                      │
// │ ДОБАВИТЬ НА: пустой GameObject «WinAnimationController» на сцене    │
// │                                                                      │
// │ НАСТРОЙКА В ИНСПЕКТОРЕ:                                              │
// │   Grid Manager   — перетащи GridManager                             │
// │                                                                      │
// │ КАК ПОДКЛЮЧИТЬ:                                                      │
// │   В GameManager добавь поле:                                         │
// │     [SerializeField] private WinAnimationController _winAnimation;  │
// │   В ShowWin() перед показом WinPanel вызови:                        │
// │     _winAnimation?.Play(OnWinAnimationDone);                        │
// │   И показывай WinPanel только в OnWinAnimationDone                  │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public class WinAnimationController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private GridManager _gridManager;

    [Header("Animation Settings")]
    [Tooltip("Скорость полёта вверх (юнит/сек)")]
    [SerializeField] private float _flySpeed = 8f;

    [Tooltip("Максимальное случайное отклонение по X")]
    [SerializeField] private float _sideSpread = 2f;

    [Tooltip("Случайное вращение шарика во время полёта")]
    [SerializeField] private float _maxRotationSpeed = 180f;

    [Tooltip("Задержка между запуском каждого следующего ряда (сек)")]
    [SerializeField] private float _rowDelay = 0.06f;

    [Tooltip("Задержка перед началом анимации (сек)")]
    [SerializeField] private float _startDelay = 0.3f;

    [Tooltip("Через сколько секунд показывать WinPanel после начала анимации")]
    [SerializeField] private float _showPanelDelay = 0.8f;

    // ─────────────────────────────────────────
    // ПУБЛИЧНЫЙ МЕТОД
    // ─────────────────────────────────────────

    /// <summary>
    /// Запустить анимацию победы.
    /// onComplete вызывается через _showPanelDelay — в этот момент показывай WinPanel.
    /// </summary>
    public void Play(System.Action onComplete = null)
    {
        StartCoroutine(PlayRoutine(onComplete));
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ
    // ─────────────────────────────────────────

    private IEnumerator PlayRoutine(System.Action onComplete)
    {
        // Ждём пока закончится гравитация (если шарики ещё падают)
        if (_gridManager != null)
            yield return new WaitUntil(() => !_gridManager.IsAnimating);

        yield return new WaitForSeconds(_startDelay);

        if (_gridManager == null)
        {
            onComplete?.Invoke();
            yield break;
        }

        int rows = _gridManager.Rows;
        int cols = _gridManager.Columns;

        // Запускаем показ панели через _showPanelDelay
        StartCoroutine(DelayedAction(_showPanelDelay, () => onComplete?.Invoke()));

        // Запускаем шарики рядами снизу вверх
        for (int rowOffset = 0; rowOffset < rows; rowOffset++)
        {
            int r = rows - 1 - rowOffset;

            for (int c = 0; c < cols; c++)
            {
                var cell = _gridManager.GetCell(c, r);
                if (cell == null || cell.IsEmpty) continue;
                if (cell.view == null) continue;

                // Включаем ВСЕ типы ячеек — и шарики и блоки
                float sideVelocity  = Random.Range(-_sideSpread, _sideSpread);
                float flySpeed      = _flySpeed * Random.Range(0.8f, 1.3f);
                float rotationSpeed = Random.Range(-_maxRotationSpeed, _maxRotationSpeed);
                float delay         = Random.Range(0f, _rowDelay * 0.5f);

                StartCoroutine(FlyBallUp(cell.view, sideVelocity, flySpeed, rotationSpeed, delay));
            }

            yield return new WaitForSeconds(_rowDelay);
        }
    }

    private IEnumerator FlyBallUp(BallView view, float sideVelocity,
                                   float flySpeed, float rotationSpeed, float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (view == null || view.gameObject == null) yield break;

        float   screenTop  = GetScreenTop() + 3f; // чуть выше экрана
        float   elapsed    = 0f;
        Vector3 startPos   = view.transform.position;
        float   startScale = view.transform.localScale.x;

        while (view != null && view.gameObject != null)
        {
            elapsed += Time.deltaTime;

            // Позиция — летим вверх с боковым отклонением
            float x = startPos.x + sideVelocity * elapsed;
            float y = startPos.y + flySpeed * elapsed;

            view.transform.position = new Vector3(x, y, startPos.z);

            // Вращение
            view.transform.Rotate(0f, 0f, rotationSpeed * Time.deltaTime);

            // Уменьшаем по мере полёта
            float scale = Mathf.Lerp(startScale, 0f, elapsed / 1.5f);
            view.transform.localScale = Vector3.one * Mathf.Max(0f, scale);

            // Улетел за экран — уничтожаем
            if (y > screenTop)
            {
                Destroy(view.gameObject);
                yield break;
            }

            yield return null;
        }
    }

    private IEnumerator DelayedAction(float delay, System.Action action)
    {
        yield return new WaitForSeconds(delay);
        action?.Invoke();
    }

    private float GetScreenTop()
    {
        var cam = Camera.main;
        if (cam == null) return 10f;
        return cam.transform.position.y + cam.orthographicSize;
    }
}
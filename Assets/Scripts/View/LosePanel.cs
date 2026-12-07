// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/LosePanel.cs                               │
// │                                                                      │
// │ ДОБАВИТЬ НА: GameObject «LosePanel» внутри Canvas                   │
// │                                                                      │
// │ КАК СОБРАТЬ LosePanel:                                               │
// │  1. Внутри Canvas создай Panel → «LosePanel»                        │
// │  2. Добавь Canvas Group (Add Component → Layout → Canvas Group)     │
// │  3. Добавь компонент LosePanel.cs                                    │
// │  4. Дочерние объекты:                                                │
// │     «ScoreText»     → TextMeshPro - Text (UI) → в поле _scoreText   │
// │     «MessageText»   → TextMeshPro - Text (UI) → в поле _messageText │
// │     «RestartButton» → Button                                         │
// │  5. RestartButton OnClick() → GameManager → OnRestart()             │
// │     (уровни строго последовательные, кнопки выбора/возврата нет)    │
// │  6. LosePanel по умолчанию выключен                                 │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using TMPro;
using System.Collections;

public class LosePanel : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private CanvasGroup     _canvasGroup;
    [SerializeField] private TextMeshProUGUI _scoreText;
    [SerializeField] private TextMeshProUGUI _messageText;

    [Header("Fade In")]
    [Tooltip("Время появления панели из прозрачности (сек)")]
    [SerializeField] private float _fadeInDuration = 0.4f;

    [Header("Score Counter")]
    [Tooltip("Время набора счёта от 0 до финального (сек)")]
    [SerializeField] private float _scoreCountDuration = 0.8f;
    [SerializeField] private string _scorePrefix = "Счёт: ";

    private int _finalScore = 0;

    // ─────────────────────────────────────────

    private void Awake()
    {
        if (_canvasGroup == null)
            _canvasGroup = GetComponent<CanvasGroup>();
        if (_canvasGroup == null)
            _canvasGroup = gameObject.AddComponent<CanvasGroup>();
    }

    /// <summary>
    /// Показать экран поражения с анимацией.
    /// Вызывается GameManager.ShowLose().
    /// </summary>
    public void Show(int score, int levelNumber)
    {
        _finalScore = score;

        if (_scoreText  != null) _scoreText.text  = _scorePrefix + "0";
        if (_messageText != null) _messageText.text = "Не хватило ходов!";

        StartCoroutine(ShowRoutine());
    }

    private IEnumerator ShowRoutine()
    {
        yield return StartCoroutine(FadeIn());
        yield return StartCoroutine(CountScore());
    }

    private IEnumerator FadeIn()
    {
        _canvasGroup.alpha          = 0f;
        _canvasGroup.interactable   = false;
        _canvasGroup.blocksRaycasts = false;

        float t = 0f;
        while (t < _fadeInDuration)
        {
            t += Time.deltaTime;
            _canvasGroup.alpha = Mathf.Clamp01(t / _fadeInDuration);
            yield return null;
        }

        _canvasGroup.alpha          = 1f;
        _canvasGroup.interactable   = true;
        _canvasGroup.blocksRaycasts = true;
    }

    private IEnumerator CountScore()
    {
        if (_scoreText == null) yield break;

        float t = 0f;
        while (t < _scoreCountDuration)
        {
            t += Time.deltaTime;
            float p     = 1f - (1f - Mathf.Clamp01(t / _scoreCountDuration)) *
                               (1f - Mathf.Clamp01(t / _scoreCountDuration)); // EaseOutQuad
            int current = Mathf.RoundToInt(p * _finalScore);
            _scoreText.text = _scorePrefix + current.ToString();
            yield return null;
        }

        _scoreText.text = _scorePrefix + _finalScore.ToString();
    }
}
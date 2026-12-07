// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/WinPanel.cs                                │
// │                                                                      │
// │ КАК СОБРАТЬ WinPanel:                                                │
// │  1. Canvas → Panel «WinPanel» + компонент CanvasGroup                │
// │  2. Добавь WinPanel.cs                                               │
// │  3. Для каждой из 3 позиций звёзды нужны ДВА дочерних Image:        │
// │       «StarEmpty1» / «StarEmpty2» / «StarEmpty3» → _starsEmpty[]    │
// │         спрайт пустой звезды, активен, не анимируется               │
// │       «StarFilled1» / «StarFilled2» / «StarFilled3» → _starsFilled[]│
// │         спрайт заполненной звезды, активен, появится поверх пустой  │
// │         (порядок в иерархии: Filled ВЫШЕ Empty)                     │
// │  4. Создай пустой дочерний GameObject «BurstContainer» → _burstContainer│
// │       RectTransform на весь экран, ПОСЛЕДНИЙ в иерархии WinPanel    │
// │       (чтобы спавнящиеся звёздочки рендерились поверх всего)        │
// │  5. «ScoreText» → TextMeshPro → _scoreText                          │
// │  6. «NextButton» → OnClick() → GameManager.OnNextLevel()            │
// │     (уровни строго последовательные, кнопки выбора/возврата нет)    │
// │  7. WinPanel по умолчанию выключен (SetActive false)                │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

public class WinPanel : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("References")]
    [SerializeField] private CanvasGroup      _canvasGroup;
    [SerializeField] private TextMeshProUGUI  _scoreText;

    [Tooltip("Image-компоненты пустых звёзд — видны сразу, не анимируются")]
    [SerializeField] private Image[]          _starsEmpty  = new Image[3];

    [Tooltip("Image-компоненты заполненных звёзд — появляются поверх пустых")]
    [SerializeField] private Image[]          _starsFilled = new Image[3];

    [Header("Fade In")]
    [Tooltip("Время появления панели из прозрачности (сек)")]
    [SerializeField] private float _fadeInDuration = 0.4f;

    [Header("Score Counter")]
    [Tooltip("Показывать счёт очков на экране победы (пока выключено — очки ни на что не влияют)")]
    [SerializeField] private bool  _showScore = false;
    [Tooltip("Время набора счёта от 0 до финального значения (сек)")]
    [SerializeField] private float _scoreCountDuration = 1.2f;
    [Tooltip("Префикс перед числом счёта")]
    [SerializeField] private string _scorePrefix = "Счёт: ";

    [Header("Stars")]
    [Tooltip("Задержка перед появлением каждой заполненной звезды (сек)")]
    [SerializeField] private float _starDelay = 0.4f;
    [Tooltip("Длительность анимации заполненной звезды (сек)")]
    [SerializeField] private float _starAnimDuration = 0.5f;
    [Tooltip("Пик масштаба в начале анимации (относительно финального)")]
    [SerializeField] private float _starPeakScale = 1.6f;
    [Tooltip("Амплитуда колебания после пика")]
    [SerializeField] private float _starBounceAmplitude = 0.15f;
    [Tooltip("Количество колебаний")]
    [SerializeField] private int   _starBounceCount = 3;

    [Header("Star Burst")]
    [Tooltip("Спрайт маленькой звёздочки для взрыва")]
    [SerializeField] private Sprite          _burstSprite;
    [Tooltip("Контейнер для спавна звёздочек — пустой RectTransform, последний в иерархии WinPanel")]
    [SerializeField] private RectTransform   _burstContainer;
    [Tooltip("Размер одной звёздочки в пикселях (до применения скейла)")]
    [SerializeField] private float           _burstStarSize     = 40f;
    [Tooltip("Количество звёздочек при взрыве")]
    [SerializeField] private int             _burstCount        = 20;
    [Tooltip("Начальная скорость разлёта (пикселей/сек)")]
    [SerializeField] private float           _burstForce        = 400f;
    [Tooltip("Минимальный случайный масштаб звёздочки")]
    [SerializeField] private float           _burstMinScale     = 0.15f;
    [Tooltip("Максимальный случайный масштаб звёздочки")]
    [SerializeField] private float           _burstMaxScale     = 0.5f;
    [Tooltip("Скорость затухания — время жизни звёздочки (сек)")]
    [SerializeField] private float           _burstFadeDuration = 0.8f;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private int       _starsEarned = 0;
    private int       _finalScore  = 0;
    private Vector3[] _filledOriginalScales;

    private void Awake()
    {
        _filledOriginalScales = new Vector3[_starsFilled.Length];
        for (int i = 0; i < _starsFilled.Length; i++)
        {
            _filledOriginalScales[i] = _starsFilled[i] != null
                ? _starsFilled[i].transform.localScale
                : Vector3.one;
        }
    }

    // ─────────────────────────────────────────
    // ПУБЛИЧНЫЙ МЕТОД
    // ─────────────────────────────────────────

    /// <summary>
    /// Панель выключили посреди анимации (нажали Next раньше, чем догорел всплеск, переключили уровень) —
    /// сопрограммы остановились, и звёздочки всплеска остались бы висеть кольцом до следующей победы.
    /// </summary>
    private void OnDisable()
    {
        StopAllCoroutines();
        ClearBurst();
    }

    /// <summary>Удалить все звёздочки всплеска (оставшиеся от прерванной анимации).</summary>
    private void ClearBurst()
    {
        if (_burstContainer == null) return;
        for (int i = _burstContainer.childCount - 1; i >= 0; i--)
        {
            var child = _burstContainer.GetChild(i);
            if (child.name != "BurstStar") continue; // только наши звёздочки, не элементы вёрстки
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
    }

    public void Show(int score, int starsEarned, int levelNumber)
    {
        StopAllCoroutines();
        ClearBurst();

        _finalScore  = score;
        _starsEarned = starsEarned;

        // Пустые звёзды — сразу видны на своём месте
        foreach (var s in _starsEmpty)
            if (s != null) s.gameObject.SetActive(true);

        // Заполненные звёзды — скрыты (масштаб 0), появятся в анимации
        for (int i = 0; i < _starsFilled.Length; i++)
        {
            if (_starsFilled[i] == null) continue;
            _starsFilled[i].transform.localScale = Vector3.zero;
            _starsFilled[i].gameObject.SetActive(true);
        }

        if (_scoreText != null)
        {
            _scoreText.gameObject.SetActive(_showScore);
            _scoreText.text = _scorePrefix + "0";
        }

        StartCoroutine(ShowRoutine());
    }

    // ─────────────────────────────────────────
    // ГЛАВНАЯ КОРУТИНА
    // ─────────────────────────────────────────

    private IEnumerator ShowRoutine()
    {
        yield return StartCoroutine(FadeIn());

        StartCoroutine(AnimateStars());
        yield return StartCoroutine(CountScore());
    }

    // ─────────────────────────────────────────
    // FADE IN
    // ─────────────────────────────────────────

    private IEnumerator FadeIn()
    {
        if (_canvasGroup == null)
        {
            _canvasGroup = GetComponent<CanvasGroup>();
            if (_canvasGroup == null)
                _canvasGroup = gameObject.AddComponent<CanvasGroup>();
        }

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

    // ─────────────────────────────────────────
    // СЧЁТЧИК ОЧКОВ
    // ─────────────────────────────────────────

    private IEnumerator CountScore()
    {
        if (_scoreText == null || !_showScore) yield break;

        float t = 0f;
        while (t < _scoreCountDuration)
        {
            t += Time.deltaTime;
            float p     = EaseOutQuad(Mathf.Clamp01(t / _scoreCountDuration));
            int current = Mathf.RoundToInt(p * _finalScore);
            _scoreText.text = _scorePrefix + current.ToString();
            yield return null;
        }

        _scoreText.text = _scorePrefix + _finalScore.ToString();
    }

    // ─────────────────────────────────────────
    // АНИМАЦИЯ ЗВЁЗД
    // ─────────────────────────────────────────

    private IEnumerator AnimateStars()
    {
        for (int i = 0; i < _starsFilled.Length; i++)
        {
            if (_starsFilled[i] == null) continue;
            if (i >= _starsEarned) continue; // незаработанная — остаётся невидимой

            yield return new WaitForSeconds(_starDelay);

            int captured = i;
            StartCoroutine(AnimateFilledStar(_starsFilled[captured], _filledOriginalScales[captured]));
        }
    }

    private IEnumerator AnimateFilledStar(Image star, Vector3 finalScale)
    {
        float dur  = _starAnimDuration;
        float t    = 0f;
        Vector3 peakScale = finalScale * _starPeakScale;

        BurstStarParticles(star.rectTransform);

        // Фаза 1: вырастаем от нуля до пика (первые 30%)
        float peakTime = dur * 0.3f;
        while (t < peakTime)
        {
            t += Time.deltaTime;
            float p = EaseOutQuad(t / peakTime);
            star.transform.localScale = Vector3.Lerp(Vector3.zero, peakScale, p);
            yield return null;
        }

        // Фаза 2: затухающие колебания к финальному масштабу (оставшиеся 70%)
        float bounceTime = dur * 0.7f;
        t = 0f;
        while (t < bounceTime)
        {
            t += Time.deltaTime;
            float p = t / bounceTime;

            float amplitude = _starBounceAmplitude * (1f - p);
            float bounce    = Mathf.Sin(p * Mathf.PI * 2f * _starBounceCount) * amplitude;

            Vector3 baseScale = Vector3.Lerp(peakScale, finalScale, EaseOutQuad(p));
            star.transform.localScale = baseScale * (1f + bounce);

            yield return null;
        }

        star.transform.localScale = finalScale;
    }

    // ─────────────────────────────────────────
    // ВЗРЫВ ЗВЁЗДОЧЕК
    // ─────────────────────────────────────────

    private void BurstStarParticles(RectTransform source)
    {
        if (_burstSprite == null || _burstContainer == null) return;

        // Позиция источника в локальном пространстве контейнера
        Vector2 spawnPos = _burstContainer.InverseTransformPoint(source.position);

        for (int i = 0; i < _burstCount; i++)
        {
            GameObject go = new("BurstStar", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_burstContainer, false);

            Image img = go.GetComponent<Image>();
            img.sprite        = _burstSprite;
            img.raycastTarget = false;

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta        = Vector2.one * _burstStarSize;
            rt.anchoredPosition = spawnPos;
            rt.localScale       = Vector3.one * Random.Range(_burstMinScale, _burstMaxScale);

            float angle = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            Vector2 dir = new(Mathf.Cos(angle), Mathf.Sin(angle));

            StartCoroutine(AnimateBurstStar(rt, img, dir));
        }
    }

    private IEnumerator AnimateBurstStar(RectTransform rt, Image img, Vector2 direction)
    {
        float elapsed  = 0f;
        Vector2 pos    = rt.anchoredPosition;
        float rotSpeed = Random.Range(-540f, 540f);

        while (elapsed < _burstFadeDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / _burstFadeDuration;

            // Скорость затухает по мере полёта
            Vector2 vel = direction * (_burstForce * (1f - EaseOutQuad(t)));
            pos += vel * Time.deltaTime;
            rt.anchoredPosition = pos;

            rt.Rotate(0f, 0f, rotSpeed * Time.deltaTime);

            img.color = new Color(1f, 1f, 1f, 1f - t);

            yield return null;
        }

        Destroy(rt.gameObject);
    }

    // ─────────────────────────────────────────
    // УТИЛИТЫ
    // ─────────────────────────────────────────

    private static float EaseOutQuad(float t) => 1f - (1f - t) * (1f - t);
}

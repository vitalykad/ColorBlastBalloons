using UnityEngine;
using UnityEngine.UI;
using System.Collections;

/// <summary>
/// Добавляется динамически на UI-объект звёздочки внутри StarOverlayCanvas.
/// Анимирует полёт от позиции взорванного шарика к иконке цели.
/// Позиции передаются в мировых координатах — конвертируются в локальные координаты канваса внутри.
/// </summary>
public class FlyingStarBehaviour : MonoBehaviour
{
    public void Fly(Vector3 fromWorld, Vector3 toWorld, float duration,
                    float arcHeight, System.Action onComplete)
    {
        StartCoroutine(FlyRoutine(fromWorld, toWorld, duration, arcHeight, onComplete));
    }

    private IEnumerator FlyRoutine(Vector3 fromWorld, Vector3 toWorld, float duration,
                                    float arcHeight, System.Action onComplete)
    {
        var rt      = GetComponent<RectTransform>();
        var img     = GetComponent<Image>();
        var cam     = Camera.main;
        var canvasRT = rt != null ? rt.parent as RectTransform : null;

        if (rt == null || cam == null || canvasRT == null)
        {
            onComplete?.Invoke();
            Destroy(gameObject);
            yield break;
        }

        // Мировые позиции → экранные пиксели → локальные координаты канваса
        Vector2 fromScreen = cam.WorldToScreenPoint(fromWorld);
        Vector2 toScreen   = cam.WorldToScreenPoint(toWorld);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRT, fromScreen, null, out Vector2 fromLocal);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRT, toScreen,   null, out Vector2 toLocal);

        // Высота дуги: из мировых единиц в пиксели канваса (ортографическая камера)
        float arcPx = cam.orthographic
            ? arcHeight * Screen.height / (cam.orthographicSize * 2f)
            : Screen.height * 0.12f;

        rt.anchoredPosition = fromLocal;

        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float p     = Mathf.Clamp01(t / duration);
            float eased = EaseInOutQuad(p);

            // Позиция с дугой
            Vector2 pos = Vector2.Lerp(fromLocal, toLocal, eased);
            pos.y += Mathf.Sin(p * Mathf.PI) * arcPx;
            rt.anchoredPosition = pos;

            // Масштаб: вырастает в середине пути, возвращается к исходному
            rt.localScale = Vector3.one * (1f + Mathf.Sin(p * Mathf.PI) * 0.35f);

            // Прозрачность: полная до 70% пути, затем уходит в 0
            if (img != null)
            {
                float alpha = p < 0.7f ? 1f : 1f - (p - 0.7f) / 0.3f;
                var c = img.color;
                c.a   = alpha;
                img.color = c;
            }

            yield return null;
        }

        rt.anchoredPosition = toLocal;
        onComplete?.Invoke();
        Destroy(gameObject);
    }

    private static float EaseInOutQuad(float t)
        => t < 0.5f ? 2f * t * t : 1f - 2f * (1f - t) * (1f - t);
}

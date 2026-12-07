using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Полёт выпущенной птички в иконку цели — в оверлейном канвасе ПОВЕРХ всего UI
/// (иначе птичку перекрывает верхняя панель целей с облаками).
/// Фазы: 1) «подлёт к игроку» — немного вверх и к центру, сильно увеличиваясь;
/// 2) короткое зависание с взмахами; 3) полёт по дуге в иконку цели, уменьшаясь,
/// с искрящимся следом; 4) в иконке — вспышка искр, птичка схлопывается, onArrive.
/// Создаётся из кода (BallView.PlayBirdFlyAway), на сцене ничего настраивать не нужно.
/// </summary>
public class BirdFlightUI : MonoBehaviour
{
    private struct Spark
    {
        public RectTransform rt;
        public Image img;
        public Vector2 vel;
        public float life, maxLife, size0;
        public Color c0, c1;
    }

    private readonly List<Spark> _sparks = new List<Spark>();

    private Sprite[] _frames;
    private Sprite   _star;
    private float    _fps;
    private Image    _img;
    private RectTransform _rt, _canvasRt;

    /// <param name="fromWorld">Где птичка сейчас (мировые координаты).</param>
    /// <param name="widthWorld">Ширина птички в мировых единицах.</param>
    /// <param name="goalWorld">Иконка цели (мировые координаты, как GoalIconView.GetWorldCenter); zero — верх экрана.</param>
    public static void Launch(Canvas overlay, Sprite[] frames, Sprite star, float fps,
                              Vector3 fromWorld, float widthWorld, Vector3 goalWorld, System.Action onArrive)
    {
        var go = new GameObject("BirdFlight", typeof(RectTransform));
        go.transform.SetParent(overlay.transform, false);
        var fl = go.AddComponent<BirdFlightUI>();
        fl._frames = frames;
        fl._star   = star;
        fl._fps    = fps;
        fl.StartCoroutine(fl.FlyRoutine(fromWorld, widthWorld, goalWorld, onArrive));
    }

    private IEnumerator FlyRoutine(Vector3 fromWorld, float widthWorld, Vector3 goalWorld, System.Action onArrive)
    {
        var cam   = Camera.main;
        _canvasRt = transform.parent as RectTransform;
        if (cam == null || _canvasRt == null || _frames == null || _frames.Length == 0)
        {
            onArrive?.Invoke();
            Destroy(gameObject);
            yield break;
        }

        // Птичка — UI Image
        var birdGo = new GameObject("Bird", typeof(RectTransform));
        birdGo.transform.SetParent(transform, false);
        _rt  = (RectTransform)birdGo.transform;
        _img = birdGo.AddComponent<Image>();
        _img.sprite = _frames[0];
        _img.raycastTarget = false;

        float pxPerUnit = cam.orthographic ? Screen.height / (cam.orthographicSize * 2f) : 100f;
        float w = widthWorld * pxPerUnit;
        var fr = _frames[0].rect;
        _rt.sizeDelta = new Vector2(w, w * fr.height / Mathf.Max(1f, fr.width));

        Vector2 from = ToLocal(cam, fromWorld);
        Vector2 to   = goalWorld == Vector3.zero
            ? new Vector2(0f, _canvasRt.rect.yMax + w)
            : ToLocal(cam, goalWorld);

        var cfg = GameConfig.Instance;
        float approachDur = cfg != null ? cfg.birdApproachDuration : 0.45f;
        float hoverDur    = cfg != null ? cfg.birdHoverDuration    : 0.25f;
        float flyDur      = cfg != null ? cfg.birdToGoalDuration   : 0.6f;
        float bigScale    = cfg != null ? cfg.birdApproachScale    : 2.2f;

        // Точка «подлёта»: немного выше и ближе к центру экрана по горизонтали
        Vector2 near = new Vector2(Mathf.Lerp(from.x, 0f, 0.35f), from.y + w * 1.6f);
        SetFacing(near.x - from.x);

        float flapT = 0f;
        float t = 0f;

        // ── 1. Подлёт к игроку ──
        while (t < approachDur)
        {
            t += Time.deltaTime; flapT += Time.deltaTime;
            float p = Mathf.Clamp01(t / approachDur);
            float e = 1f - (1f - p) * (1f - p);
            _rt.anchoredPosition = Vector2.Lerp(from, near, e);
            _rt.localScale = Vector3.one * Mathf.Lerp(1f, bigScale, e);
            _rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(p * Mathf.PI) * 10f * FacingSign());
            Flap(flapT, _fps * 2f);
            yield return null;
        }

        // ── 2. Зависание: машет крыльями, покачивается ──
        t = 0f;
        while (t < hoverDur)
        {
            t += Time.deltaTime; flapT += Time.deltaTime;
            float p = Mathf.Clamp01(t / hoverDur);
            _rt.anchoredPosition = near + new Vector2(0f, Mathf.Sin(p * Mathf.PI * 2f) * w * 0.12f);
            _rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(p * Mathf.PI * 2f) * 6f);
            Flap(flapT, _fps * 1.6f);
            yield return null;
        }

        // ── 3. Полёт в иконку цели по дуге, уменьшаясь, со следом ──
        SetFacing(to.x - near.x);
        Vector2 ctrl = new Vector2((near.x + to.x) * 0.5f, Mathf.Max(near.y, to.y) + w * 1.2f);
        float iconScale = cfg != null ? cfg.birdArriveScale : 0.7f;
        float trailAcc = 0f;
        Vector2 prev = near;
        t = 0f;
        while (t < flyDur)
        {
            t += Time.deltaTime; flapT += Time.deltaTime;
            float p = Mathf.Clamp01(t / flyDur);
            float e = p < 0.5f ? 2f * p * p : 1f - 2f * (1f - p) * (1f - p); // ease in-out
            float u = 1f - e;
            Vector2 pos = u * u * near + 2f * u * e * ctrl + e * e * to;
            _rt.anchoredPosition = pos;
            _rt.localScale = Vector3.one * Mathf.Lerp(bigScale, iconScale, e);

            Vector2 vel = pos - prev;
            if (vel.sqrMagnitude > 0.01f)
            {
                float ang = Mathf.Atan2(vel.y, Mathf.Abs(vel.x)) * Mathf.Rad2Deg * 0.5f;
                _rt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Clamp(ang, -30f, 35f) * FacingSign());
            }
            prev = pos;
            Flap(flapT, _fps * 2.2f);

            trailAcc += Time.deltaTime;
            while (trailAcc >= 0.025f)
            {
                trailAcc -= 0.025f;
                SpawnSpark(pos + Random.insideUnitCircle * w * 0.25f, Random.insideUnitCircle * w * 0.8f,
                           w * Random.Range(0.22f, 0.4f), Random.Range(0.3f, 0.5f),
                           Color.white, new Color(1f, 0.85f, 0.3f, 0f));
            }
            yield return null;
        }

        // ── 4. Прибытие: вспышка искр, птичка схлопывается ──
        _rt.anchoredPosition = to;
        for (int i = 0; i < 12; i++)
        {
            Vector2 dir = Random.insideUnitCircle.normalized;
            SpawnSpark(to, dir * w * Random.Range(3f, 5f), w * Random.Range(0.3f, 0.5f),
                       Random.Range(0.35f, 0.55f), Color.white, new Color(1f, 0.8f, 0.2f, 0f));
        }
        onArrive?.Invoke();

        t = 0f;
        const float popDur = 0.15f;
        while (t < popDur)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / popDur);
            float s = iconScale * (1f + 0.4f * Mathf.Sin(p * Mathf.PI * 0.5f)) * (1f - p);
            _rt.localScale = new Vector3(s * _facing, s, 1f);
            var c = _img.color; c.a = 1f - p; _img.color = c;
            yield return null;
        }
        Destroy(birdGo);

        // Дожидаемся, пока догорят искры, и убираемся
        while (_sparks.Count > 0) yield return null;
        Destroy(gameObject);
    }

    private Vector2 ToLocal(Camera cam, Vector3 world)
    {
        Vector2 screen = cam.WorldToScreenPoint(world);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRt, screen, null, out Vector2 local);
        return local;
    }

    // Спрайт смотрит вправо; летим влево — зеркалим по X
    private float _facing = 1f;
    private void SetFacing(float dx)
    {
        if (Mathf.Abs(dx) > 1f) _facing = dx >= 0f ? 1f : -1f;
        var s = _img.rectTransform.localScale;
        _img.rectTransform.localScale = new Vector3(Mathf.Abs(s.x) * _facing, Mathf.Abs(s.y), 1f);
    }
    private float FacingSign() => _facing;

    /// <summary>Взмахи: кадры туда-обратно (0→N-1→0) с частотой fps. Масштаб/зеркало не трогаем.</summary>
    private void Flap(float time, float fps)
    {
        int n = _frames.Length;
        if (n <= 1) return;
        int period = 2 * n - 2;
        int k = (int)(time * fps) % period;
        int idx = k < n ? k : period - k;
        _img.sprite = _frames[idx];
        // зеркало применяется через знак localScale.x; после смены масштаба фазами — восстанавливаем
        var ls = _rt.localScale;
        _rt.localScale = new Vector3(Mathf.Abs(ls.x) * _facing, Mathf.Abs(ls.y), 1f);
    }

    private void SpawnSpark(Vector2 pos, Vector2 vel, float size, float life, Color c0, Color c1)
    {
        if (_star == null) return;
        var go = new GameObject("spark", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        go.transform.SetAsFirstSibling(); // под птичкой
        var rt = (RectTransform)go.transform;
        rt.anchoredPosition = pos;
        rt.sizeDelta = Vector2.one * size;
        rt.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 90f));
        var img = go.AddComponent<Image>();
        img.sprite = _star;
        img.color = c0;
        img.raycastTarget = false;
        _sparks.Add(new Spark { rt = rt, img = img, vel = vel, life = 0f, maxLife = life, size0 = size, c0 = c0, c1 = c1 });
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            var s = _sparks[i];
            s.life += dt;
            float p = s.life / s.maxLife;
            if (p >= 1f || s.rt == null)
            {
                if (s.rt != null) Destroy(s.rt.gameObject);
                _sparks.RemoveAt(i);
                continue;
            }
            s.vel *= Mathf.Exp(-4f * dt);
            s.rt.anchoredPosition += s.vel * dt;
            s.rt.sizeDelta = Vector2.one * s.size0 * (1f - p);
            s.rt.Rotate(0f, 0f, 200f * dt);
            s.img.color = Color.Lerp(s.c0, s.c1, p);
            _sparks[i] = s;
        }
    }
}

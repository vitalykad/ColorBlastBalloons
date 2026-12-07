// ┌──────────────────────────────────────────────────────────────────────┐
// │ ФАЙЛ: Assets/Scripts/View/BackgroundController.cs                    │
// │                                                                      │
// │ ДОБАВИТЬ НА: пустой GameObject «BackgroundController» на сцене      │
// │                                                                      │
// │ НАСТРОЙКА В ИНСПЕКТОРЕ:                                              │
// │   Sky Top Color    — верхний цвет неба                               │
// │   Sky Bottom Color — нижний цвет неба                               │
// │   Sky Quad         — пустой GameObject (Create Empty → «SkyQuad»)  │
// │                      Position не важна — скрипт сам всё настроит    │
// │                      Материал не нужен — скрипт создаст сам        │
// │   Cloud Sprites    — массив спрайтов облаков                        │
// │   Cloud Parent     — можно не назначать, создастся автоматически    │
// │   Grid Manager     — ссылка на GridManager                          │
// │                                                                      │
// │ SORTING ORDER:                                                       │
// │   Небо:    -10  (выставляется автоматически)                        │
// │   Облака:   -5  (выставляется автоматически)                        │
// │   Шарики:    0  (дефолт SpriteRenderer)                             │
// └──────────────────────────────────────────────────────────────────────┘

using UnityEngine;
using System.Collections.Generic;

public class BackgroundController : MonoBehaviour
{
    // ─────────────────────────────────────────
    // ГРАДИЕНТ НЕБА
    // ─────────────────────────────────────────
    [Header("Sky Gradient")]
    public Color skyTopColor    = new Color(0.53f, 0.81f, 0.98f);
    public Color skyBottomColor = new Color(0.87f, 0.95f, 1.00f);

    [Tooltip("Пустой GameObject — скрипт добавит SpriteRenderer и создаст градиент сам")]
    [SerializeField] private GameObject _skyQuad;

    // ─────────────────────────────────────────
    // ОБЛАКА
    // ─────────────────────────────────────────
    [Header("Clouds")]
    [SerializeField] private Sprite[]  _cloudSprites;
    [SerializeField] private Transform _cloudParent;

    [Tooltip("Сколько облаков одновременно")]
    [SerializeField] private int _cloudCount = 6;

    [SerializeField] private float _cloudSpeedMin  = 0.03f;
    [SerializeField] private float _cloudSpeedMax  = 0.10f;

    [Range(0f, 1f)]
    [Tooltip("Прозрачность облаков")]
    [SerializeField] private float _cloudAlpha = 0.25f;

    [SerializeField] private float _cloudScaleMin = 0.8f;
    [SerializeField] private float _cloudScaleMax = 2.5f;

    // ─────────────────────────────────────────
    // ВЕТЕР НА ШАРИКАХ
    // ─────────────────────────────────────────
    [Header("Wind (Ball Sway)")]
    [SerializeField] private bool  _windEnabled          = true;
    [SerializeField] private float _swayAmplitude        = 0.018f;
    [SerializeField] private float _swayFrequencyBase    = 0.6f;
    [SerializeField] private float _swayFrequencyVariance = 0.3f;
    [SerializeField] private GridManager _gridManager;

    // ─────────────────────────────────────────
    // СОСТОЯНИЕ
    // ─────────────────────────────────────────
    private Camera   _cam;
    private float    _camHeight;
    private float    _camWidth;

    // Небо
    private Texture2D _skyTex;
    private Sprite    _skySprite;

    // Ветер
    private SwayData[,] _swayData;

    // Облака
    private List<CloudInstance> _clouds = new List<CloudInstance>();

    // ─────────────────────────────────────────
    // СТАРТ
    // ─────────────────────────────────────────

    private void Start()
    {
        _cam       = Camera.main;
        _camHeight = _cam.orthographicSize * 2f;
        _camWidth  = _camHeight * _cam.aspect;

        ApplySkyGradient();
        SpawnClouds();
    }

    // ─────────────────────────────────────────
    // ГРАДИЕНТ НЕБА
    // ─────────────────────────────────────────

    private void ApplySkyGradient()
    {
        if (_skyQuad == null)
        {
            Debug.LogWarning("[BackgroundController] Sky Quad не назначен!");
            return;
        }

        // Используем SpriteRenderer — правильно сортируется со всеми другими спрайтами
        var sr = _skyQuad.GetComponent<SpriteRenderer>();
        if (sr == null) sr = _skyQuad.AddComponent<SpriteRenderer>();

        sr.sortingOrder = -10;

        // Генерируем градиентную текстуру 1×256 пикселей
        _skyTex            = new Texture2D(1, 256, TextureFormat.RGBA32, false);
        _skyTex.filterMode = FilterMode.Bilinear;
        _skyTex.wrapMode   = TextureWrapMode.Clamp;
        UpdateSkyTexture();

        // Спрайт с PPU=1 чтобы localScale напрямую задавал размер в юнитах
        _skySprite = Sprite.Create(
            _skyTex,
            new Rect(0, 0, 1, 256),
            new Vector2(0.5f, 0.5f),
            1f);

        sr.sprite = _skySprite;

        // Масштаб и позиция — покрываем весь экран
        FitSkyToCamera();
    }

    /// <summary>
    /// Небо — ровно на весь кадр камеры. Объект неба лежит внутри UI-холста, а у холста свой масштаб
    /// (на широком кадре, например 4:5, он меньше 1) — делим на масштаб родителя, иначе небо покрывает
    /// только центральную полосу 9:16, а по бокам виден фон камеры.
    /// </summary>
    private void FitSkyToCamera()
    {
        if (_skyQuad == null || _cam == null) return;
        float h = _cam.orthographicSize * 2f;
        float w = h * _cam.aspect;
        var   t = _skyQuad.transform;
        Vector3 ps = t.parent != null ? t.parent.lossyScale : Vector3.one;
        float px = Mathf.Abs(ps.x) > 1e-5f ? ps.x : 1f, py = Mathf.Abs(ps.y) > 1e-5f ? ps.y : 1f;
        t.localScale = new Vector3(w / px, h / py, 1f);
        t.position   = new Vector3(_cam.transform.position.x, _cam.transform.position.y, 10f); // позади всего
    }

    // Размер окна/камеры может поменяться в любой момент (запись видео, поворот, перераскладка) — подгоняем каждый кадр
    private void LateUpdate()
    {
        if (_cam == null) return;
        _camHeight = _cam.orthographicSize * 2f;
        _camWidth  = _camHeight * _cam.aspect;
        FitSkyToCamera();
    }

    /// <summary>Камера изменилась (перераскладка экрана) — небо снова на весь кадр.</summary>
    public void FitToCamera()
    {
        if (_cam == null) _cam = Camera.main;
        if (_cam == null) return;
        _camHeight = _cam.orthographicSize * 2f;
        _camWidth  = _camHeight * _cam.aspect;
        FitSkyToCamera();
    }

    private void UpdateSkyTexture()
    {
        if (_skyTex == null) return;
        int height = _skyTex.height;
        for (int y = 0; y < height; y++)
        {
            float t = (float)y / (height - 1); // 0=низ, 1=верх
            _skyTex.SetPixel(0, y, Color.Lerp(skyBottomColor, skyTopColor, t));
        }
        _skyTex.Apply();
    }

    /// <summary>Обновить цвета неба (при смене уровня).</summary>
    public void SetSkyColors(Color topColor, Color bottomColor)
    {
        skyTopColor    = topColor;
        skyBottomColor = bottomColor;
        UpdateSkyTexture();
    }

    // ─────────────────────────────────────────
    // ОБЛАКА
    // ─────────────────────────────────────────

    private void SpawnClouds()
    {
        if (_cloudSprites == null || _cloudSprites.Length == 0)
        {
            Debug.LogWarning("[BackgroundController] Cloud Sprites не назначены!");
            return;
        }

        // Создаём CloudParent автоматически если не назначен
        if (_cloudParent == null)
        {
            var go = new GameObject("CloudParent");
            go.transform.SetParent(transform);
            go.transform.localPosition = Vector3.zero;
            _cloudParent = go.transform;
        }

        for (int i = 0; i < _cloudCount; i++)
        {
            float startX = Random.Range(-_camWidth * 0.5f, _camWidth * 0.5f);
            SpawnCloud(startX, randomY: true);
        }

        Debug.Log($"[BackgroundController] Облаков создано: {_clouds.Count}");
    }

    private void SpawnCloud(float x, bool randomY)
    {
        if (_cloudSprites == null || _cloudSprites.Length == 0) return;

        var go = new GameObject("Cloud");
        go.transform.SetParent(_cloudParent, worldPositionStays: false);

        var sr      = go.AddComponent<SpriteRenderer>();
        sr.sprite   = _cloudSprites[Random.Range(0, _cloudSprites.Length)];
        sr.color    = new Color(1f, 1f, 1f, _cloudAlpha);
        sr.sortingOrder = -5; // поверх неба (-10), позади шариков (0)

        float scale = Random.Range(_cloudScaleMin, _cloudScaleMax);
        go.transform.localScale = Vector3.one * scale;

        // Y — по всему экрану
        float camCenterY = _cam.transform.position.y;
        float camTop     = camCenterY + _cam.orthographicSize;
        float camBottom  = camCenterY - _cam.orthographicSize;

        float y = randomY
            ? Random.Range(camBottom, camTop)
            : camTop + scale;

        // Позиция в мировых координатах
        go.transform.position = new Vector3(
            _cam.transform.position.x + x,
            y,
            5f); // Z=5 — между небом (Z=10) и шариками (Z≈0)

        float speed = Random.Range(_cloudSpeedMin, _cloudSpeedMax);
        if (Random.value > 0.5f) speed = -speed;

        _clouds.Add(new CloudInstance { go = go, sr = sr, speed = speed, scale = scale });
    }

    private void UpdateClouds()
    {
        if (_clouds.Count == 0 || _cam == null) return;

        float camLeft  = _cam.transform.position.x - _camWidth * 0.5f;
        float camRight = _cam.transform.position.x + _camWidth * 0.5f;

        for (int i = _clouds.Count - 1; i >= 0; i--)
        {
            var cloud = _clouds[i];
            if (cloud.go == null) { _clouds.RemoveAt(i); continue; }

            cloud.go.transform.position += Vector3.right * cloud.speed * Time.deltaTime;

            float posX   = cloud.go.transform.position.x;
            float margin = cloud.scale * 2f;

            if (cloud.speed > 0 && posX > camRight + margin)
                cloud.go.transform.position = new Vector3(
                    camLeft - margin, cloud.go.transform.position.y, 5f);
            else if (cloud.speed < 0 && posX < camLeft - margin)
                cloud.go.transform.position = new Vector3(
                    camRight + margin, cloud.go.transform.position.y, 5f);
        }
    }

    // ─────────────────────────────────────────
    // ВЕТЕР (покачивание шариков)
    // ─────────────────────────────────────────

    /// <summary>
    /// Инициализировать данные покачивания.
    /// Вызывается GameManager после _gridManager.Init().
    /// </summary>
    public void InitWind()
    {
        if (!_windEnabled)
        {
            Debug.Log("[BackgroundController] Ветер выключен (_windEnabled = false)");
            return;
        }
        if (_gridManager == null)
        {
            Debug.LogWarning("[BackgroundController] Grid Manager не назначен — ветер не работает!");
            return;
        }

        int cols = _gridManager.Columns;
        int rows = _gridManager.Rows;

        if (cols == 0 || rows == 0)
        {
            Debug.LogWarning("[BackgroundController] GridManager вернул 0 колонок/строк — вызови InitWind после Init грида!");
            return;
        }

        _swayData = new SwayData[cols, rows];

        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
        {
            _swayData[c, r] = new SwayData
            {
                phase     = Random.Range(0f, Mathf.PI * 2f),
                frequency = _swayFrequencyBase + Random.Range(-_swayFrequencyVariance, _swayFrequencyVariance),
                amplitude = _swayAmplitude * Random.Range(0.6f, 1.4f),
                basePos   = _gridManager.CellWorldPos(c, r)
            };
        }

        Debug.Log($"[BackgroundController] Ветер инициализирован: {cols}×{rows} шариков");
    }

    private void UpdateWind()
    {
        if (_swayData == null || _gridManager == null) return;

        int   cols = _gridManager.Columns;
        int   rows = _gridManager.Rows;
        float t    = Time.time;

        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
        {
            var cell = _gridManager.GetCell(c, r);
            if (cell == null || cell.view == null) continue;
            if (cell.IsEmpty || cell.IsIndestructible) continue;

            var sway = _swayData[c, r];

            float offsetX = Mathf.Sin(t * sway.frequency * Mathf.PI * 2f + sway.phase)
                            * sway.amplitude;
            float offsetY = Mathf.Sin(t * sway.frequency * 0.7f * Mathf.PI * 2f + sway.phase + 1.3f)
                            * sway.amplitude * 0.4f;

            cell.view.SetPosition(sway.basePos + new Vector3(offsetX, offsetY, 0f));
        }
    }

    /// <summary>Обновить базовые позиции всех шариков после гравитации.</summary>
    public void RefreshAllSwayBases()
    {
        if (_swayData == null || _gridManager == null) return;

        int cols = _gridManager.Columns;
        int rows = _gridManager.Rows;

        for (int c = 0; c < cols; c++)
        for (int r = 0; r < rows; r++)
            _swayData[c, r].basePos = _gridManager.CellWorldPos(c, r);
    }

    // ─────────────────────────────────────────
    // UPDATE
    // ─────────────────────────────────────────

    private void Update()
    {
        UpdateClouds();
        if (_windEnabled) UpdateWind();
    }

    // ─────────────────────────────────────────
    // ОЧИСТКА
    // ─────────────────────────────────────────

    private void OnDestroy()
    {
        foreach (var cloud in _clouds)
            if (cloud.go != null) Destroy(cloud.go);
        _clouds.Clear();

        if (_skyTex    != null) Destroy(_skyTex);
        if (_skySprite != null) Destroy(_skySprite);
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// ВСПОМОГАТЕЛЬНЫЕ СТРУКТУРЫ
// ─────────────────────────────────────────────────────────────────────────────

public struct SwayData
{
    public float   phase;
    public float   frequency;
    public float   amplitude;
    public Vector3 basePos;
}

public class CloudInstance
{
    public GameObject     go;
    public SpriteRenderer sr;
    public float          speed;
    public float          scale;
}
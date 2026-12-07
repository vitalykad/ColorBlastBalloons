using UnityEngine;

public class SoundManager : MonoBehaviour
{
    // ─────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────
    [Header("Ball")]
    [SerializeField] private AudioClip _ballPopClip;
    [SerializeField] [Range(0f, 1f)] private float _ballPopVolume = 1f;

    [Header("Paint Tool")]
    [SerializeField] private AudioClip _paintClip;
    [SerializeField] [Range(0f, 1f)] private float _paintVolume = 1f;

    [Header("Boost Activation")]
    [SerializeField] private AudioClip _bombBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _bombBoostVolume           = 1f;
    [SerializeField] private AudioClip _paintRowBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _paintRowBoostVolume       = 1f;
    [SerializeField] private AudioClip _paintColumnBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _paintColumnBoostVolume    = 1f;
    [SerializeField] private AudioClip _paintSameColorBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _paintSameColorBoostVolume = 1f;
    [Tooltip("Пусто — играет звук строки")]
    [SerializeField] private AudioClip _paintDiagonalBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _paintDiagonalBoostVolume  = 1f;
    [Tooltip("Пусто — играет звук столбца")]
    [SerializeField] private AudioClip _paintCrossBoostClip;
    [SerializeField] [Range(0f, 1f)] private float _paintCrossBoostVolume     = 1f;

    [Header("Music")]
    [Tooltip("Фоновая музыка (цикл). Пусто — берётся Resources/Music/BackgroundMusic.")]
    [SerializeField] private AudioClip _musicClip;
    [SerializeField] [Range(0f, 1f)] private float _musicVolume = 0.6f;

    [Header("Bird")]
    [Tooltip("Звук вылета птички (пусто — без звука)")]
    [SerializeField] private AudioClip _birdFlyClip;
    [SerializeField] [Range(0f, 1f)] private float _birdFlyVolume = 1f;

    // ─────────────────────────────────────────
    // SINGLETON
    // ─────────────────────────────────────────
    public static SoundManager Instance { get; private set; }

    private AudioSource _source;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        _source = gameObject.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        StartMusic();
        AudioListener.volume = IsMuted ? 0f : 1f;
        CreateMuteButton();
    }

    // ─────────────────────────────────────────
    // API
    // ─────────────────────────────────────────

    private static AudioSource _music; // живёт между сценами — музыка не прерывается при смене уровня

    private void StartMusic()
    {
        var clip = _musicClip != null ? _musicClip : Resources.Load<AudioClip>("Music/BackgroundMusic");
        if (clip == null) return;
        if (_music == null)
        {
            var go = new GameObject("Music");
            DontDestroyOnLoad(go);
            _music = go.AddComponent<AudioSource>();
            _music.loop = true;
            _music.playOnAwake = false;
            _music.priority = 0;
        }
        _music.volume = _musicVolume;
        if (_music.clip != clip) { _music.clip = clip; _music.Play(); }
        else if (!_music.isPlaying) _music.Play();
    }

    // ─────────────────────────────────────────
    // КНОПКА ЗВУКА
    // ─────────────────────────────────────────
    private const string MutedPref = "SoundMuted";
    public static bool IsMuted => PlayerPrefs.GetInt(MutedPref, 0) == 1;
    private UnityEngine.UI.Image _muteIcon;
    private Sprite _sOn, _sOff;

    /// <summary>Включить/выключить весь звук (музыку и эффекты); выбор запоминается.</summary>
    public void ToggleMute()
    {
        bool muted = !IsMuted;
        PlayerPrefs.SetInt(MutedPref, muted ? 1 : 0);
        PlayerPrefs.Save();
        AudioListener.volume = muted ? 0f : 1f;
        if (_muteIcon != null) _muteIcon.sprite = muted ? _sOff : _sOn;
    }

    /// <summary>
    /// Круглая кнопка-пузырь с динамиком в верхней строке справа, левее подписи «Level N» (свой оверлейный канвас).
    /// </summary>
    private void CreateMuteButton()
    {
        _sOn  = LoadUiSprite("UI/SoundOn");   // глянцевые кнопки в стиле руки обучения (белый пузырь, тёмная обводка)
        _sOff = LoadUiSprite("UI/SoundOff");
        if (_sOn == null || _sOff == null) return;

        var canvasGo = new GameObject("SoundButtonCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 550; // поверх игры, под отладочными стрелками (600)
        canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        float s    = Mathf.Min(Screen.width / GameManager.DESIGN_WIDTH, Screen.height / GameManager.DESIGN_HEIGHT);
        float size = TutorialManager.PlayFrame().width * 0.085f;
        // подпись «Level N»: справа, отступ 30 и ширина 260 единиц холста (GameScene) — кнопка левее неё
        float x = Screen.width - (30f + 260f) * s - size * 0.6f;
        float y = Screen.safeArea.yMax - 32f * s;

        var go = new GameObject("SoundButton", typeof(RectTransform));
        go.transform.SetParent(canvasGo.transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.sizeDelta = Vector2.one * size;
        rt.position  = new Vector3(x, y, 0f);
        _muteIcon = go.AddComponent<UnityEngine.UI.Image>();
        _muteIcon.sprite = IsMuted ? _sOff : _sOn;
        var btn = go.AddComponent<UnityEngine.UI.Button>();
        var colors = btn.colors;
        colors.highlightedColor = new Color(0.95f, 0.95f, 0.95f, 1f);
        colors.pressedColor     = new Color(0.8f, 0.8f, 0.8f, 1f);
        btn.colors = colors;
        btn.onClick.AddListener(ToggleMute);
        _muteSize = size;
    }

    private float _muteSize;

    /// <summary>Держит кнопку вплотную левее фактического текста «Level N» (ширина текста зависит от номера).</summary>
    private void LateUpdate()
    {
        var label = GoalPanel.LevelLabel;
        if (_muteIcon == null || label == null || !label.isActiveAndEnabled || label.text.Length == 0) return;
        var b = label.textBounds;
        if (b.size.x <= 0f) return;
        var canvas = label.canvas;
        Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        Vector2 left = RectTransformUtility.WorldToScreenPoint(cam,
            label.rectTransform.TransformPoint(new Vector3(b.min.x, b.center.y, 0f)));
        var rt = _muteIcon.rectTransform;
        rt.position = new Vector3(left.x - _muteSize * 0.75f, rt.position.y, 0f);
    }

    private static Sprite LoadUiSprite(string path)
    {
        var tex = Resources.Load<Texture2D>(path);
        if (tex == null) { Debug.LogWarning($"[SoundManager] Нет картинки Resources/{path}"); return null; }
        tex.wrapMode = TextureWrapMode.Clamp;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), tex.width);
    }

    /// <summary>Громкость музыки 0..1 (для будущей настройки в меню).</summary>
    public void SetMusicVolume(float v) { _musicVolume = Mathf.Clamp01(v); if (_music != null) _music.volume = _musicVolume; }

    public void PlayBallPop()
    {
        if (_ballPopClip != null)
            _source.PlayOneShot(_ballPopClip, _ballPopVolume);
    }

    public void PlayPaint()
    {
        if (_paintClip != null)
            _source.PlayOneShot(_paintClip, _paintVolume);
    }

    public void PlayBirdFly()
    {
        if (_birdFlyClip != null)
            _source.PlayOneShot(_birdFlyClip, _birdFlyVolume);
    }

    public void PlayBoost(BoostType boostType)
    {
        AudioClip clip;
        float     volume;
        switch (boostType)
        {
            case BoostType.Bomb:           clip = _bombBoostClip;           volume = _bombBoostVolume;           break;
            case BoostType.PaintRow:       clip = _paintRowBoostClip;       volume = _paintRowBoostVolume;       break;
            case BoostType.PaintColumn:    clip = _paintColumnBoostClip;    volume = _paintColumnBoostVolume;    break;
            case BoostType.PaintSameColor: clip = _paintSameColorBoostClip; volume = _paintSameColorBoostVolume; break;
            case BoostType.PaintDiagonal:
                clip   = _paintDiagonalBoostClip != null ? _paintDiagonalBoostClip : _paintRowBoostClip;
                volume = _paintDiagonalBoostClip != null ? _paintDiagonalBoostVolume : _paintRowBoostVolume; break;
            case BoostType.PaintCross:
                clip   = _paintCrossBoostClip != null ? _paintCrossBoostClip : _paintColumnBoostClip;
                volume = _paintCrossBoostClip != null ? _paintCrossBoostVolume : _paintColumnBoostVolume; break;
            default: return;
        }
        if (clip != null)
            _source.PlayOneShot(clip, volume);
    }
}

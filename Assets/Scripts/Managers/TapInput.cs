using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using ETouch = UnityEngine.InputSystem.EnhancedTouch;

/// <summary>
/// Надёжные тапы. Опрос «touch.phase == Began» в Update теряет короткие касания: если палец коснулся
/// и отпустил между двумя кадрами (на Android по умолчанию 30 кадров/с — окно 33 мс), фазу Began
/// так и не увидеть. Здесь каждое касание ловится событием onFingerDown, поэтому ни одно не теряется.
/// Все читатели (игра, обучение) в одном кадре видят один и тот же список тапов этого кадра.
/// </summary>
public static class TapInput
{
    private static readonly List<(int frame, Vector2 pos)> _pending   = new List<(int, Vector2)>();
    private static readonly List<Vector2>                  _thisFrame = new List<Vector2>();
    private static int  _rolledFrame = -1;
    private static bool _enabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        ETouch.EnhancedTouchSupport.Enable();
        ETouch.Touch.onFingerDown += f => _pending.Add((Time.frameCount, f.screenPosition));
    }

    /// <summary>Тапы (касания и клики мышью), начавшиеся с прошлого кадра.</summary>
    public static IReadOnlyList<Vector2> Taps
    {
        get
        {
            Enable();
            if (_rolledFrame != Time.frameCount)
            {
                _rolledFrame = Time.frameCount;
                _thisFrame.Clear();
                foreach (var (frame, pos) in _pending)
                    if (Time.frameCount - frame <= 1) _thisFrame.Add(pos); // старые (никто не читал) — выкидываем
                _pending.Clear();
                // мышь — только в редакторе/на ПК (на телефоне касания уже пришли событиями)
                if (!Application.isMobilePlatform && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                    _thisFrame.Add(Mouse.current.position.ReadValue());
            }
            return _thisFrame;
        }
    }

    public static bool TryGetTap(out Vector2 pos)
    {
        var taps = Taps;
        if (taps.Count > 0) { pos = taps[0]; return true; }
        pos = default;
        return false;
    }
}

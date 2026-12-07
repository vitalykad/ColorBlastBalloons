// Централизованный доступ к локально сохранённому прогрессу уровней.
// Все ключи PlayerPrefs живут здесь — не дублируем их по всему проекту.

using UnityEngine;

public static class LevelProgress
{
    private const string KeyMaxUnlocked = "max_unlocked_level";
    private const string KeyStarsFormat = "level_{0}_stars";

    // ─────────────────────────────────────────
    // ЧТЕНИЕ
    // ─────────────────────────────────────────

    public static int MaxUnlocked  => PlayerPrefs.GetInt(KeyMaxUnlocked, 1);

    public static int GetStars(int levelNumber)
        => PlayerPrefs.GetInt(string.Format(KeyStarsFormat, levelNumber), 0);

    public static bool IsUnlocked(int levelNumber)
        => levelNumber <= MaxUnlocked;

    public static bool IsCompleted(int levelNumber)
        => GetStars(levelNumber) > 0;

    // ─────────────────────────────────────────
    // ЗАПИСЬ
    // ─────────────────────────────────────────

    /// <summary>
    /// Сохраняет результат уровня. Звёзды обновляются только если новый
    /// результат лучше предыдущего. Следующий уровень разблокируется автоматически.
    /// </summary>
    public static void SaveResult(int levelNumber, int stars)
    {
        int prevStars = GetStars(levelNumber);
        if (stars > prevStars)
            PlayerPrefs.SetInt(string.Format(KeyStarsFormat, levelNumber), stars);

        if (levelNumber >= MaxUnlocked)
            PlayerPrefs.SetInt(KeyMaxUnlocked, levelNumber + 1);

        PlayerPrefs.Save();
    }

    /// <summary>
    /// Сбрасывает весь прогресс (использовать только в отладке).
    /// </summary>
    public static void ResetAll(int totalLevels)
    {
        for (int i = 1; i <= totalLevels; i++)
            PlayerPrefs.DeleteKey(string.Format(KeyStarsFormat, i));

        PlayerPrefs.SetInt(KeyMaxUnlocked, 1);
        PlayerPrefs.Save();
    }
}

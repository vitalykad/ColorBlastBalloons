// Релизная сцена: копия GameScene с выключенными отладочными настройками.
// Меню PaintBalls:
//   • «Релиз: обновить сцену и поставить в сборку» — пересоздаёт GameScene_Release из GameScene
//     (все правки GameScene попадают в релиз), выключает отладку и делает её единственной сценой сборки;
//   • «Тест: поставить GameScene в сборку» — вернуть тестовую сцену в сборку.
// Править нужно GameScene; GameScene_Release не редактировать руками — она перезаписывается.

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ReleaseSceneTools
{
    private const string DevScene     = "Assets/GameScene.unity";
    private const string ReleaseScene = "Assets/GameScene_Release.unity";

    [MenuItem("PaintBalls/Релиз: обновить сцену и поставить в сборку")]
    public static void BuildReleaseScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // Копия файла поверх старой релизной сцены (GUID релизной сцены сохраняется)
        File.Copy(DevScene, ReleaseScene, overwrite: true);
        AssetDatabase.ImportAsset(ReleaseScene, ImportAssetOptions.ForceUpdate);

        var setup = EditorSceneManager.GetSceneManagerSetup();
        Scene scene = EditorSceneManager.OpenScene(ReleaseScene, OpenSceneMode.Additive);
        int changed = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var gm in root.GetComponentsInChildren<GameManager>(true))
            {
                var so = new SerializedObject(gm);
                changed += Set(so, "_debugForceLevel", false);  // нет стрелок переключения уровней, старт — с сохранённого прогресса
                changed += Set(so, "_debugTestLevel", 0);
                changed += Set(so, "_debugLog", false);
                changed += SetInt(so, "_levelNumber", 1);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var gr in root.GetComponentsInChildren<GridManager>(true))
            {
                var so = new SerializedObject(gr);
                changed += Set(so, "_debugLog", false);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        EditorSceneManager.SaveScene(scene);
        if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
        else EditorSceneManager.CloseScene(scene, true);

        SetBuildScenes(ReleaseScene);
        Debug.Log($"[ReleaseScene] {ReleaseScene} обновлена из {DevScene} (отладка выключена, полей изменено: {changed}) и стоит в сборке.");
        EditorUtility.DisplayDialog("Релизная сцена",
            "GameScene_Release обновлена из GameScene:\n• старт с первого уровня / с сохранённого прогресса\n• стрелки переключения уровней выключены\n• отладочные логи выключены\n\nВ сборке теперь только GameScene_Release.", "OK");
    }

    [MenuItem("PaintBalls/Тест: поставить GameScene в сборку")]
    public static void UseDevScene()
    {
        SetBuildScenes(DevScene);
        Debug.Log($"[ReleaseScene] В сборке тестовая сцена {DevScene}.");
    }

    private static void SetBuildScenes(string path)
    {
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(path, true) };
    }

    private static int Set(SerializedObject so, string name, bool value)
    {
        var p = so.FindProperty(name);
        if (p == null || p.boolValue == value) return 0;
        p.boolValue = value; return 1;
    }

    private static int Set(SerializedObject so, string name, int value) => SetInt(so, name, value);

    private static int SetInt(SerializedObject so, string name, int value)
    {
        var p = so.FindProperty(name);
        if (p == null || p.intValue == value) return 0;
        p.intValue = value; return 1;
    }
}

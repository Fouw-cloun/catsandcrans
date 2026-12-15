#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CatCooks.Food
{
    internal static class CatCooksKitchenPlay
    {
        private const string BootstrapPath = "Assets/Scenes/00_Bootstrap.unity";
        private const string PreviousStart = "CatCooks.KitchenTest.PreviousStartScene";

        [InitializeOnLoadMethod]
        private static void RegisterRestore()
        {
            EditorApplication.playModeStateChanged -= RestoreStartScene;
            EditorApplication.playModeStateChanged += RestoreStartScene;
        }

        [MenuItem("CatCooks/Диагностика/Запустить тест кухни без Steam", false, 123)]
        internal static void StartLocal()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            SceneAsset bootstrap = AssetDatabase.LoadAssetAtPath<SceneAsset>(BootstrapPath);
            if (bootstrap == null)
            {
                Debug.LogError("[Тест кухни] Не найдена сцена " + BootstrapPath);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SceneAsset previous = EditorSceneManager.playModeStartScene;
            SessionState.SetString(PreviousStart, previous != null ? AssetDatabase.GetAssetPath(previous) : "");
            SessionState.SetBool(SteamLobby.KitchenTestSessionKey, true);
            EditorSceneManager.playModeStartScene = bootstrap;
            EditorApplication.isPlaying = true;
        }

        private static void RestoreStartScene(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(SteamLobby.KitchenTestSessionKey, false)) return;
            string previous = SessionState.GetString(PreviousStart, "");
            EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous)
                ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
            SessionState.EraseString(PreviousStart);
            SessionState.EraseBool(SteamLobby.KitchenTestSessionKey);
        }
    }
}
#endif

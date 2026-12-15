using UnityEditor;
using UnityEditor.SceneManagement;

namespace ShadowDust.EditorTools
{
    /// <summary>
    /// 第一次打開專案時編輯器停在空白場景，這裡自動幫忙打開 ShadowCubes；之後就照編輯器記住的場景。
    /// 第一次打開時資源還在匯入，要等匯入結束、場景檔讀得到才開，不然會開失敗。
    /// </summary>
    [InitializeOnLoad]
    static class OpenStartScene
    {
        const string StartScene = "Assets/Scenes/ShadowCubes.unity";
        const string Key = "ShadowDust.OpenedStartScene";

        static OpenStartScene()
        {
            if (!SessionState.GetBool(Key, false)) EditorApplication.update += TryOpen;
        }

        static void TryOpen()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(StartScene) == null) return;
            EditorApplication.update -= TryOpen;
            SessionState.SetBool(Key, true);
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!string.IsNullOrEmpty(EditorSceneManager.GetActiveScene().path)) return;
            EditorSceneManager.OpenScene(StartScene);
        }
    }
}

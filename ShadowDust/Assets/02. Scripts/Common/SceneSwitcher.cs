using UnityEngine;
using UnityEngine.SceneManagement;

namespace ShadowDust
{
    /// <summary>Play 中按 F1 換到 3D 手影推方塊、F2 換到吹灰塵（兩個場景都要在 File > Build Profiles 的場景清單裡）。</summary>
    public class SceneSwitcher : MonoBehaviour
    {
        public const string ShadowCubesScene = "ShadowCubes";
        public const string DustBoxScene = "DustBox";

        static bool _argHandled;

        void Awake()
        {
            // 命令列 -scene 場景名稱：執行檔直接從那個場景開始（自動測試用），只在啟動時處理一次
            if (_argHandled) return;
            _argHandled = true;
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-scene") Load(args[i + 1]);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F1)) Load(ShadowCubesScene);
            if (Input.GetKeyDown(KeyCode.F2)) Load(DustBoxScene);
        }

        static void Load(string scene)
        {
            if (SceneManager.GetActiveScene().name != scene) SceneManager.LoadScene(scene);
        }
    }
}

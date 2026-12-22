using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using ShadowDust.ShadowCubes;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.Meta;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace ShadowDust.EditorTools
{
    /// <summary>
    /// Quest 3 版的設定與輸出。選單 ShadowDust 裡可以按，也可以用命令列 -executeMethod 執行。
    /// 需要 Unity 的 Android Build Support（含 SDK、NDK、OpenJDK）。
    /// </summary>
    public static class QuestBuild
    {
        const string Scene = "Assets/TestScenes/ShadowCubesQuest.unity";
        const string AppId = "com.shadowdust.handshadow";
        const string GameAppId = "com.shadowdust.jianxi"; // 《間隙》，跟手影原型分開裝，兩個可以同時在頭盔裡

        static readonly string[] Features =
        {
            MetaQuestFeature.featureId,
            HandTracking.featureId2, // XR Hands 的手部追蹤。舊的 featureId 跟微軟的手勢功能撞名，會開錯
            MetaOpenXRHandMeshData.featureId, // 頭盔原生的手模型
        };

        [MenuItem("ShadowDust/Quest：套用設定")]
        public static void Configure() => Configure(AppId);

        static void Configure(string appId)
        {
            // 沒裝模組時 OpenXR 不會建立 Android 的功能清單，也不會報錯，要先擋下來
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                throw new BuildFailedException("還沒裝 Android Build Support：Unity Hub → Installs → 6000.6.0f1 → Add modules → Android（SDK、NDK、OpenJDK 都要勾）");
            PlayerSettings.colorSpace = ColorSpace.Linear;
            UseNetFramework();
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.forceInternetPermission = true; // ArduinoLink 用 UDP 跟電腦上的中繼溝通
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)29;
            PlayerSettings.Android.targetSdkVersion = (AndroidSdkVersions)34;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });

            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget all) || all == null)
            {
                Directory.CreateDirectory("Assets/XR");
                all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(all, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, all, true);
            }
            if (!all.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                all.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            var manager = all.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android))
                throw new BuildFailedException("Android 加不上 OpenXR loader");

            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
            var microsoft = FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Android, MicrosoftHandInteraction.featureId);
            if (microsoft != null)
            {
                microsoft.enabled = false;
                EditorUtility.SetDirty(microsoft);
            }
            foreach (var id in Features)
            {
                var feature = FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Android, id);
                if (feature == null) throw new BuildFailedException($"找不到 OpenXR 功能 {id}，輸出的 APK 會沒有手部追蹤");
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
                Debug.Log($"[QuestBuild] 開啟 OpenXR 功能：{feature.name}（{feature.GetType().FullName}）");
            }
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(all);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// ArduinoSerial 用 System.IO.Ports 直接開 Arduino 的序列埠，只有 .NET Framework 才有。
        /// 編輯器是照目前平台（Android）的設定編譯，所以 Android 和 Windows 都要改。
        /// </summary>
        static void UseNetFramework()
        {
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Android, ApiCompatibilityLevel.NET_Unity_4_8);
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Unity_4_8);
        }

        /// <summary>
        /// 用 Quest Link 玩：Unity 在電腦上跑，畫面送到頭盔，Arduino 直接接電腦的序列埠（不用中繼）。
        /// 開 Windows 的 OpenXR 和手部追蹤；之後在編輯器按 Play，或輸出 Windows 執行檔，戴著接上 Link 的頭盔就能玩。
        /// 電腦上的 Meta Horizon Link 要設成 OpenXR runtime，並在設定 → Beta 打開「開發人員執行階段功能」，手部追蹤才會傳到電腦。
        /// </summary>
        [MenuItem("ShadowDust/Quest：套用 Link 設定（電腦跑、頭盔顯示）")]
        public static void ConfigureLink()
        {
            PlayerSettings.colorSpace = ColorSpace.Linear;
            UseNetFramework();

            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget all) || all == null)
                throw new BuildFailedException("找不到 XR 設定，先執行一次「Quest：套用設定」");
            if (!all.HasManagerSettingsForBuildTarget(BuildTargetGroup.Standalone))
                all.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Standalone);
            var general = all.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            general.InitManagerOnStart = true;
            var manager = all.ManagerSettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Standalone))
                throw new BuildFailedException("Windows 加不上 OpenXR loader");

            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            var microsoft = FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Standalone, MicrosoftHandInteraction.featureId);
            if (microsoft != null)
            {
                microsoft.enabled = false;
                EditorUtility.SetDirty(microsoft);
            }
            foreach (var id in new[] { HandTracking.featureId2, MetaOpenXRHandMeshData.featureId })
            {
                var feature = FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Standalone, id);
                if (feature == null)
                {
                    Debug.LogWarning($"[QuestBuild] Windows 沒有 OpenXR 功能 {id}");
                    continue;
                }
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
                Debug.Log($"[QuestBuild] Windows 開啟 OpenXR 功能：{feature.name}");
            }
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(all);
            AssetDatabase.SaveAssets();
            Debug.Log("[QuestBuild] Link 設定好了：戴上接著 Link 的頭盔，開 Assets/Quest/Scenes/00. MainMenu 按 Play");
        }

        [MenuItem("ShadowDust/Quest：輸出手影原型 APK")]
        public static void BuildApk()
        {
            PrepareCubesScene();
            Configure(AppId);
            Build(BuildTarget.Android, "Build/ShadowCubesQuest.apk", Scene);
        }

        /// <summary>手影原型的 Mac 執行檔，只給自動測試用（-questtest）。</summary>
        public static void BuildMacTest()
        {
            PrepareCubesScene();
            Build(BuildTarget.StandaloneOSX, "Build/QuestTest.app", Scene);
        }

        /// <summary>
        /// 手影原型頭盔裡沒有鍵盤：在右下角加「設定」（方塊重擺、暫停掉方塊、藏手、換光、燈回原位），提示改成說明這些。
        /// 已經有就只重接參照，可以重複執行。
        /// </summary>
        [MenuItem("ShadowDust/Quest：手影原型加上右下角設定")]
        public static void PrepareCubesScene()
        {
            var scene = EditorSceneManager.OpenScene(Scene, OpenSceneMode.Single);
            var menu = Object.FindAnyObjectByType<QuestCubesMenu>(FindObjectsInactive.Include);
            if (menu == null) menu = new GameObject("Quest Settings（右下角設定：方塊、手、燈）").AddComponent<QuestCubesMenu>();
            var projector = Object.FindAnyObjectByType<ShadowHandProjector>(FindObjectsInactive.Include);
            var sourceSwitch = Object.FindAnyObjectByType<ShadowSourceSwitch>(FindObjectsInactive.Include);
            var rig = Object.FindAnyObjectByType<QuestRig>(FindObjectsInactive.Include);
            menu.source = Object.FindAnyObjectByType<QuestHandSource>(FindObjectsInactive.Include);
            menu.head = rig != null && rig.head != null ? rig.head : Camera.main.transform;
            menu.panelMaterial = QuestScenes.MenuMaterial();
            menu.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            menu.buttonSize = new Vector2(0.09f, 0.03f); // 「開始掉方塊」五個字，比《間隙》的設定寬一點
            menu.spawner = Object.FindAnyObjectByType<ShadowCubeSpawner>(FindObjectsInactive.Include);
            menu.cubes = Object.FindAnyObjectByType<ShadowCubesHud>(FindObjectsInactive.Include);
            menu.sourceSwitch = sourceSwitch;
            menu.projector = projector;
            menu.spot = projector.spot;
            menu.parallelLight = sourceSwitch.silhouetteLight;

            var hint = Object.FindAnyObjectByType<QuestHint>(FindObjectsInactive.Include);
            if (hint != null) hint.help = "用手的影子推方塊\n雙手同時捏住拇指和食指，可以移動燈\n右下角「設定」：方塊重擺、暫停、藏手、換光";
            var test = Object.FindAnyObjectByType<QuestAutoTest>(FindObjectsInactive.Include);
            if (test != null) test.menu = menu;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[QuestBuild] 手影原型加上右下角設定：方塊重擺、暫停掉方塊、藏手、換光、燈回原位");
        }

        [MenuItem("ShadowDust/Quest：輸出《間隙》APK")]
        public static void BuildGameApk()
        {
            QuestScenes.Generate();
            Configure(GameAppId);
            Build(BuildTarget.Android, "Build/JianxiQuest.apk", QuestScenes.Paths);
        }

        /// <summary>《間隙》Quest 版的 Mac 執行檔，只給自動測試用（-questflowtest）。</summary>
        public static void BuildGameMacTest()
        {
            QuestScenes.Generate();
            Build(BuildTarget.StandaloneOSX, "Build/JianxiQuestTest.app", QuestScenes.Paths);
        }

        /// <summary>《間隙》Quest 版的 Windows 執行檔，只給自動測試用（-questflowtest）。要先在 Unity Hub 裝 Windows Build Support。</summary>
        [MenuItem("ShadowDust/Quest：輸出《間隙》Windows 測試版")]
        public static void BuildGameWindowsTest()
        {
            QuestScenes.Generate();
            Build(BuildTarget.StandaloneWindows64, "Build/JianxiQuestTest/ShadowDust.exe", QuestScenes.Paths);
        }

        static void Build(BuildTarget target, string path, params string[] scenes)
        {
            // OpenXR 的設定檔要在開始輸出前就存在，不然第一次輸出一定失敗
            FeatureHelpers.RefreshFeatures(BuildPipeline.GetBuildTargetGroup(target));
            AssetDatabase.SaveAssets();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                target = target,
                targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                locationPathName = path,
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"{target} 輸出失敗：{report.summary.totalErrors} 個錯誤");
            Debug.Log($"[QuestBuild] 輸出完成 {Path.GetFullPath(path)}（{report.summary.totalSize / 1048576f:0.0} MB）");
        }
    }

    /// <summary>APK 打包前檢查權限：一定要有手部追蹤與麥克風（Level003 對著頭盔吹氣吹霧），拿掉用不到的。</summary>
    class QuestManifest : IPostGenerateGradleAndroidProject
    {
        static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";
        static readonly string[] Unused =
        {
            "android.permission.MODIFY_AUDIO_SETTINGS",
            "android.permission.BLUETOOTH",
        };

        const string MicPermission = "android.permission.RECORD_AUDIO";

        public int callbackOrder => 100; // 排在 XR Hands（10）寫完之後

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var file = Path.Combine(path, "src/main/AndroidManifest.xml");
            var doc = XDocument.Load(file);
            var permissions = doc.Root.Elements("uses-permission").ToList();
            if (permissions.All(p => (string)p.Attribute(Android + "name") != "com.oculus.permission.HAND_TRACKING"))
                throw new BuildFailedException("APK 沒有手部追蹤權限，頭盔會抓不到手。檢查 OpenXR 的 Hand Tracking Subsystem 有沒有開");
            permissions.Where(p => Unused.Contains((string)p.Attribute(Android + "name"))).Remove();
            if (permissions.All(p => (string)p.Attribute(Android + "name") != MicPermission))
                doc.Root.AddFirst(new XElement("uses-permission", new XAttribute(Android + "name", MicPermission)));
            doc.Save(file);
        }
    }
}

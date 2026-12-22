using System.Collections.Generic;
using System.IO;
using System.Linq;
using ShadowDust;
using ShadowDust.ShadowCubes;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;

namespace ShadowDust.EditorTools
{
    /// <summary>
    /// 從遊戲場景（Build Profiles 裡勾選的場景）產生 Quest 版，存到 Assets/Quest/Scenes，檔名不變，LevelManager 不用改。
    /// 原本的場景不動。關卡改了以後重新按一次選單就好，Quest 版會整個重做，所以不要直接改 Quest/Scenes 裡的場景。
    ///
    /// 每個場景：相機放進頭盔架（QuestRig），拿掉鍵盤移動相機、F1/F2 換場景。
    /// 有手影的關卡：拿掉 MediaPipe 和鏡頭版的綁骨手，換成頭盔原生的手，關卡程式改接 QuestHandSource；
    /// 過關文字寫到牆上；Level003 對著頭盔麥克風吹氣吹霧、被觸手抓住幾秒後自動掙脫（頭盔裡沒有鍵盤）。
    /// 主選單和結局：舉起雙手開始遊戲、回到主選單。
    /// </summary>
    public static class QuestScenes
    {
        public const string Folder = "Assets/Quest/Scenes";
        const string SettingsPath = "Assets/ShadowCubes/Settings/ShadowCubesSettings.asset";
        const string SkinPath = "Assets/ShadowCubes/Materials/HandSkin.mat";

        /// <summary>Quest 版場景，順序跟 Build Profiles 一樣（第一個是主選單）。</summary>
        public static string[] Paths => SourceScenes().Select(ToQuest).ToArray();

        static IEnumerable<string> SourceScenes() =>
            EditorBuildSettings.scenes.Where(s => s.enabled && !s.path.StartsWith(Folder)).Select(s => s.path);

        static string ToQuest(string source) => Folder + "/" + Path.GetFileName(source);

        [MenuItem("ShadowDust/Quest：從遊戲場景產生 VR 場景")]
        public static void Generate()
        {
            if (EditorSceneManager.GetActiveScene().isDirty && !Application.isBatchMode
                && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Directory.CreateDirectory(Folder);
            bool first = true;
            foreach (var source in SourceScenes())
            {
                var path = ToQuest(source);
                AssetDatabase.DeleteAsset(path);
                if (!AssetDatabase.CopyAsset(source, path))
                    throw new System.Exception($"複製不了 {source}");
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Convert(path, first);
                first = false;
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[QuestScenes] 產生完成：{string.Join("、", Paths)}");
        }

        static T One<T>() where T : Object => Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
        static T[] All<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        static void Log(string path, string what) => Debug.Log($"[QuestScenes] {Path.GetFileNameWithoutExtension(path)}：{what}");

        const string QuestMicSettingsPath = "Assets/Quest/Settings/QuestMicSettings.asset";
        const string QuestFogShader = "ShadowDust/Wall Fog Quest";
        const string QuestFogMaterialPath = "Assets/Quest/Materials/WallFogQuest.mat";

        /// <summary>
        /// 頭盔麥克風用的吹氣設定：從 DustBox 的設定複製一份再改，DustBox 原檔不動。
        /// Quest 麥克風有降噪，安靜時會到 -100 dB 以下，所以噪音底的下限放到 -120，不然環境會一直卡在 -90、小口吹算不到；
        /// 長吹幾秒就把噪音底往上抬的保護放寬到 20 秒，免得一直吹反而越吹越弱。
        /// </summary>
        static ShadowDust.DustBox.DustBoxSettings QuestMicSettings()
        {
            var source = AssetDatabase.LoadAssetAtPath<ShadowDust.DustBox.DustBoxSettings>("Assets/DustBox/Settings/DustBoxSettings.asset");
            if (source == null) throw new System.Exception("找不到 Assets/DustBox/Settings/DustBoxSettings.asset，吹氣偵測要用");
            Directory.CreateDirectory(Path.GetDirectoryName(QuestMicSettingsPath));
            var s = AssetDatabase.LoadAssetAtPath<ShadowDust.DustBox.DustBoxSettings>(QuestMicSettingsPath);
            bool create = s == null;
            if (create) s = ScriptableObject.CreateInstance<ShadowDust.DustBox.DustBoxSettings>();
            EditorUtility.CopySerialized(source, s); // 每次都照 DustBox 最新的設定重抄，檔案（GUID）不變
            s.name = "QuestMicSettings";
            s.minFloorDb = -120f;
            s.onsetDb = 3f;
            s.loudAdaptAfter = 20f;
            if (create) AssetDatabase.CreateAsset(s, QuestMicSettingsPath);
            else EditorUtility.SetDirty(s);
            return s;
        }

        /// <summary>霧改用 Quest 版著色器（從吹氣點散開、吹的時候往外推），顏色和雜訊參數照原本的材質。原材質不動。</summary>
        static Material QuestFogMaterial(Material source)
        {
            var shader = Shader.Find(QuestFogShader);
            if (shader == null) throw new System.Exception($"找不到著色器 {QuestFogShader}");
            Directory.CreateDirectory(Path.GetDirectoryName(QuestFogMaterialPath));
            var m = AssetDatabase.LoadAssetAtPath<Material>(QuestFogMaterialPath);
            bool create = m == null;
            if (create) m = new Material(shader);
            if (source != null && source != m) m.CopyPropertiesFromMaterial(source); // 每次照原材質重抄，檔案（GUID）不變
            m.shader = shader;
            m.name = "WallFogQuest";
            if (create) AssetDatabase.CreateAsset(m, QuestFogMaterialPath);
            else EditorUtility.SetDirty(m);
            return m;
        }

        static void Convert(string path, bool isFirst)
        {
            var settings = AssetDatabase.LoadAssetAtPath<ShadowCubesSettings>(SettingsPath);
            var skin = AssetDatabase.LoadAssetAtPath<Material>(SkinPath);
            if (settings == null || skin == null) throw new System.Exception("找不到 ShadowCubesSettings 或 HandSkin 材質");

            var cam = Camera.main != null ? Camera.main : One<Camera>();
            if (cam == null) throw new System.Exception($"{path} 沒有相機");
            foreach (var c in cam.GetComponents<CameraController>()) Object.DestroyImmediate(c);
            foreach (var s in All<SceneSwitcher>()) Object.DestroyImmediate(s);

            var mediaPipe = One<MediaPipeHandSource>();
            bool shadowLevel = mediaPipe != null && One<ShadowHandProjector>() != null;

            // 頭盔架：相機就是頭，位置由 QuestRig 每幀照頭盔擺
            var rigGo = new GameObject("Quest Rig");
            var rig = rigGo.AddComponent<QuestRig>();
            rig.settings = settings;
            if (shadowLevel)
            {
                rigGo.transform.localScale = Vector3.one * settings.handScale;
                rigGo.transform.position = settings.questHeadPosition;
            }
            else
            {
                rig.customSpot = true;
                rig.headPosition = cam.transform.position;
                rig.headYaw = cam.transform.eulerAngles.y;
                rig.scale = 1f;
                rigGo.transform.SetPositionAndRotation(rig.headPosition, Quaternion.Euler(0f, rig.headYaw, 0f));
            }
            cam.transform.SetParent(rigGo.transform, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.localRotation = Quaternion.identity;
            cam.transform.localScale = Vector3.one;
            rig.head = cam.transform;
            rig.cubes = One<ShadowCubesHud>();
            rig.spawner = One<ShadowCubeSpawner>();

            var source = new GameObject("Quest Hand Source").AddComponent<QuestHandSource>();
            source.settings = settings;
            source.trackingSpace = rigGo.transform;
            new GameObject("Quest Fake Hands (沒有頭盔時重播)").AddComponent<QuestFakeHands>();

            var hands = new HandModel[2];
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject(i == 0 ? "Quest Native Hand L" : "Quest Native Hand R");
                go.transform.SetParent(rigGo.transform, false);
                var h = go.AddComponent<QuestNativeHand>();
                h.isLeft = i == 0;
                h.source = source;
                h.material = skin;
                hands[i] = h;
            }

            if (shadowLevel) ConvertShadowLevel(path, settings, mediaPipe, source, hands);
            else AddRaiseHands(path, cam, source);
            AddCutscene(path, cam, rig, source);
            AddSceneMenu(path, cam, source);

            if (isFirst) new GameObject("Quest Flow Test（-questflowtest 才動作）").AddComponent<QuestFlowTest>();
        }

        static void ConvertShadowLevel(string path, ShadowCubesSettings settings, MediaPipeHandSource mediaPipe, QuestHandSource source, HandModel[] hands)
        {
            // 鏡頭版的綁骨手換成頭盔原生的手
            var demo = One<LevelDemo>();
            foreach (var old in All<MediaPipeHandRig>())
            {
                if (demo != null && System.Array.IndexOf(demo.Hands, old) >= 0) continue; // 示範的手不接手部追蹤，留著
                Log(path, $"拿掉鏡頭版的手 {old.name}");
                Object.DestroyImmediate(old.gameObject);
            }
            var projector = One<ShadowHandProjector>();
            projector.hands = hands;
            if (demo == null) projector.spot.intensity = 1.5f; // Quest 版是 Linear 色彩，原本的 3 會過曝；示範場景的牆很暗，照原本的亮度
            EditorUtility.SetDirty(projector);

            // 原本接 MediaPipeHandSource 的欄位改接 QuestHandSource；只收 MediaPipe 的欄位（測試工具）清空並關掉
            foreach (var behaviour in All<MonoBehaviour>())
            {
                if (behaviour == null || behaviour is MediaPipeHandSource) continue;
                var so = new SerializedObject(behaviour);
                var p = so.GetIterator();
                bool changed = false, lost = false;
                while (p.Next(true))
                {
                    if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue != mediaPipe) continue;
                    p.objectReferenceValue = source;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    so.Update();
                    var now = so.FindProperty(p.propertyPath);
                    if (now.objectReferenceValue == source) { changed = true; continue; }
                    now.objectReferenceValue = null;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    lost = true;
                }
                if (changed) Log(path, $"{behaviour.GetType().Name}（{behaviour.name}）改接頭盔的手");
                if (lost && !(behaviour is ShadowCubesHud))
                {
                    behaviour.enabled = false;
                    Log(path, $"{behaviour.GetType().Name}（{behaviour.name}）只認 MediaPipe，關掉");
                }
            }

            foreach (var x in All<MediaPipePreview>()) Object.DestroyImmediate(x);
            foreach (var x in All<Shadow3DAutoTest>()) Object.DestroyImmediate(x);
            foreach (var x in All<MediaPipeBridgeProcess>()) Object.DestroyImmediate(x);
            foreach (var x in All<ShadowHandReceiver>()) x.enabled = false; // 只用它的牆面換算，不開網路埠
            foreach (var x in All<ShadowCubesHud>()) x.showOverlay = false;
            var mediaPipeGo = mediaPipe.gameObject;
            Object.DestroyImmediate(mediaPipe);
            if (mediaPipeGo.transform.childCount == 0 && mediaPipeGo.GetComponents<Component>().Length == 1)
                Object.DestroyImmediate(mediaPipeGo);

            // 示範不用玩家動手；拼圖關卡兩隻手都會捏，不放「雙手捏住移動燈」，免得抓拼圖時燈跑掉
            QuestLightGrab grab = null;
            if (One<PuzzleCube>() == null && demo == null)
            {
                grab = new GameObject("Quest Light Grab").AddComponent<QuestLightGrab>();
                grab.settings = settings;
                grab.source = source;
                grab.spot = projector.spot;
            }

            var hint = MakeText("Quest Hint", new Vector3(0f, 3.4f, -0.2f), Quaternion.identity, 0.07f, new Color(0.2f, 0.1f, 0.04f)).gameObject.AddComponent<QuestHint>();
            hint.source = source;
            hint.grab = grab;
            hint.text = hint.GetComponent<TextMesh>();
            hint.help = grab != null ? "雙手同時捏住拇指和食指，可以移動燈" : "";

            var message = MakeText("Quest Wall Message（過關文字）", new Vector3(0f, 0.6f, -0.3f), Quaternion.identity, 0.2f, new Color(0.1f, 0.05f, 0.02f)).gameObject.AddComponent<QuestWallMessage>();
            message.text = message.GetComponent<TextMesh>();
            message.completion = One<LevelCompletion>();
            message.level01 = One<Level01Controller>();

            // 示範場景：玩家只要看，不寫 PASS、不提示舉手；頭盔裡沒有 Esc，改成雙手舉到眼前跳過
            if (demo != null)
            {
                message.message = "";
                hint.gameObject.SetActive(false);
                foreach (var h in hands) h.gameObject.SetActive(false); // 玩家自己的手和手影都不顯示，才不會跟示範的手混在一起；跳過和設定按鈕直接讀手部追蹤，不受影響
                var so = new SerializedObject(demo);
                so.FindProperty("skipHint").stringValue = "";
                so.ApplyModifiedPropertiesWithoutUndo();

                var skip = MakeText("Quest Skip Demo（雙手舉起跳過）", new Vector3(0f, -4.2f, -0.3f), Quaternion.identity, 0.05f, new Color(0.95f, 0.8f, 0.5f, 0.7f));
                skip.font = demo.TextFont;
                skip.GetComponent<MeshRenderer>().sharedMaterial = skip.font.material;
                var raise = skip.gameObject.AddComponent<QuestRaiseHands>();
                raise.source = source;
                raise.head = Camera.main.transform;
                raise.text = skip;
                raise.action = QuestRaiseHands.Action.SkipDemo;
                raise.demo = demo;
                raise.prompt = "雙手舉到眼前，跳過";
                raise.holdSeconds = 2f;
                Log(path, "示範場景：雙手舉到眼前跳過");
            }

            var level03 = One<Level03Controller>();
            if (level03 != null)
            {
                var blow = level03.gameObject.AddComponent<QuestFogBlow>();
                blow.level = level03;
                blow.fog = One<FogController>();
                blow.hands = One<HandGestureDetector>();
                blow.hint = hint;
                blow.mic = level03.gameObject.AddComponent<ShadowDust.DustBox.MicBlowDetector>();
                blow.mic.settings = QuestMicSettings();
                blow.fogRenderer = new SerializedObject(blow.fog).FindProperty("fogRenderer").objectReferenceValue as Renderer;
                if (blow.fogRenderer == null) throw new System.Exception($"{path} 的 FogController 沒有 Fog Renderer");
                blow.fogRenderer.sharedMaterial = QuestFogMaterial(blow.fogRenderer.sharedMaterial);
                Log(path, "加上對著頭盔吹氣吹霧（麥克風強度直線對應，霧從頭對著的地方散開；沒權限時看到手自動吹）");
            }
            var attack = One<ShadowAttackController>();
            if (attack != null)
            {
                attack.gameObject.AddComponent<QuestAutoEscape>().attack = attack;
                Log(path, "加上被抓住自動掙脫");
            }
            if (One<MediaPipeHandSource>() != null) throw new System.Exception($"{path} 還有 MediaPipeHandSource");
        }

        static void AddRaiseHands(string path, Camera cam, QuestHandSource source)
        {
            var forward = Quaternion.Euler(0f, cam.transform.eulerAngles.y, 0f);
            var text = MakeText("Quest Raise Hands", cam.transform.position + forward * new Vector3(0f, 0f, 2.5f), forward, 0.03f, Color.white);
            var raise = text.gameObject.AddComponent<QuestRaiseHands>();
            raise.source = source;
            raise.head = cam.transform;
            raise.text = text;
            bool menu = One<LevelManager>() != null;
            raise.action = menu ? QuestRaiseHands.Action.StartGame : QuestRaiseHands.Action.ReturnToMainMenu;
            raise.prompt = menu ? "把雙手舉到眼前，開始遊戲" : "結束\n把雙手舉到眼前，回到開頭";
            raise.fallbackScene = menu ? "Level001" : "00. MainMenu";
            raise.menu = menu ? One<MainMenuController>() : null;
            if (raise.menu != null)
            {
                // 電腦版的標題是螢幕上的 UI，頭盔裡看不到，寫進牆上的提示
                var title = new SerializedObject(raise.menu).FindProperty("title").stringValue;
                if (!string.IsNullOrEmpty(title)) raise.prompt = title + "\n\n" + raise.prompt;
            }
            Log(path, !menu ? "舉起雙手回到主選單" : raise.menu != null ? "舉起雙手播開場，播完進第一關" : "舉起雙手開始遊戲");
        }

        /// <summary>
        /// 有 Cinemachine 運鏡的場景（主選單開場、Level001 醒來、Level002/003 的弧線轉場）：運鏡改搬一個看不見的位置，頭盔架跟著它走；
        /// 眼皮後製換成眼前的黑幕；雙手舉到眼前跳過。
        /// </summary>
        static void AddCutscene(string path, Camera cam, QuestRig rig, QuestHandSource source)
        {
            var brain = cam.GetComponent<CinemachineBrain>();
            if (brain == null) return;
            var shot = new GameObject("Quest Cutscene Shot（運鏡位置，看不見）").transform;
            shot.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            // 運鏡位置也放一個關著的相機：Cinemachine 的鏡頭設定和 Level01Intro 結束時「把相機搬回原位」都改套在它身上，不動到玩家的頭
            var shotCam = shot.gameObject.AddComponent<Camera>();
            shotCam.fieldOfView = cam.fieldOfView;
            shotCam.enabled = false;
            var cut = new GameObject("Quest Cutscene（頭盔架跟著運鏡）").AddComponent<QuestCutscene>();
            cut.rig = rig;
            cut.source = source;
            cut.brain = brain;
            cut.shot = shot;
            cut.faint = cam.GetComponent<FaintEffect>();
            cut.overlayMaterial = MenuMaterial();
            cut.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            // 關卡運鏡（Level001 醒來、Level002/003 的弧線轉場）都是 LevelCutscene
            var intro = One<LevelCutscene>();
            var menu = One<MainMenuController>();
            if (intro != null)
            {
                cut.skipTarget = intro;
                cut.skipMethod = "Skip";
                var so = new SerializedObject(intro);
                cut.director = so.FindProperty("director").objectReferenceValue as PlayableDirector;
                so.FindProperty("mainCamera").objectReferenceValue = shotCam;
                // 運鏡結束會把暫停清單裡的元件全部打開；被拿掉的、頭盔版關掉的（只認 MediaPipe）不能放回去
                var paused = so.FindProperty("pausedBehaviours");
                for (int i = paused.arraySize - 1; i >= 0; i--)
                {
                    var b = paused.GetArrayElementAtIndex(i).objectReferenceValue as Behaviour;
                    if (b != null && b.enabled) continue;
                    paused.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    paused.DeleteArrayElementAtIndex(i);
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else if (menu != null)
            {
                cut.skipTarget = menu;
                cut.skipMethod = "SkipOpening";
                cut.director = new SerializedObject(menu).FindProperty("opening").objectReferenceValue as PlayableDirector;
            }
            Log(path, $"運鏡改成頭盔架跟著走（{(cut.director != null ? cut.director.name : "沒有 Director")}），眼皮改成眼前黑幕，雙手舉起跳過");
        }

        const string MenuMaterialPath = "Assets/Quest/Materials/QuestSceneMenu.mat";

        /// <summary>右下角按鈕的底色材質（顏色由按鈕自己設），手影原型的設定也用這個。</summary>
        internal static Material MenuMaterial()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MenuMaterialPath);
            if (mat == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MenuMaterialPath));
                mat = new Material(Shader.Find("Sprites/Default")) { color = Color.white };
                AssetDatabase.CreateAsset(mat, MenuMaterialPath);
            }
            return mat;
        }

        /// <summary>視野右下角的小選單，可以直接跳到任何一個場景。順序照 Build Profiles：第一個是主選單，Ending 是結局，其他是關卡。</summary>
        static void AddSceneMenu(string path, Camera cam, QuestHandSource source)
        {
            var mat = MenuMaterial();
            var names = Paths.Select(Path.GetFileNameWithoutExtension).ToArray();
            var entries = new List<QuestSceneMenu.Entry>();
            int level = 0, stage = 0, tutorial = 0; // level 是 LevelManager 裡的順序，教學也算；stage、tutorial 只用來編號
            for (int i = 0; i < names.Length; i++)
            {
                var e = new QuestSceneMenu.Entry { scene = names[i] };
                if (i == 0) { e.kind = QuestSceneMenu.Kind.MainMenu; e.label = "主選單"; }
                else if (names[i] == "Ending") { e.kind = QuestSceneMenu.Kind.Ending; e.label = "結局"; }
                else
                {
                    e.kind = QuestSceneMenu.Kind.Level;
                    e.levelIndex = level++;
                    e.label = names[i].StartsWith("Tutorial")
                        ? "示範" + Numeral(tutorial++)
                        : "第" + Numeral(stage++) + "關";
                }
                entries.Add(e);
            }
            var menu = new GameObject("Quest Settings（右下角設定：靈敏度＋選場景）").AddComponent<QuestSceneMenu>();
            menu.source = source;
            menu.head = cam.transform;
            menu.panelMaterial = mat;
            menu.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            menu.entries = entries.ToArray();
            Log(path, "右下角加上設定：麥克風靈敏度、選場景 " + string.Join("、", entries.Select(e => e.label)));
        }

        static char Numeral(int index) => "一二三四五六七八九"[Mathf.Min(index, 8)];

        static TextMesh MakeText(string name, Vector3 position, Quaternion rotation, float size, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(position, rotation);
            var text = go.AddComponent<TextMesh>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().sharedMaterial = text.font.material;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 64;
            text.characterSize = size;
            text.color = color;
            return text;
        }
    }
}

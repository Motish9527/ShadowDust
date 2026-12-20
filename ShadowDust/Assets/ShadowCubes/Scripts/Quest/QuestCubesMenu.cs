using UnityEngine;
using UnityEngine.Rendering;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 手影推方塊的右下角「設定」，取代電腦版的鍵盤：
    ///   R 方塊重擺、F 暫停或繼續掉方塊、H 藏起手只看影子、V 換光（聚光燈／平行光）、燈回原位。
    ///   W/A/S/D/Q/E 移動燈改成雙手捏住一起移動（QuestLightGrab）。
    /// 電腦版的 C（鏡頭）、P（鏡頭預覽）、M（滑鼠模擬手）是給網路攝影機用的，頭盔的手部追蹤一直開著，不需要。
    /// </summary>
    public class QuestCubesMenu : QuestPokePanel
    {
        public ShadowCubeSpawner spawner;
        public ShadowCubesHud cubes;
        public ShadowSourceSwitch sourceSwitch;
        public ShadowHandProjector projector;
        [Tooltip("聚光燈：從一點照，手越靠近燈影子越大；可以用雙手捏住移動")]
        public Light spot;
        [Tooltip("平行光：垂直照牆，影子跟手一樣大")]
        public Light parallelLight;

        // 按鈕編號（由下往上）：0 設定開關、1 方塊重擺、2 暫停／繼續掉方塊、3 藏起／顯示手、4 換光、5 燈回原位
        public const int ResetIndex = 1, SpawnIndex = 2, HandIndex = 3, LightIndex = 4, HomeIndex = 5;

        public bool Parallel { get; private set; }
        public bool HandVisible { get; private set; } = true;

        private Vector3 home;

        private void Awake()
        {
            Allocate(HomeIndex + 1);
            Make(ToggleIndex, "設定", Vector2.zero, buttonSize);
            Make(ResetIndex, "方塊重擺", new Vector2(0f, Row), buttonSize);
            Make(SpawnIndex, "", new Vector2(0f, 2 * Row), buttonSize, "掉方塊");
            Make(HandIndex, "", new Vector2(0f, 3 * Row), buttonSize, "手");
            Make(LightIndex, "", new Vector2(0f, 4 * Row), buttonSize, "光");
            Make(HomeIndex, "燈回原位", new Vector2(0f, 5 * Row), buttonSize);
            ShowState();
            SetOpen(false);
        }

        private void Start()
        {
            if (spot != null) home = spot.transform.position;
        }

        protected override void WhileOpen() => ShowState();

        protected override void OnPress(int i)
        {
            switch (i)
            {
                case ResetIndex:
                    if (cubes != null) cubes.ResetBodies();
                    if (spawner != null) spawner.ClearSpawned();
                    Debug.Log("[QuestCubesMenu] 方塊重擺");
                    break;
                case SpawnIndex:
                    if (spawner != null) spawner.spawning = !spawner.spawning;
                    Debug.Log($"[QuestCubesMenu] 掉方塊 {(spawner != null && spawner.spawning ? "繼續" : "暫停")}");
                    break;
                case HandIndex:
                    SetHandVisible(!HandVisible);
                    break;
                case LightIndex:
                    SetParallel(!Parallel);
                    break;
                case HomeIndex:
                    if (spot != null) spot.transform.position = home;
                    Debug.Log("[QuestCubesMenu] 燈回原位");
                    break;
            }
            ShowState();
        }

        /// <summary>藏起手時手模型只投影子，自己看不到手，牆上照樣有手影、照樣推得動方塊。</summary>
        public void SetHandVisible(bool visible)
        {
            HandVisible = visible;
            if (sourceSwitch != null) sourceSwitch.handVisible = visible;
            var mode = visible ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            if (projector != null)
                foreach (var hm in projector.hands)
                    if (hm != null)
                        foreach (var r in hm.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            r.shadowCastingMode = mode;
            Debug.Log($"[QuestCubesMenu] 手 {(visible ? "顯示" : "藏起來")}");
        }

        /// <summary>換成平行光：關掉聚光燈、打開垂直照牆的平行光，碰撞用的影子也改成照平行光的方向算。</summary>
        public void SetParallel(bool on)
        {
            if (parallelLight == null) on = false;
            Parallel = on;
            if (spot != null) spot.enabled = !on;
            if (parallelLight != null) parallelLight.enabled = on;
            if (projector != null) projector.parallel = on ? parallelLight : null;
            Debug.Log($"[QuestCubesMenu] 光 {(on ? "平行光" : "聚光燈")}");
        }

        private void ShowState()
        {
            SetText(SpawnIndex, spawner != null && spawner.spawning ? "暫停掉方塊" : "開始掉方塊");
            SetText(HandIndex, HandVisible ? "藏起手" : "顯示手");
            SetText(LightIndex, Parallel ? "改聚光燈" : "改平行光");
        }

        private void SetText(int i, string s)
        {
            if (labels[i].text != s) labels[i].text = s;
        }
    }
}

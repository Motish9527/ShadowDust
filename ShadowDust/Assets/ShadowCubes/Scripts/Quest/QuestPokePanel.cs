using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Hands;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 頭盔裡的一排小按鈕：用食指尖往前戳。最下面一顆是「設定」開關，戳了往上展開其他按鈕，幾秒沒動自己收起來。
    /// 進場景時（和頭盔重新對位、重設視角時）放在當下視野的右下角，之後固定在房間裡，不跟著頭轉。
    /// 面板掛在頭盔架底下：主選單的運鏡每一格都在搬動頭盔架，面板跟著一起動，對玩家來說就是不動，才戳得到。
    /// 子類別決定有哪些按鈕、按了做什麼。
    /// </summary>
    public abstract class QuestPokePanel : MonoBehaviour
    {
        public QuestHandSource source;
        public Transform head;
        public Material panelMaterial;
        public Font font;

        [Tooltip("放的位置，相對進場景時的頭（真實公尺）：右、下、前")]
        public Vector3 offset = new Vector3(0.17f, -0.17f, 0.42f);
        public Vector2 buttonSize = new Vector2(0.075f, 0.03f);
        public float gap = 0.006f;
        [Tooltip("展開後幾秒沒動就收起來")]
        public float collapseAfter = 8f;

        public const int ToggleIndex = 0;

        protected static readonly Color Idle = new Color(0.08f, 0.06f, 0.05f, 0.72f);
        protected static readonly Color Current = new Color(0.45f, 0.3f, 0.12f, 0.85f);
        protected static readonly Color Pressed = new Color(0.9f, 0.6f, 0.2f, 0.95f);

        protected Transform[] buttons;
        protected Renderer[] backs;
        protected TextMesh[] labels;
        protected Vector2[] sizes;
        private readonly Vector3[] lastTip = new Vector3[3];
        private readonly bool[] hadTip = new bool[3];
        private bool open;
        private float idle;
        private float flash = -1f;
        private int flashIndex = -1;
        private bool placed;
        private QuestRig rig;
        private int alignments;

        public bool Open => open;
        public int Count => buttons == null ? 0 : buttons.Length;
        public Transform Button(int i) => buttons[i];
        public TextMesh Label(int i) => labels[i];
        public Renderer Back(int i) => backs[i];
        public int Placements { get; private set; }

        protected float Row => buttonSize.y + gap;

        /// <summary>按了之後做的事（設定開關以外的按鈕）。</summary>
        protected abstract void OnPress(int i);
        /// <summary>只顯示資訊、不能按的按鈕回傳 false。</summary>
        protected virtual bool IsPressable(int i) => true;
        /// <summary>正在換場景之類，暫時不收按鈕。</summary>
        protected virtual bool Blocked => false;
        /// <summary>用比較亮的底色標出目前狀態（例如目前所在的場景）。</summary>
        protected virtual bool IsCurrent(int i) => false;
        /// <summary>展開時每幀呼叫，用來更新字或音量條。</summary>
        protected virtual void WhileOpen() { }

        protected void Allocate(int n)
        {
            buttons = new Transform[n];
            backs = new Renderer[n];
            labels = new TextMesh[n];
            sizes = new Vector2[n];
        }

        protected void Make(int i, string label, Vector2 at, Vector2 size, string objectName = null)
        {
            var button = new GameObject("按鈕 " + (objectName ?? label)).transform;
            button.SetParent(transform, false);
            button.localPosition = at;

            var back = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(back.GetComponent<Collider>());
            back.name = "底";
            back.transform.SetParent(button, false);
            back.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = back.GetComponent<MeshRenderer>();
            r.sharedMaterial = panelMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;

            var textGo = new GameObject("字");
            textGo.transform.SetParent(button, false);
            textGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            var text = textGo.AddComponent<TextMesh>();
            text.font = font;
            var tr = textGo.GetComponent<MeshRenderer>();
            tr.sharedMaterial = font.material;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 64;
            text.characterSize = 0.0024f;
            text.color = Color.white;
            text.text = label;

            buttons[i] = button;
            backs[i] = r;
            labels[i] = text;
            sizes[i] = size;
        }

        protected virtual void LateUpdate()
        {
            if (head == null || buttons == null)
                return;
            // 頭盔重新對位（進場景 0.5 秒後、重設視角、運鏡結束）才重新放到視野右下角；運鏡中頭盔架一直在動，不能算
            if (!placed || (rig != null && rig.Alignments != alignments))
                Place();

            for (int h = 0; h < 2; h++)
            {
                var hand = source != null ? source.GetHand(h == 0) : null;
                if (hand == null) { hadTip[h] = false; continue; }
                Poke(h, hand.World(XRHandJointID.IndexTip));
            }

            if (open)
            {
                idle += Time.unscaledDeltaTime;
                if (idle > collapseAfter) SetOpen(false);
                WhileOpen();
            }
            if (flash >= 0f)
            {
                flash -= Time.unscaledDeltaTime;
                if (flash < 0f) { flashIndex = -1; Paint(); }
            }
        }

        /// <summary>放在現在視野的右下角（只看頭的水平方向，低頭也不會歪掉），面向眼睛，之後固定在房間裡。</summary>
        public void Place()
        {
            if (rig == null) rig = head.GetComponentInParent<QuestRig>();
            if (transform.parent != head.parent) transform.SetParent(head.parent, false);
            float s = head.lossyScale.x;
            transform.localScale = head.localScale; // 和頭同一層，大小跟頭一樣就是真實公尺
            Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(-head.up, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            Quaternion yaw = Quaternion.LookRotation(flat.normalized, Vector3.up);
            Vector3 target = head.position + yaw * (offset * s);
            transform.SetPositionAndRotation(target, Quaternion.LookRotation(target - head.position, Vector3.up));
            placed = true;
            Placements++;
            if (rig != null) alignments = rig.Alignments;
            for (int i = 0; i < hadTip.Length; i++) hadTip[i] = false; // 換位置後上一格的指尖位置不算數
        }

        /// <summary>
        /// 一隻指尖這一幀的位置。要從按鈕前面（頭這一側）往前穿過按鈕面才算按下，手從旁邊滑過去不算。
        /// id 0、1 是左右手，2 給測試用。按到了回傳按鈕編號，沒有就 -1。
        /// </summary>
        public int Poke(int id, Vector3 tipWorld)
        {
            Vector3 now = transform.InverseTransformPoint(tipWorld);
            Vector3 before = lastTip[id];
            bool had = hadTip[id];
            lastTip[id] = now;
            hadTip[id] = true;
            if (!had || Blocked || !(before.z < 0f && now.z >= 0f && now.z < 0.03f))
                return -1;

            for (int i = 0; i < buttons.Length; i++)
            {
                if (!IsPressable(i) || !buttons[i].gameObject.activeSelf) continue;
                Vector3 c = buttons[i].localPosition;
                if (Mathf.Abs(now.x - c.x) <= sizes[i].x * 0.5f && Mathf.Abs(now.y - c.y) <= sizes[i].y * 0.5f)
                {
                    Press(i);
                    return i;
                }
            }
            return -1;
        }

        /// <summary>0 = 展開或收起，其他交給子類別。</summary>
        public void Press(int i)
        {
            flashIndex = i;
            flash = 0.15f;
            idle = 0f;
            if (i == ToggleIndex) { SetOpen(!open); return; }
            OnPress(i);
            Paint();
        }

        protected void SetOpen(bool value)
        {
            open = value;
            idle = 0f;
            for (int i = 1; i < buttons.Length; i++) buttons[i].gameObject.SetActive(open);
            labels[ToggleIndex].text = open ? "收起" : "設定";
            Paint();
        }

        protected void Paint()
        {
            var block = new MaterialPropertyBlock();
            for (int i = 0; i < backs.Length; i++)
            {
                Color c = i == flashIndex ? Pressed : IsCurrent(i) ? Current : Idle;
                block.SetColor("_Color", c);
                backs[i].SetPropertyBlock(block);
            }
        }
    }
}

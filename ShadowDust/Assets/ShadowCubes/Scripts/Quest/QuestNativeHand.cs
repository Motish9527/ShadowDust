using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Meshing;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// Quest 原生的手。模型、骨架和權重都跟頭盔要（XR_FB_hand_tracking_mesh），每幀把 26 個關節的位置和方向直接套到骨頭上，不經過任何換算。
    /// 要放在追蹤空間（QuestRig）底下，才會跟著放大和對位。
    /// </summary>
    [DefaultExecutionOrder(-50)] // LateUpdate 要排在 ShadowHandProjector 前面，影子和手才是同一格
    public class QuestNativeHand : HandModel
    {
        public QuestHandSource source;
        public Material material;

        const float RetrySeconds = 0.5f; // 剛啟動時頭盔可能還沒準備好手模型

        public SkinnedMeshRenderer Renderer { get; private set; }
        public Transform[] Bones { get; private set; }
        float _retryAt;
        bool _warned;

        void Awake()
        {
            Bones = new Transform[XRHandJointID.EndMarker.ToIndex()];
            for (int i = 0; i < Bones.Length; i++)
            {
                Bones[i] = new GameObject(XRHandJointIDUtility.FromIndex(i).ToString()).transform;
                Bones[i].SetParent(transform, false);
            }
            Renderer = gameObject.AddComponent<SkinnedMeshRenderer>();
            Renderer.sharedMaterial = material;
            Renderer.updateWhenOffscreen = true; // 手在畫面外時影子還是要在牆上
            Renderer.enabled = false;
        }

        void LateUpdate()
        {
            var hand = source.GetHand(isLeft);
            if (hand != null && Renderer.sharedMesh == null && Time.time >= _retryAt && !TryLoadMesh())
                _retryAt = Time.time + RetrySeconds;

            Tracked = hand != null && Renderer.sharedMesh != null;
            Renderer.enabled = Tracked;
            if (!Tracked) return;
            for (int i = 0; i < Bones.Length; i++)
                Bones[i].SetLocalPositionAndRotation(hand.joints[i].position, hand.joints[i].rotation);
        }

        bool TryLoadMesh()
        {
            var query = new XRHandMeshDataQueryParams { allocator = Allocator.Temp };
            if (source.Subsystem.TryGetMeshData(out var result, ref query))
            {
                using (result)
                {
                    var data = isLeft ? result.leftHand : result.rightHand;
                    if (data.positions.IsCreated && data.indices.IsCreated && data.boneWeights.IsCreated)
                    {
                        Renderer.sharedMesh = Build(data);
                        Renderer.bones = Bones;
                        Renderer.rootBone = Bones[XRHandJointID.Wrist.ToIndex()];
                        return true;
                    }
                }
            }
            if (!_warned) Debug.LogWarning($"[QuestNativeHand] 頭盔還沒給{(isLeft ? "左手" : "右手")}模型，會繼續要");
            _warned = true;
            return false;
        }

        Mesh Build(XRHandMeshData data)
        {
            var mesh = new Mesh { name = isLeft ? "Quest Hand L" : "Quest Hand R" };
            mesh.SetVertices(data.positions);
            if (data.normals.IsCreated) mesh.SetNormals(data.normals);
            if (data.uvs.IsCreated) mesh.SetUVs(0, data.uvs);
            mesh.SetIndices(data.indices, MeshTopology.Triangles, 0);
            if (data.normals.IsCreated && OutwardRatio(mesh) < 0.5f) FlipWinding(mesh); // Quest 3 實機給的三角形順序跟 Unity 相反（12/20 量到朝外 0%）

            // 頭盔給的是每個關節在模型裡的姿勢，Unity 要的是反過來：從模型換到關節
            var bind = new Matrix4x4[Bones.Length];
            for (int i = 0; i < bind.Length; i++)
                bind[i] = data.TryGetJointBindPoseMatrix(out var joint, XRHandJointIDUtility.FromIndex(i)) ? joint.inverse : Matrix4x4.identity;
            mesh.bindposes = bind;

            var weights = new BoneWeight[data.positions.Length];
            for (int v = 0, at = 0; v < weights.Length; at += data.bonesPerVertex[v], v++)
                weights[v] = Pack(data.boneWeights, at, data.bonesPerVertex[v]);
            mesh.boneWeights = weights;
            mesh.RecalculateBounds();
            Debug.Log($"[QuestNativeHand] {mesh.name}：{Describe(mesh, data)}");
            return mesh;
        }

        /// <summary>取最多四根骨頭，由大到小排好、加起來是 1（Unity 的要求）。</summary>
        BoneWeight Pack(NativeArray<BoneWeight1> all, int start, int count)
        {
            System.Span<int> bone = stackalloc int[4];
            System.Span<float> weight = stackalloc float[4];
            float sum = 0f;
            for (int i = start; i < start + count; i++)
            {
                var w = all[i];
                if (w.weight <= 0f || w.boneIndex < 0 || w.boneIndex >= Bones.Length) continue;
                int at = 0;
                while (at < 4 && weight[at] >= w.weight) at++;
                if (at == 4) continue;
                for (int k = 3; k > at; k--) { bone[k] = bone[k - 1]; weight[k] = weight[k - 1]; }
                bone[at] = w.boneIndex;
                weight[at] = w.weight;
            }
            for (int k = 0; k < 4; k++) sum += weight[k];
            if (sum <= 0f) return new BoneWeight { weight0 = 1f }; // 沒有權重的頂點跟著手腕
            return new BoneWeight
            {
                boneIndex0 = bone[0], boneIndex1 = bone[1], boneIndex2 = bone[2], boneIndex3 = bone[3],
                weight0 = weight[0] / sum, weight1 = weight[1] / sum, weight2 = weight[2] / sum, weight3 = weight[3] / sum,
            };
        }

        /// <summary>三角形繞向跟頂點法線同一邊的比例；Unity 用順時針當正面。</summary>
        static float OutwardRatio(Mesh mesh)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            var t = mesh.triangles;
            if (n.Length != v.Length || t.Length == 0) return 1f;
            int outward = 0;
            for (int i = 0; i < t.Length; i += 3)
                if (Vector3.Dot(Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]), n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) > 0f) outward++;
            return outward / (t.Length / 3f);
        }

        static void FlipWinding(Mesh mesh)
        {
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            mesh.triangles = t;
            Debug.Log($"[QuestNativeHand] {mesh.name}：三角形順序反了，已翻正");
        }

        /// <summary>模型對不對的兩個數字，寫進紀錄：頂點離自己的關節多遠（應該幾公分內）、三角形朝外的比例（應該接近 100%）。</summary>
        static string Describe(Mesh mesh, XRHandMeshData data)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            var t = mesh.triangles;
            var w = mesh.boneWeights;
            var bind = mesh.bindposes;
            float far = 0f;
            for (int i = 0; i < v.Length; i++) far += bind[w[i].boneIndex0].MultiplyPoint3x4(v[i]).magnitude;
            int outward = 0;
            if (n.Length == v.Length)
                for (int i = 0; i < t.Length; i += 3)
                    if (Vector3.Dot(Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]), n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) > 0f) outward++;
            return $"{v.Length} 頂點、{t.Length / 3} 三角形，頂點離關節平均 {far / v.Length * 100f:0.0} 公分，朝外 {100f * outward / (t.Length / 3):0}%，大小 {mesh.bounds.size * 100f} 公分";
        }
    }
}

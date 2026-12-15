using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>用固定的手形輪廓合成一包資料（滑鼠模擬與自動測試用）。</summary>
    public static class ShadowSynth
    {
        // 從 mixkit 46762 影片實際去背的一幀取出：手掌中心為原點、手腕到中指根部長度為 1、y 往上
        static readonly float[] Outline =
        {
            -1.207f,0.669f,-1.2f,0.594f,-1.096f,0.431f,-0.691f,0.022f,-0.681f,-0.017f,-0.547f,-0.102f,0.867f,-0.102f,0.994f,0.196f,
            1.102f,0.293f,1.125f,0.352f,1.128f,0.427f,1.086f,0.47f,0.984f,0.486f,0.909f,0.46f,0.746f,0.323f,0.677f,0.186f,0.602f,0.091f,
            0.556f,0.098f,0.55f,0.153f,0.449f,0.006f,0.426f,0.235f,0.478f,0.284f,0.511f,0.359f,0.501f,0.545f,0.433f,0.649f,0.452f,0.819f,
            0.521f,0.914f,0.524f,1.198f,0.501f,1.397f,0.462f,1.489f,0.416f,1.512f,0.321f,1.472f,0.286f,1.414f,0.263f,1.286f,0.266f,0.976f,
            0.315f,0.885f,0.286f,0.623f,0.21f,0.564f,0.119f,0.535f,0.08f,0.591f,0.063f,0.813f,0.07f,0.885f,0.119f,0.979f,0.086f,1.123f,
            0.08f,1.404f,0.06f,1.538f,0.005f,1.658f,-0.103f,1.658f,-0.155f,1.554f,-0.142f,1.005f,-0.103f,0.969f,-0.097f,0.891f,-0.116f,0.819f,
            -0.09f,0.76f,-0.1f,0.721f,-0.142f,0.689f,-0.136f,0.581f,-0.159f,0.532f,-0.208f,0.542f,-0.27f,0.653f,-0.39f,0.963f,-0.508f,1.378f,
            -0.554f,1.414f,-0.616f,1.414f,-0.681f,1.332f,-0.661f,1.116f,-0.564f,0.708f,-0.459f,0.444f,-0.452f,0.378f,-0.482f,0.313f,-0.452f,0.225f,
            -0.554f,0.303f,-0.701f,0.369f,-0.854f,0.483f,-1.066f,0.689f,-1.155f,0.715f,
        };

        // 握拳時手指收起來：輪廓往手掌壓扁
        public static ShadowPacket MakePacket(ShadowHandReceiver r, Vector2 palmWorld, float grip, float handSize)
        {
            const float aspect = 16f / 9f;
            int n = Outline.Length / 2;
            var contour = new float[Outline.Length];
            float squash = Mathf.Lerp(1f, 0.55f, grip);
            for (int i = 0; i < n; i++)
            {
                float x = Outline[2 * i] * handSize;
                float y = Outline[2 * i + 1] * handSize;
                if (y > 0) y *= squash;
                var nrm = r.ToNormalized(palmWorld + new Vector2(x, y), aspect);
                contour[2 * i] = nrm.x;
                contour[2 * i + 1] = nrm.y;
            }
            var palmN = r.ToNormalized(palmWorld, aspect);
            return new ShadowPacket
            {
                t = Time.realtimeSinceStartupAsDouble,
                aspect = aspect,
                contours = contour,
                contourLens = new[] { n },
                matte = "synthetic",
                hands = new[]
                {
                    new ShadowHandData
                    {
                        handedness = "Right",
                        score = 1f,
                        palm = new[] { palmN.x, palmN.y },
                        pinchPt = new[] { palmN.x, palmN.y },
                        pinch = 0f,
                        fist = grip,
                        size = handSize / r.FrameSize(aspect).y,
                    },
                },
            };
        }
    }
}

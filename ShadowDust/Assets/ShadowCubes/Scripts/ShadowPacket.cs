using System;
using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// shadow_bridge.py 送來的一包資料。座標都是鏡像後的自拍視角，0 到 1，x 往右，y 往下。
    /// 欄位名稱要跟 Python 端的 JSON 一致（JsonUtility 依名稱對應）。
    /// </summary>
    [Serializable]
    public class ShadowPacket
    {
        public double t;
        public float aspect = 16f / 9f;
        public int mw;
        public int mh;
        public string mask;
        public float[] contours;
        public int[] contourLens;
        public ShadowHandData[] hands;
        public string matte;

        public static ShadowPacket Parse(string json)
        {
            var p = JsonUtility.FromJson<ShadowPacket>(json);
            if (p != null)
            {
                p.contours ??= Array.Empty<float>();
                p.contourLens ??= Array.Empty<int>();
                p.hands ??= Array.Empty<ShadowHandData>();
            }
            return p;
        }

        /// <summary>把 1 bit 遮罩解成 R8 貼圖的位元組（Unity 貼圖第 0 列在最下面，所以上下翻轉）。</summary>
        public bool DecodeMask(ref byte[] pixels)
        {
            if (string.IsNullOrEmpty(mask) || mw <= 0 || mh <= 0) return false;
            byte[] bits;
            try { bits = Convert.FromBase64String(mask); }
            catch (FormatException) { return false; }
            int n = mw * mh;
            if (bits.Length * 8 < n) return false;
            if (pixels == null || pixels.Length != n) pixels = new byte[n];
            for (int y = 0; y < mh; y++)
            {
                int dst = (mh - 1 - y) * mw;
                int src = y * mw;
                for (int x = 0; x < mw; x++)
                {
                    int i = src + x;
                    pixels[dst + x] = (bits[i >> 3] & (0x80 >> (i & 7))) != 0 ? (byte)255 : (byte)0;
                }
            }
            return true;
        }
    }

    [Serializable]
    public class ShadowHandData
    {
        public string handedness;
        public float score;
        public float[] palm;
        public float[] pinchPt;
        public float pinch;
        public float fist;
        public float size;
        public float[] lm;

        public Vector2 Palm => palm != null && palm.Length >= 2 ? new Vector2(palm[0], palm[1]) : new Vector2(0.5f, 0.5f);
        public Vector2 PinchPoint => pinchPt != null && pinchPt.Length >= 2 ? new Vector2(pinchPt[0], pinchPt[1]) : Palm;
        public float Grip => Mathf.Max(pinch, fist);
    }
}

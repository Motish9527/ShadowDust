using UnityEngine;

/// <summary>
/// 示範的手用的手勢：關節點順序同 MediaPipe（手腕、拇指 4 點、食指到小指各 4 點）。
/// 單位是手腕到中指根部的長度，以右手為準：x 往小指、y 往指尖、z 往掌心；左手把 x 反過來。
/// </summary>
public static class DemoHandShapes
{
    public const int JointCount = 21;
    public const int ThumbTip = 4;
    public const int IndexTip = 8;

    public static readonly Vector3[] Open =
    {
        new Vector3(0f, 0f, 0f),
        new Vector3(-0.28f, 0.22f, 0.08f), new Vector3(-0.55f, 0.48f, 0.14f), new Vector3(-0.78f, 0.70f, 0.16f), new Vector3(-0.96f, 0.88f, 0.16f),
        new Vector3(-0.27f, 0.97f, 0f), new Vector3(-0.36f, 1.43f, 0.03f), new Vector3(-0.41f, 1.70f, 0.05f), new Vector3(-0.44f, 1.94f, 0.07f),
        new Vector3(0f, 1f, 0f), new Vector3(-0.01f, 1.51f, 0.03f), new Vector3(-0.02f, 1.82f, 0.05f), new Vector3(-0.02f, 2.08f, 0.07f),
        new Vector3(0.22f, 0.93f, 0f), new Vector3(0.28f, 1.39f, 0.04f), new Vector3(0.31f, 1.67f, 0.07f), new Vector3(0.33f, 1.91f, 0.09f),
        new Vector3(0.42f, 0.80f, 0.02f), new Vector3(0.55f, 1.13f, 0.06f), new Vector3(0.62f, 1.33f, 0.09f), new Vector3(0.67f, 1.51f, 0.11f)
    };

    // 手指長度由模型決定，這裡的指節長度要跟模型差不多，指尖才會真的碰在一起
    public static readonly Vector3[] Pinched =
    {
        new Vector3(0f, 0f, 0f),
        new Vector3(-0.207f, 0.228f, 0.104f), new Vector3(-0.571f, 0.372f, 0.249f), new Vector3(-0.688f, 0.644f, 0.384f), new Vector3(-0.620f, 0.830f, 0.440f),
        new Vector3(-0.270f, 0.963f, 0.000f), new Vector3(-0.527f, 1.190f, 0.267f), new Vector3(-0.652f, 1.042f, 0.436f), new Vector3(-0.620f, 0.900f, 0.420f),
        new Vector3(0f, 1f, 0f), new Vector3(-0.02f, 1.49f, 0.10f), new Vector3(-0.03f, 1.78f, 0.18f), new Vector3(-0.03f, 2.02f, 0.26f),
        new Vector3(0.22f, 0.93f, 0f), new Vector3(0.29f, 1.38f, 0.09f), new Vector3(0.32f, 1.65f, 0.16f), new Vector3(0.34f, 1.88f, 0.22f),
        new Vector3(0.42f, 0.80f, 0.02f), new Vector3(0.56f, 1.12f, 0.09f), new Vector3(0.63f, 1.32f, 0.14f), new Vector3(0.68f, 1.49f, 0.18f)
    };

    /// <summary>只伸食指，其他手指握起來。</summary>
    public static readonly Vector3[] Pointing =
    {
        new Vector3(0f, 0f, 0f),
        new Vector3(-0.207f, 0.228f, 0.104f), new Vector3(-0.50f, 0.46f, 0.28f), new Vector3(-0.30f, 0.66f, 0.44f), new Vector3(-0.13f, 0.74f, 0.52f),
        new Vector3(-0.27f, 0.97f, 0f), new Vector3(-0.29f, 1.40f, 0.01f), new Vector3(-0.30f, 1.66f, 0.02f), new Vector3(-0.31f, 1.90f, 0.03f),
        new Vector3(0f, 1f, 0f), new Vector3(0f, 1.17f, 0.46f), new Vector3(0f, 0.915f, 0.61f), new Vector3(0f, 0.715f, 0.46f),
        new Vector3(0.22f, 0.93f, 0f), new Vector3(0.22f, 1.09f, 0.43f), new Vector3(0.21f, 0.85f, 0.57f), new Vector3(0.20f, 0.66f, 0.43f),
        new Vector3(0.42f, 0.80f, 0.02f), new Vector3(0.42f, 0.92f, 0.35f), new Vector3(0.41f, 0.74f, 0.455f), new Vector3(0.40f, 0.59f, 0.34f)
    };

    /// <summary>掌心：手腕、食指根、小指根的中間。</summary>
    public static Vector3 Palm(Vector3[] joints)
    {
        return (joints[0] + joints[5] + joints[17]) / 3f;
    }

    /// <summary>把手勢擺到世界座標，讓 anchor（手勢座標裡的一點）落在 position。</summary>
    public static void Place(
        Vector3[] shape, Vector3 anchor, bool isLeft, Vector3 position, Quaternion rotation, float size, Vector3[] result)
    {
        Vector3 wrist = position - rotation * Side(anchor, isLeft) * size;
        for (int i = 0; i < result.Length; i++)
            result[i] = wrist + rotation * Side(shape[i], isLeft) * size;
    }

    private static Vector3 Side(Vector3 point, bool isLeft)
    {
        return isLeft ? new Vector3(-point.x, point.y, point.z) : point;
    }
}

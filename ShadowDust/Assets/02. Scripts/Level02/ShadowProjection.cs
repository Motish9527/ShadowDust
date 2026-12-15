using UnityEngine;

/// <summary>
/// 把 3D 空間中的點從燈光位置投影到壁畫平面（z = planeZ），得到影子的位置。
/// </summary>
public static class ShadowProjection
{
    /// <param name="magnification">影子相對於實物的放大倍率</param>
    /// <returns>點在燈的後方，或光線碰不到平面時回傳 false</returns>
    public static bool TryProject(
        Vector3 lightPosition,
        Vector3 point,
        float planeZ,
        out Vector3 shadowPoint,
        out float magnification)
    {
        shadowPoint = default;
        magnification = 0f;

        Vector3 direction = point - lightPosition;
        if (Mathf.Abs(direction.z) < 0.0001f)
            return false;

        magnification = (planeZ - lightPosition.z) / direction.z;
        if (magnification <= 0f)
            return false;

        shadowPoint = lightPosition + direction * magnification;
        return true;
    }
}

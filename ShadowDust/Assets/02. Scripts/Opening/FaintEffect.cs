using UnityEngine;

/// <summary>
/// 昏倒的全螢幕效果（視線模糊 + 眼皮閉合）。掛在 Main Camera 上，
/// 兩個數值由 Timeline 的 Animation Track 控制，編輯器中拖曳時間軸也看得到。
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public class FaintEffect : MonoBehaviour
{
    [Range(0f, 1f), Tooltip("眼睛張開程度：1 = 全開，0 = 全黑")]
    public float eyeOpen = 1f;

    [Range(0f, 1f), Tooltip("視線模糊程度：0 = 清楚，1 = 最模糊")]
    public float blur;

    [SerializeField, Tooltip("ShadowDust/FaintEffect")]
    private Shader shader;

    private static readonly int EyeOpenId = Shader.PropertyToID("_EyeOpen");
    private static readonly int BlurId = Shader.PropertyToID("_Blur");

    private Material material;

    private void Reset()
    {
        shader = Shader.Find("ShadowDust/FaintEffect");
    }

    private void OnDisable()
    {
        if (material != null)
            DestroyImmediate(material);
    }

    private void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        if (shader == null || (eyeOpen >= 1f && blur <= 0f))
        {
            Graphics.Blit(source, destination);
            return;
        }

        if (material == null)
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };

        material.SetFloat(EyeOpenId, Mathf.Clamp01(eyeOpen));
        material.SetFloat(BlurId, Mathf.Clamp01(blur));
        Graphics.Blit(source, destination, material);
    }
}

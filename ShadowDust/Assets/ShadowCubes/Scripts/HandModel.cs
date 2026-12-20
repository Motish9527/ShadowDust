using UnityEngine;

namespace ShadowDust.ShadowCubes
{
    /// <summary>場景裡的一隻手模型。影子只需要知道是哪隻手、現在有沒有追蹤到；鏡頭版和 Quest 版各有自己的擺法。</summary>
    public abstract class HandModel : MonoBehaviour
    {
        public bool isLeft;

        public bool Tracked { get; protected set; }
    }
}

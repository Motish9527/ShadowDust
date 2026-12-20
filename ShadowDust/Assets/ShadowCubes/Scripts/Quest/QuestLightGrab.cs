using UnityEngine;
using UnityEngine.XR.Hands;

namespace ShadowDust.ShadowCubes
{
    /// <summary>
    /// 頭盔裡沒有鍵盤，改用手移動燈：兩隻手同時捏住拇指和食指，再一起移動，燈就跟著走。
    /// 只捏一隻手不會動，比手影時比較不會誤觸。範圍在 ShadowCubesSettings。
    /// </summary>
    public class QuestLightGrab : MonoBehaviour
    {
        public ShadowCubesSettings settings;
        public QuestHandSource source;
        public Light spot;

        public bool Grabbing { get; private set; }

        bool _pinchLeft, _pinchRight;
        float _held;
        Vector3 _last;

        void LateUpdate()
        {
            if (!spot.enabled) { Grabbing = false; _held = 0f; return; } // 換成平行光時聚光燈關著，捏住不移動
            var left = source.GetHand(true);
            var right = source.GetHand(false);
            _pinchLeft = IsPinching(left, _pinchLeft);
            _pinchRight = IsPinching(right, _pinchRight);
            if (!_pinchLeft || !_pinchRight)
            {
                Grabbing = false;
                _held = 0f;
                return;
            }

            var middle = (left.World(XRHandJointID.Wrist) + right.World(XRHandJointID.Wrist)) * 0.5f;
            _held += Time.deltaTime;
            if (Grabbing) Move((middle - _last) * settings.lightGrabGain);
            else if (_held >= settings.lightGrabDelay) Grabbing = true;
            _last = middle;
        }

        bool IsPinching(QuestHand hand, bool was)
        {
            if (hand == null) return false;
            float distance = Vector3.Distance(hand[XRHandJointID.ThumbTip].position, hand[XRHandJointID.IndexTip].position);
            return distance < (was ? settings.pinchEndDistance : settings.pinchStartDistance);
        }

        void Move(Vector3 delta)
        {
            var p = spot.transform.position + delta;
            p.x = Mathf.Clamp(p.x, -settings.lightXYLimit.x, settings.lightXYLimit.x);
            p.y = Mathf.Clamp(p.y, -settings.lightXYLimit.y, settings.lightXYLimit.y);
            p.z = Mathf.Clamp(p.z, settings.lightZRange.x, settings.lightZRange.y);
            spot.transform.position = p;
        }
    }
}

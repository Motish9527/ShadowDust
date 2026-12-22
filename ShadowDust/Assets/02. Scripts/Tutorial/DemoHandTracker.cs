using ShadowDust.ShadowCubes;
using UnityEngine;

/// <summary>示範的手假裝成手部追蹤：關卡的判定元件接這個，就會把示範的手當成玩家的手。</summary>
public class DemoHandTracker : HandTracker
{
    private class DemoPose : IHandPose
    {
        public Vector3[] Joints;

        public bool IsLeft { get; set; }
        public Vector3 Wrist => Joints[0];
        public Vector3 Palm => DemoHandShapes.Palm(Joints);
        public Vector3 Finger(int finger, int joint) => Joints[1 + finger * 4 + joint];
    }

    private readonly DemoPose left = new DemoPose { IsLeft = true };
    private readonly DemoPose right = new DemoPose { IsLeft = false };

    public override IHandPose GetPose(bool isLeft)
    {
        DemoPose pose = isLeft ? left : right;
        return pose.Joints != null ? pose : null;
    }

    /// <summary>更新一隻手的關節點；joints 給 null 表示看不到這隻手。</summary>
    public void SetHand(bool isLeft, Vector3[] joints)
    {
        (isLeft ? left : right).Joints = joints;
    }
}

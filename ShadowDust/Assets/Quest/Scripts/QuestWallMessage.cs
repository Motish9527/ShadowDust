using UnityEngine;

/// <summary>
/// 頭盔裡看不到 OnGUI 畫在螢幕上的字，過關文字改寫在牆上。只在 Quest 場景（QuestScenes 產生）裡用。
/// 過關不再顯示 PASS：message 不序列化、預設空字串，場景裡舊的 "PASS" 不會生效。
/// </summary>
public class QuestWallMessage : MonoBehaviour
{
    public TextMesh text;
    public LevelCompletion completion;
    public Level01Controller level01;
    [System.NonSerialized] public string message = "";

    private void Update()
    {
        bool done = (completion != null && completion.IsComplete) || (level01 != null && level01.IsComplete);
        string s = done ? message : "";
        if (text.text != s)
            text.text = s;
    }
}

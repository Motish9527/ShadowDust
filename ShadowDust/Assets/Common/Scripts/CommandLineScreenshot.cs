using System;
using System.Collections;
using UnityEngine;

namespace ShadowDust
{
    /// <summary>
    /// 驗證用：啟動參數帶 -screenshot 路徑 時，等 -screenshotdelay 秒（預設 4）截圖後結束程式。
    /// 平常執行不帶參數就什麼都不做。
    /// </summary>
    public class CommandLineScreenshot : MonoBehaviour
    {
        IEnumerator Start()
        {
            string path = null;
            float delay = 4f;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-screenshot") path = args[i + 1];
                if (args[i] == "-screenshotdelay") float.TryParse(args[i + 1], out delay);
            }
            if (path == null) yield break;

            yield return new WaitForSeconds(delay);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(path);
            yield return new WaitForSeconds(1f);
            Application.Quit();
        }
    }
}

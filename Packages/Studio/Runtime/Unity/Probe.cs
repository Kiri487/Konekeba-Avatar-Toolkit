using UnityEngine;
using System.IO;

namespace Studio
{
    public sealed class Probe : MonoBehaviour
    {
        readonly LiveClock clock = new LiveClock();
        Tracking tracking;
        Pattern pattern;
        bool smoke, externalSave, previousBackground;
        int width;
        string settings;
        public float Left => tracking?.Left ?? .3f;

        void OnEnable()
        {
            previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            tracking = new Tracking(clock);
            tracking.Start(new Synthetic());
            var go = new GameObject("Studio Output");
            go.transform.SetParent(transform, false);
            pattern = go.AddComponent<Pattern>();
            width = 512;
            if (Application.isEditor) return;
            var args = System.Environment.GetCommandLineArgs();
            smoke = System.Array.IndexOf(args, "-studioSmoke") >= 0;
            if (!smoke) return;
            externalSave = System.Array.IndexOf(args, "-studioExternalSave") >= 0;
            var legacy = Path.Combine(Path.GetDirectoryName(Application.dataPath), "studio-probe.txt");
            settings = externalSave ? legacy : Path.Combine(Application.persistentDataPath, "studio-probe.txt");
            width = ProbeSettings.Load(settings, legacy);
            Debug.Log("Studio smoke " + (externalSave ? "external" : "user"));
        }

        double restart;
        void LateUpdate()
        {
            if (clock.Now >= restart)
            {
                tracking.Start(new Synthetic());
                restart = clock.Now + 1;
            }
            tracking.Tick();
            pattern.Draw(width, Left);
            if (smoke && pattern.Frame == 120)
            {
                var half = pattern.Pixel(.5f,.5f);
                var clear = pattern.Pixel(.1f,.5f);
                var solid = pattern.Pixel(.3f,.5f);
                var edge = pattern.Pixel(.8f,.5f);
                bool ok = Mathf.Abs(half.a-.5f)<.005f && half.g>.99f && clear.a==0 &&
                          solid.r==1 && solid.a==1 && Mathf.Abs(edge.a-.5f)<.02f;
                Debug.Log($"Studio pixels ok={ok} width={width} half={half.a} edge={edge.a}");
                Debug.Log($"Studio frame={pattern.Frame} {pattern.Texture.graphicsFormat} " +
                    $"{QualitySettings.activeColorSpace} {SystemInfo.graphicsDeviceType} " +
                    $"background={Application.runInBackground} focused={Application.isFocused} " +
                    $"elapsed={clock.Now} mono={System.GC.GetTotalMemory(false)}");
                if (ok)
                {
                    Debug.Log("Studio config " + ProbeSettings.Encode(512));
                    if (!externalSave)
                    {
                        try
                        {
                            Directory.CreateDirectory(Application.persistentDataPath);
                            ProbeSettings.Save(settings, 512);
                            ok = ProbeSettings.Load(settings) == 512;
                            Debug.Log("Studio persisted " + ok);
                        }
                        catch (System.Exception error)
                        {
                            Debug.LogError(error);
                            ok = false;
                        }
                    }
                }
                Application.Quit(ok ? 0 : 1);
            }
        }

        void OnGUI()
        {
            if (!pattern || !pattern.Texture) return;
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height), pattern.Texture, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(10,10,220,30), $"Studio frame {pattern.Frame}");
        }

        void OnDisable()
        {
            Application.runInBackground = previousBackground;
            tracking.Stop();
            if (pattern) Destroy(pattern.gameObject);
        }
    }
}

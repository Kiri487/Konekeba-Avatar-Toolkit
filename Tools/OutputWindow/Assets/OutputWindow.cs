using System;
using System.Linq;
using Klak.Spout;
using Studio.Validation;
using UnityEngine;

// Shows the avatar sent by the Editor. OBS captures this window with transparency allowed.
public sealed class OutputWindow : MonoBehaviour
{
    const string Source = "Konekeba Output";
    [SerializeField] SpoutReceiver receiver;
    Material material;
    float next;
    bool connected, check;
    int second = -1;
    OutputView view;
    OutputViewLink link;
    int button = -1;
    Vector2 press, mouse;
    bool dragging, clicked;
    float lastClick;

    public void Bind(SpoutReceiver value)
    {
        receiver = value;
        receiver.sourceName = Source;
    }

    void Awake()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 1;
        material = new Material(Resources.Load<Shader>("OutputWindow"));
        check = Environment.GetCommandLineArgs().Contains("-check");
        view = JsonUtility.FromJson<OutputView>(PlayerPrefs.GetString("view", "{}"));
        if (!view.Valid()) view = OutputView.Default;
        // Test mode can send a fixed framing without touching the saved one.
        var args = Environment.GetCommandLineArgs();
        int test = Array.IndexOf(args, "-view");
        if (check && test >= 0) view = JsonUtility.FromJson<OutputView>(args[test + 1]);
        link = OutputViewLink.Create();
        // An open Editor session may already hold a newer framing.
        if (test < 0 && link.Poll(out var current)) view = current;
        else link.Write(view);
        if (PlayerPrefs.GetInt("sized") == 1) return;
        // Match the source one to one when the display has room for the title bar.
        bool full = Display.main.systemWidth > 1920 && Display.main.systemHeight > 1080;
        Screen.SetResolution(full ? 1920 : 1280, full ? 1080 : 720, FullScreenMode.Windowed);
        PlayerPrefs.SetInt("sized", 1);
    }

    float Fit(Texture texture) => Mathf.Min((float)Screen.width / texture.width, (float)Screen.height / texture.height);

    // Left turns, middle moves, wheel zooms and a middle double click resets, as in the Game View.
    void MoveCamera()
    {
        Vector2 point = Input.mousePosition;
        bool inside = Application.isFocused && new Rect(0, 0, Screen.width, Screen.height).Contains(point);
        var before = view;
        if (button >= 0 && !Input.GetMouseButton(button))
        {
            clicked = button == 2 && !dragging;
            if (clicked) lastClick = Time.unscaledTime;
            button = -1;
            Save();
        }
        for (int i = 0; i <= 2 && inside && button < 0; i += 2)
        {
            if (!Input.GetMouseButtonDown(i)) continue;
            if (i == 2 && clicked && Time.unscaledTime - lastClick <= .35f && (point - press).sqrMagnitude <= 25)
            {
                view = OutputView.Default;
                clicked = false;
                Save();
                break;
            }
            button = i;
            press = mouse = point;
            dragging = clicked = false;
        }
        if (button >= 0 && (dragging || (point - press).sqrMagnitude >= 9))
        {
            dragging = true;
            if (button == 0) view.Orbit(point - mouse);
            else
            {
                var texture = receiver.receivedTexture;
                view.Move(point - mouse, texture ? texture.height * Fit(texture) : Screen.height);
            }
            mouse = point;
        }
        if (inside && Input.mouseScrollDelta.y != 0)
        {
            view.Scroll(Input.mouseScrollDelta.y);
            clicked = false;
            Save();
        }
        if (!view.Equals(before)) link.Write(view);
    }

    void Save() => PlayerPrefs.SetString("view", JsonUtility.ToJson(view));

    void OnDestroy() => link?.Dispose();

    void Update()
    {
        if (link.Poll(out var shared))
        {
            view = shared;
            Save();
        }
        MoveCamera();
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + .25f;
        connected = SpoutManager.GetSourceNames().Contains(Source);
        // Drop the last picture when the sender stops, and open a new one when it returns.
        if (receiver.enabled != connected) receiver.enabled = connected;
    }

    void OnPostRender()
    {
        var texture = receiver.receivedTexture;
        bool shown = connected && texture;
        if (shown)
        {
            float fit = Fit(texture);
            float width = texture.width * fit, height = texture.height * fit;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            Graphics.DrawTexture(new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height), texture, material);
            GL.PopMatrix();
        }
        if (check) Report(shown);
    }

    // Test mode logs coverage only and never writes the picture to disk.
    void Report(bool shown)
    {
        if ((int)Time.realtimeSinceStartup == second) return;
        second = (int)Time.realtimeSinceStartup;
        var shot = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false, true);
        shot.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        var pixels = shot.GetPixels32();
        Destroy(shot);
        int solid = pixels.Count(p => p.a == 255), soft = pixels.Count(p => p.a > 0 && p.a < 255);
        int leak = pixels.Count(p => p.a == 0 && p.r + p.g + p.b > 0);
        Debug.Log($"OUTPUT t{second} {Screen.width}x{Screen.height} connected {shown} solid {solid} soft {soft} leak {leak}");
    }
}

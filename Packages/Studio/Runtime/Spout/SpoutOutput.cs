using System;
using Klak.Spout;
using UnityEngine;

namespace Studio.Validation
{
    // Optional transport to the output window. Compiles only when KlakSpout is installed.
    sealed class SpoutOutput : IDisposable
    {
        SpoutSender sender;
        SpoutResources resources;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => AvatarOutput.OpenSender = (host, texture) => new SpoutOutput(host, texture);

        SpoutOutput(GameObject host, RenderTexture texture)
        {
            var shader = Shader.Find("Hidden/Klak/Spout/Blit");
            if (!shader) throw new InvalidOperationException("Spout shader");
            resources = ScriptableObject.CreateInstance<SpoutResources>();
            resources.blitShader = shader;
            sender = host.AddComponent<SpoutSender>();
            sender.SetResources(resources);
            sender.spoutName = AvatarOutput.Name;
            sender.keepAlpha = true;
            sender.sourceTexture = texture;
            sender.captureMethod = CaptureMethod.Texture;
        }

        public void Dispose()
        {
            if (sender)
            {
                // Disabling releases the native sender at once. Destruction waits for the end of the frame.
                sender.enabled = false;
                UnityEngine.Object.Destroy(sender);
            }
            if (resources) UnityEngine.Object.Destroy(resources);
            sender = null;
            resources = null;
        }
    }
}

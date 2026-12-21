using System;
using System.IO;
using Footlong.PortCompat;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed class PingTrial
    {
        private long started;
        private bool sent, captured;

        public bool Done(PoseSession session, PingDisplay display, Vector3 eye, bool guest, long now)
        {
            if (started == 0) started = now;
            if (now - started > 20000) throw new TimeoutException("Ping verification timed out.");
            if (!sent && (guest || session.Pings.Count != 0))
            {
                var start = eye + Vector3.up + new Vector3(guest ? -1.45f : -.65f, 0, -1.1f);
                sent = display.Cast(guest ? PingKind.Danger : PingKind.Location, start, Vector3.down, now);
            }
            if (!captured && display.Markers.Count == 2 && session.Pings.Count == 2)
            {
                var points = new Vector3[2];
                foreach (var pair in session.Pings)
                {
                    var marker = display.Markers[pair.Key];
                    var p = pair.Value.Ping;
                    if (!marker.enabled || marker.bounds.size.sqrMagnitude <= 0 ||
                        !marker.sharedMaterial.shader.isSupported ||
                        (p.Kind == PingKind.Danger) != (guest == (pair.Key == session.LocalId)))
                        throw new InvalidOperationException("Wrong ping renderer or sender.");
                    points[(int)p.Kind] = new Vector3(p.X, p.Y, p.Z);
                }
                if ((points[0] - points[1]).sqrMagnitude < .1f)
                    throw new InvalidOperationException("Overlapping test pings.");
                Debug.Log($"[CoopTrial] Ping locations {points[0].ToString("F5")} {points[1].ToString("F5")}");
                Capture(display, (points[0] + points[1]) * .5f, now);
                captured = true;
            }
            if (!captured || session.Pings.Count != 0 || display.Markers.Count != 0) return false;
            if (now - started < WorldPing.Lifetime) throw new InvalidOperationException("Premature expiry.");
            Debug.Log("[CoopTrial] PASS both ping kinds rendered and expired");
            return true;
        }

        private static void Capture(PingDisplay display, Vector3 center, long now)
        {
            var camera = new GameObject("Ping test").AddComponent<Camera>();
            camera.enabled = false;
            var target = RenderTexture.GetTemporary(800, 500, 24);
            var old = RenderTexture.active;
            var image = new Texture2D(800, 500, TextureFormat.RGB24, false);
            try
            {
                var eye = center + new Vector3(0, 1.4f, .7f);
                camera.transform.position = eye;
                camera.transform.LookAt(center);
                camera.nearClipPlane = .05f;
                camera.fieldOfView = 40;
                camera.targetTexture = target;
                display.Render(eye, camera.transform.up, now);
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 800, 500), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(RecompPaths.PersistentDataPath, "pings.png"), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
                Object.Destroy(camera.gameObject);
            }
        }
    }
}

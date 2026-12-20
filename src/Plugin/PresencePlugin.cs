using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using BepInEx;
using Footlong;
using Footlong.PortCompat;
using UnityEngine;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace RetubedCoop
{
    [BepInPlugin("org.retubed.coop", "RETUBED Co-op", "0.1.0")]
    public sealed class PresencePlugin : BaseUnityPlugin
    {
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Dictionary<ulong, Transform[]> avatars = new Dictionary<ulong, Transform[]>();
        private readonly List<ulong> removed = new List<ulong>();
        private PoseSession session;
        private PoseSession simulated;
        private uint sequence;
        private long nextSend;
        private int sceneHandle;
        private bool smoke;
        private bool pair;
        private long pauseAt;
        private long resumeAt;
        private long resumedPackets;
        private bool sawDisconnect;
        private bool guest;
        private RemoteTarget probe;
        private Player player;
        private Material markerMaterial;

        private void Awake()
        {
            string key = Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION");
            if (string.IsNullOrEmpty(key)) return;
            try
            {
                string expected = Environment.GetEnvironmentVariable("RETUBED_COOP_DATA");
                if (!RecompPaths.Redirected || string.IsNullOrEmpty(expected) ||
                    !string.Equals(Path.GetFullPath(expected), Path.GetFullPath(RecompPaths.PersistentDataPath),
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Co-op requires isolated user data.");
                smoke = Environment.GetEnvironmentVariable("RETUBED_COOP_SMOKE") == "1";
                pair = smoke && Environment.GetEnvironmentVariable("RETUBED_COOP_PAIR") == "1";
                if (smoke)
                {
                    Application.runInBackground = true;
                    Application.targetFrameRate = 45;
                }
                var local = IPAddress.Parse(Environment.GetEnvironmentVariable("RETUBED_COOP_BIND"));
                string target = Environment.GetEnvironmentVariable("RETUBED_COOP_HOST");
                var host = string.IsNullOrEmpty(target) ? null : new IPEndPoint(IPAddress.Parse(target), 28761);
                guest = host != null;
                Guid id = Guid.Parse(key);
                uint room = RoomFingerprint();
                session = new PoseSession(id, room, new IPEndPoint(local, host == null ? 28761 : 0), host);
                if (smoke && !pair && host == null && IPAddress.IsLoopback(local))
                    simulated = new PoseSession(id, room, new IPEndPoint(local, 0), session.LocalEndpoint);
                clock.Start();
                Logger.LogInfo("Co-op ready with isolated data. Waiting for the Hub.");
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private static uint RoomFingerprint()
        {
            // Fixed Hub only. Build IDs protect the prototype against mismatched binaries.
            string identity = "Hub-v1/" + Application.unityVersion + "/" +
                typeof(Player).Assembly.ManifestModule.ModuleVersionId + "/" +
                typeof(PresencePlugin).Assembly.ManifestModule.ModuleVersionId;
            uint hash = 2166136261;
            foreach (char ch in identity) hash = unchecked((hash ^ ch) * 16777619);
            return hash;
        }

        private void LateUpdate()
        {
            if (session == null) return;
            try
            {
                long now = clock.ElapsedMilliseconds;
                if (smoke && now > (pair ? 180000 : 90000))
                    throw new TimeoutException("Hub smoke test timed out.");
                if (!player)
                {
                    if (sceneHandle != 0) { StopSession(); return; }
                    if (!UnityEngine.Object.FindFirstObjectByType<HubManager>()) return;
                    player = UnityEngine.Object.FindFirstObjectByType<Player>();
                    if (!player) return;
                    sceneHandle = SceneManager.GetActiveScene().handle;
                    Logger.LogInfo("Hub player found.");
                }
                if (sceneHandle != SceneManager.GetActiveScene().handle)
                {
                    StopSession();
                    return;
                }

                session.Pump(now);
                simulated?.Pump(now);
                if (now >= nextSend && player.Head && player.LeftInteractionHand && player.RightInteractionHand)
                {
                    Transform left = player.LeftInteractionHand.ControllerRefTransform();
                    Transform right = player.RightInteractionHand.ControllerRefTransform();
                    if (left && right)
                    {
                        var frame = new PoseFrame(sequence++, (uint)now, Capture(player.Head),
                            Capture(left), Capture(right));
                        if (!pair || !guest || !Paused(now)) session.Publish(frame);
                        if (simulated != null && !Paused(now))
                        {
                            simulated.Publish(new PoseFrame(frame.Sequence, frame.TimeMilliseconds,
                                Offset(frame.Head), Offset(frame.LeftHand), Offset(frame.RightHand)));
                        }
                        nextSend = now + 33;
                    }
                }
                Render();
                if (smoke && probe != null && probe.Writes >= 3 && avatars.Count == 1 && session.Accepted >= 20 &&
                    (pair || (simulated != null && simulated.Accepted >= 20)))
                {
                    if (pauseAt == 0)
                    {
                        pauseAt = now + 1000;
                        resumeAt = pauseAt + RemoteTrack.TimeoutMs + 900;
                    }
                    if (now < resumeAt + (guest ? 2500 : 1000)) return;
                    if (!guest && (!sawDisconnect || session.Accepted < resumedPackets + 10)) return;
                    if (!guest) Logger.LogInfo("PASS avatar expiry and recovery after interrupted tracking");
                    probe.VerifyFilter(player.AIEntity);
                    Logger.LogInfo("PASS native AI writer and opposing-team threat filter for both targets");
                    Logger.LogInfo(pair ? "PASS Hub capture with independent desktop peer" :
                        "PASS Hub capture, two-way loopback and avatar creation");
                    StopSession();
                    Application.Quit();
                }
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private bool Paused(long now) => pauseAt != 0 && now >= pauseAt && now < resumeAt;

        private static TrackedPose Offset(TrackedPose pose) =>
            new TrackedPose(pose.X + 1, pose.Y, pose.Z, pose.Qx, pose.Qy, pose.Qz, pose.Qw);

        private static TrackedPose Capture(Transform source)
        {
            Vector3 p = source.position;
            Quaternion q = source.rotation;
            return new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w);
        }

        private Transform Marker(string label, float diameter)
        {
            if (!markerMaterial)
            {
                // The port loads URP shaders from game bundles outside Shader.Find's registry.
                var shader = Array.Find(Resources.FindObjectsOfTypeAll<Shader>(),
                    candidate => candidate.name == "Universal Render Pipeline/Unlit" && candidate.isSupported);
                if (!shader || !shader.isSupported)
                    throw new InvalidOperationException("Hub marker shader unavailable.");
                markerMaterial = new Material(shader);
                markerMaterial.SetColor("_BaseColor", new Color(.05f, .8f, .95f));
            }
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.GetComponent<Renderer>().sharedMaterial = markerMaterial;
            marker.name = "Co-op " + label;
            marker.GetComponent<Collider>().enabled = false;
            var anchor = new GameObject(marker.name + " anchor").transform;
            marker.transform.SetParent(anchor, false);
            marker.transform.localScale = new Vector3(diameter, diameter, diameter * 1.25f);
            return anchor;
        }

        private static void Move(Transform marker, TrackedPose pose, float blend)
        {
            var position = new Vector3(pose.X, pose.Y, pose.Z);
            var rotation = new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw);
            if ((marker.position - position).sqrMagnitude > 4f) blend = 1;
            marker.SetPositionAndRotation(Vector3.Lerp(marker.position, position, blend),
                Quaternion.Slerp(marker.rotation, rotation, blend));
        }

        private void Render()
        {
            removed.Clear();
            foreach (var avatar in avatars)
                if (!session.Tracks.ContainsKey(avatar.Key)) removed.Add(avatar.Key);
            foreach (var id in removed) RemoveAvatar(id);
            if (smoke && removed.Count != 0)
            {
                sawDisconnect = true;
                resumedPackets = session.Accepted;
            }
            foreach (var entry in session.Tracks)
            {
                float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 20);
                if (!avatars.TryGetValue(entry.Key, out var markers))
                {
                    markers = new[] { Marker("head", .2f), Marker("left", .09f), Marker("right", .09f) };
                    avatars.Add(entry.Key, markers);
                    if (smoke) probe = new RemoteTarget(player.AIEntity, markers[0]);
                    blend = 1;
                    Logger.LogInfo("Remote tracking connected.");
                }
                PoseFrame frame = entry.Value.Latest;
                Move(markers[0], frame.Head, blend);
                Move(markers[1], frame.LeftHand, blend);
                Move(markers[2], frame.RightHand, blend);
            }
        }

        private void RemoveAvatar(ulong id)
        {
            probe?.Dispose();
            probe = null;
            foreach (var marker in avatars[id]) if (marker) Destroy(marker.gameObject);
            avatars.Remove(id);
            Logger.LogInfo("Remote tracking removed.");
        }

        private void Fail(Exception error)
        {
            Logger.LogError(error);
            StopSession();
            if (smoke) Application.Quit(1);
        }

        private void StopSession()
        {
            simulated?.Dispose();
            simulated = null;
            session?.Dispose();
            session = null;
            removed.Clear();
            removed.AddRange(avatars.Keys);
            foreach (var id in removed) RemoveAvatar(id);
            if (markerMaterial) Destroy(markerMaterial);
            markerMaterial = null;
        }

        private void OnDestroy() => StopSession();
    }
}

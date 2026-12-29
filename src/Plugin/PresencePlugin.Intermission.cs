using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The scoreboard between two levels, and the one at the end of a run. Everybody walks about and sees each other, with
    // everybody's scoreboard side by side, until the host goes on.
    public sealed partial class PresencePlugin
    {
        private sealed class Break
        {
            internal FacilityScoreboard Score;
            internal Canvas Canvas;
            internal Player Player;
            internal CombatItems Items;
            internal AvatarSource Look;
            internal ProximityVoice Voice;
            internal readonly Dictionary<ulong, Transform[]> Markers = new Dictionary<ulong, Transform[]>();
            internal readonly Dictionary<ulong, PlayerView> Views = new Dictionary<ulong, PlayerView>();
            internal readonly Dictionary<ulong, BoardCopy> Copies = new Dictionary<ulong, BoardCopy>();
            internal readonly List<Transform> Skipped = new List<Transform>();
            internal TextMeshPro Note;
            internal Vector3 From;
            internal bool Settled;
            internal long NextPose, NextBoard, Since, NextStep;
            internal bool Go, Final, Alone, HostLeft;
        }

        private sealed class BoardCopy
        {
            internal uint Hash;
            internal GameObject Root;
            internal TextMeshPro Name;
            internal int Place;
        }

        private Break rest;
        private bool restLeave;
        private static PresencePlugin restHost;
        private static bool restPatched;
        internal bool AtRest => rest != null;

        private static void PatchRest()
        {
            if (restPatched) return;
            restPatched = true;
            var patch = new Harmony("lionmanofgod.coop.intermission");
            patch.Patch(AccessTools.Method(typeof(FacilityScoreboard), nameof(FacilityScoreboard.ButtonContinue)),
                prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(RestContinue)));
            foreach (string name in new[] { nameof(FacilityScoreboard.ButtonQuitToMenu), nameof(FacilityScoreboard.ButtonExitToHub), nameof(FacilityScoreboard.ButtonRestartRun) })
                patch.Patch(AccessTools.Method(typeof(FacilityScoreboard), name), prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(RestLeave)));
        }

        private static bool RestContinue()
        {
            var at = restHost;
            if (!at || at.rest == null || at.rest.Go || at.restLeave || at.session == null) return true;
            if (!at.guest) at.session.StartCountdown(at.clock.ElapsedMilliseconds);
            else if (at.rest.Final && !at.session.HostRests) at.rest.Alone = true;
            else if (at.session.MayPull && at.session.Rest == PoseSession.RestStep.Wait) at.session.PullLever(new PoseSession.LeverPull(PoseSession.Lever.Continue, (uint)at.session.StageNumber));
            return false;
        }

        // Whoever goes home from here keeps the run as the game saves it. The others go on.
        private static bool RestLeave(System.Reflection.MethodBase __originalMethod)
        {
            var at = restHost;
            if (!at || at.rest == null || at.rest.Go || at.session == null || at.restLeave) return true;
            if (at.rest.Final)
            {
                // By way of the Hub: there the game puts away what they carried out.
                if (at.finalLeave) return false;
                at.finalLeave = true;
                if (__originalMethod.Name == nameof(FacilityScoreboard.ButtonQuitToMenu))
                    at.finalMenu = ((ExternalReference<SceneDef>)AccessTools.Field(typeof(FacilityScoreboard), "menuScene").GetValue(at.rest.Score)).GetAsset();
                at.session.DisconnectHub();
                at.Logger.LogInfo("[Rest] Left from the last scoreboard.");
                return false;
            }
            at.session.DisconnectHub();
            at.restLeave = true;
            at.Logger.LogInfo("[Rest] Left from the scoreboard.");
            return true;
        }

        // After the last scoreboard: leave the room once the Hub is open again, and then to the menu.
        private bool finalLeave;
        private SceneDef finalMenu;
        private void LeaveAfterRun()
        {
            if (!finalLeave) return;
            finalLeave = false;
            leaveAsked = true;
            if (finalMenu) StartCoroutine(ToMenu(finalMenu));
            finalMenu = null;
        }

        private System.Collections.IEnumerator ToMenu(SceneDef menu)
        {
            float end = Time.realtimeSinceStartup + 15;
            while (session != null && Time.realtimeSinceStartup < end) { leaveAsked = true; yield return null; }
            yield return new WaitForSecondsRealtime(1);
            if (session != null || FLSceneManager.IsLoadingNewScene || !Object.FindFirstObjectByType<HubManager>()) { Logger.LogWarning("[Rest] Stayed in the Hub."); yield break; }
            Debug.Log("[Rest] To the menu.");
            FLSceneManager.SceneTransitionAsync(menu, false, false);
        }

        // True once it is time for the next level.
        private bool TickRest(FacilityScoreboard score, long now)
        {
            if (rest == null) BeginRest(score, now);
            session.KeepResting(now);
            if (restLeave) return false;
            if (session.Server && !guest) ServerRests(score, now);
            if (restLeave) return false;
            if (rest.Final)
            {
                if (!rest.HostLeft && !finalLeave && session.HostRests && session.HostGone(now))
                {
                    rest.HostLeft = finalLeave = true;
                    Logger.LogWarning("[Rest] The host left the last scoreboard.");
                }
                // A host who never came. In a raid they may play on for a long time.
                if (guest && !session.Raid && !session.HostRests && now > rest.Since + 20000) rest.Alone = true;
                if (finalLeave || rest.Alone || session.Rest == PoseSession.RestStep.Go)
                {
                    rest.Go = true;
                    EndRest();
                    session.FinishResting(now);
                    Debug.Log("[Rest] Back to the Hub.");
                    return true;
                }
            }
            else if (session.HostGone(now))
            {
                restLeave = true;
                Logger.LogWarning("[Rest] The host left. Continue goes on alone.");
                return false;
            }
            if (session.Rest == PoseSession.RestStep.Go)
            {
                rest.Go = true;
                EndRest();
                session.FinishResting(now);
                Debug.Log("[Rest] Everybody goes on.");
                return true;
            }
            if (!rest.Player)
            {
                rest.Player = Object.FindFirstObjectByType<Player>();
                if (!rest.Player || !rest.Player.Head) { rest.Player = null; return false; }
                rest.From = rest.Player.Head.position;
                rest.Items = new CombatItems();
                rest.Look = new AvatarSource(rest.Player, rest.Items);
                session.RestoreAppearanceCounters(rest.Look.ResumeCounters);
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_VOICE") != "Off")
                {
                    rest.Voice = new ProximityVoice(session, rest.Markers, () => session.Server && !guest ? MicMode.Off : microphone.Value, () => microphoneDevice.Value, false, guest);
                    rest.Voice.SetFocused(appFocused);
                    rest.Voice.SetPaused(appPaused);
                }
                Debug.Log($"[Rest] At the scoreboard. Player {rest.From:F1}, board {rest.Canvas.transform.position:F1}, size {Vector3.Scale(((RectTransform)rest.Canvas.transform).rect.size, rest.Canvas.transform.lossyScale):F2}.");
            }
            session.AllowVoice = null;
            // Until the host is here too, nobody would hear it.
            bool told = !rest.Final || !guest || session.HostRests;
            if (told && now >= rest.NextPose)
            {
                rest.NextPose = now - rest.NextPose > 33 ? now + 33 : rest.NextPose + 33;
                var frame = new PoseFrame(unchecked(++sequence), (uint)now, Capture(rest.Player.Head),
                    Capture(rest.Player.LeftInteractionHand.transform), Capture(rest.Player.RightInteractionHand.transform));
                session.Publish(rest.Look.Mounts(frame));
                rest.Look.Publish(session, now, null, null);
            }
            if (told && now >= rest.NextBoard)
            {
                // The lines appear one after the other, for the others too.
                rest.NextBoard = now + 500;
                if (guest || !session.Server) session.ShowBoard(ReadBoard(rest));
            }
            if (!rest.Settled && now > rest.Since + 1000 && session.Tracks.Count > 0) Settle(score);
            if (rest.Settled)
            {
                ShowOthers();
                StepAside(now);
                Stroll(now);
            }
            ShowBoards();
            int left = session.CountdownLeft(now);
            if (rest.Final)
                rest.Note.text = left > 0 ? $"Back to the Hub in {left}" : guest && !session.HostRests ? session.Raid ? "The raid is still going. Wait here, or continue to your Hub" : "Waiting for the others" :
                    guest && !session.MayPull ? "Waiting for the host to continue" : session.Tracks.Count == 0 ? "" : "Continue takes everyone back to the Hub";
            else rest.Note.text = left > 0 ? $"Next level in {left}" : session.Tracks.Count == 0 ? "" :
                guest && !session.MayPull ? "Waiting for the host to continue" : "Continue starts the next level for everyone";
            if (rest.Voice != null)
            {
                try { rest.Voice.Update(rest.Player.Head, true, now, rest.Player.RightInteractionHand); }
                catch (Exception error)
                {
                    Logger.LogWarning("Voice unavailable. " + error.Message);
                    rest.Voice.Dispose();
                    rest.Voice = null;
                }
            }
            UpdateRestTrial(now);
            return false;
        }

        private void BeginRest(FacilityScoreboard score, long now)
        {
            PatchRest();
            restHost = this;
            rest = new Break { Score = score, Since = now, Canvas = (Canvas)AccessTools.Field(typeof(FacilityScoreboard), "canvas").GetValue(score) };
            foreach (string name in new[] { "buttonContinue", "buttonExitToHub", "buttonQuitToMenu", "buttonSaveAndQuitToMenu", "buttonRestartRun", "buttonTryAgain", "buttonPlayAgain", "loadoutCostRoot", "lootRoot", "leaderboards" })
            {
                object part = AccessTools.Field(typeof(FacilityScoreboard), name).GetValue(score);
                var place = part is GameObject thing && thing ? thing.transform : part is Component piece && piece ? piece.transform : null;
                if (place && place != rest.Canvas.transform) rest.Skipped.Add(place);
            }
            if (rest.Final = session.Returning)
                foreach (string name in new[] { "buttonContinue", "buttonSaveAndQuitToMenu", "buttonExitToHub", "buttonQuitToMenu", "buttonRestartRun", "buttonTryAgain", "buttonPlayAgain" })
                    if (AccessTools.Field(typeof(FacilityScoreboard), name).GetValue(score) is GameObject button && button) button.SetActive(name == "buttonContinue" || name == "buttonSaveAndQuitToMenu");
            rest.Note = Label(rest.Canvas.transform, .2f);
            rest.Note.fontSize = 1.2f;
        }

        private TextMeshPro Label(Transform board, float above)
        {
            var label = new GameObject("Co-op note").AddComponent<TextMeshPro>();
            label.font = ((TMP_Text)AccessTools.Field(typeof(FacilityScoreboard), "statsText").GetValue(rest.Score)).font;
            label.fontSize = 2;
            label.alignment = TextAlignmentOptions.Center;
            label.rectTransform.sizeDelta = new Vector2(6, .4f);
            var corners = new Vector3[4];
            ((RectTransform)board).GetWorldCorners(corners);
            label.transform.SetPositionAndRotation((corners[1] + corners[2]) / 2 + board.up * above, board.rotation);
            return label;
        }

        // Every part of the board by its place in the tree, which is the same for everybody.
        private static IEnumerable<(uint Place, Transform Part)> Parts(Transform board, List<Transform> skipped)
        {
            var open = new Stack<(uint, Transform)>();
            open.Push((2166136261, board));
            while (open.Count > 0)
            {
                var (place, part) = open.Pop();
                yield return (place, part);
                for (int i = 0; i < part.childCount; i++)
                {
                    var child = part.GetChild(i);
                    if (skipped == null || !skipped.Contains(child)) open.Push((unchecked((place ^ (uint)(i + 1)) * 16777619), child));
                }
            }
        }

        private static byte[] ReadBoard(Break rest)
        {
            var data = new MemoryStream();
            using (var writer = new BinaryWriter(data))
                foreach (var (place, part) in Parts(rest.Canvas.transform, rest.Skipped))
                {
                    var text = part.GetComponent<TMP_Text>();
                    writer.Write(place);
                    writer.Write((byte)((part.gameObject.activeSelf ? 1 : 0) | (text ? 2 : 0)));
                    if (!text) continue;
                    writer.Write(text.text ?? "");
                    writer.Write(text.maxVisibleLines);
                }
            return data.ToArray();
        }

        private void WriteBoard(BoardCopy copy, byte[] packed)
        {
            var parts = Parts(copy.Root.transform, null).ToDictionary(p => p.Place, p => p.Part);
            using (var reader = new BinaryReader(new MemoryStream(PoseSession.Unpack(packed))))
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    uint place = reader.ReadUInt32();
                    int kind = reader.ReadByte();
                    string words = (kind & 2) != 0 ? reader.ReadString() : null;
                    int lines = words == null ? 0 : reader.ReadInt32();
                    if (!parts.TryGetValue(place, out var part) || !part) continue;
                    if (part != copy.Root.transform) part.gameObject.SetActive((kind & 1) != 0);
                    if (words == null || !part.TryGetComponent<TMP_Text>(out var text)) continue;
                    text.text = words;
                    text.maxVisibleLines = lines;
                }
        }

        private BoardCopy CopyBoard(ulong id)
        {
            int place = 0;
            while (rest.Copies.Values.Any(c => c.Place == place)) place++;
            var copy = new BoardCopy { Place = place };
            var holder = new GameObject("Co-op scoreboard");
            holder.SetActive(false);
            var board = rest.Canvas.transform;
            var twin = Object.Instantiate(board.gameObject, holder.transform);
            // The same places in the tree go, so that the others keep theirs.
            foreach (var part in Matching(board, twin.transform)) part.gameObject.SetActive(false);
            foreach (var script in twin.GetComponentsInChildren<MonoBehaviour>(true))
                if (script && (!(script is UnityEngine.EventSystems.UIBehaviour) || script is Selectable || script.GetType().Name.EndsWith("Raycaster"))) Object.DestroyImmediate(script);
            foreach (var body in twin.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(body);
            foreach (var dust in twin.GetComponentsInChildren<ParticleSystem>(true)) dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            copy.Root = twin;
            // Side by side around where the players begin, alternately to the right and the left.
            var size = Vector3.Scale(((RectTransform)board).rect.size, board.lossyScale);
            var way = Vector3.ProjectOnPlane(board.position - rest.From, Vector3.up);
            float each = 2 * Mathf.Atan2(Mathf.Abs(size.x) / 2 + .85f, Mathf.Max(1, way.magnitude)) * Mathf.Rad2Deg;
            var turn = Quaternion.Euler(0, each * (place / 2 + 1) * (place % 2 == 0 ? 1 : -1), 0);
            twin.transform.SetPositionAndRotation(new Vector3(rest.From.x, board.position.y, rest.From.z) + turn * way, turn * board.rotation);
            twin.transform.localScale = board.lossyScale;
            holder.SetActive(true);
            copy.Name = Label(twin.transform, .12f);
            rest.Copies.Add(id, copy);
            return copy;
        }

        private IEnumerable<Transform> Matching(Transform board, Transform twin)
        {
            foreach (var part in rest.Skipped)
            {
                var way = new Stack<int>();
                var at = part;
                while (at && at != board) { way.Push(at.GetSiblingIndex()); at = at.parent; }
                if (at != board) continue;
                var same = twin;
                while (way.Count > 0) same = same.GetChild(way.Pop());
                yield return same;
            }
        }

        private void ShowBoards()
        {
            foreach (ulong id in rest.Copies.Keys.Where(id => !session.Tracks.ContainsKey(id)).ToArray())
            {
                Object.Destroy(rest.Copies[id].Root.transform.parent.gameObject);
                Object.Destroy(rest.Copies[id].Name.gameObject);
                rest.Copies.Remove(id);
            }
            foreach (var entry in session.Boards)
            {
                if (!entry.Value.Complete || !session.Tracks.ContainsKey(entry.Key)) continue;
                if (!rest.Copies.TryGetValue(entry.Key, out var copy)) copy = CopyBoard(entry.Key);
                copy.Name.text = session.NameOf(entry.Key) ?? "Player";
                if (copy.Hash == entry.Value.Hash) continue;
                copy.Hash = entry.Value.Hash;
                try { WriteBoard(copy, entry.Value.Data); }
                catch (Exception error) when (error is IOException || error is InvalidDataException) { Logger.LogWarning("[Rest] Unreadable scoreboard. " + error.Message); }
            }
        }

        private void ShowOthers()
        {
            foreach (ulong id in rest.Markers.Keys.Where(id => !session.Tracks.ContainsKey(id)).ToArray()) DropOther(id);
            float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 20);
            foreach (var entry in session.Tracks)
            {
                if (session.IsServer(entry.Key)) { if (rest.Markers.ContainsKey(entry.Key)) DropOther(entry.Key); continue; }
                float step = blend;
                if (!rest.Markers.TryGetValue(entry.Key, out var markers))
                {
                    rest.Markers.Add(entry.Key, markers = new[] { Marker("head", .2f), Marker("left", .09f), Marker("right", .09f) });
                    step = 1;
                }
                var frame = entry.Value.Latest;
                Move(markers[0], frame.Head, step);
                Move(markers[1], frame.LeftHand, step);
                Move(markers[2], frame.RightHand, step);
                if (!session.Looks.TryGetValue(entry.Key, out var look) || !look.Seen[0]) continue;
                if (!rest.Views.TryGetValue(entry.Key, out var view)) rest.Views.Add(entry.Key, view = new PlayerView(rest.Items, markers));
                view.Speech = rest.Voice?.Level(entry.Key) ?? 0;
                view.Wear(Clothes.For(entry.Key), Clothes.IsPlain(entry.Key), Clothes.IsHidden(entry.Key));
                view.Update(look, step, null);
                view.ShowTag(session.NameOf(entry.Key) ?? "Player", rest.Player.Head.position, NameTag.Squad);
            }
        }

        // The game keeps a lone player in the middle and turns the scoreboard to wherever they look.
        // With others here, everybody may walk, and the scoreboards stay where they are.
        private void Settle(FacilityScoreboard score)
        {
            foreach (var part in score.transform.root.GetComponentsInChildren<MonoBehaviour>())
                if (part is KeepPlayerCentered || part is RotateMenuCardinal) part.StopAllCoroutines();
            rest.From = rest.Player.Head.position;
            rest.Settled = true;
        }

        // The game puts everybody on the same spot. The first one stays, the others move over.
        private void StepAside(long now)
        {
            if (now < rest.NextStep || now > rest.Since + 15000 || rest.Markers.Count == 0) return;
            rest.NextStep = now + 1500;
            var here = rest.Player.Head.position;
            int before = rest.Markers.Count(m => m.Key < session.LocalId && Vector3.ProjectOnPlane(m.Value[0].position - here, Vector3.up).magnitude < .7f);
            if (before == 0) return;
            rest.Player.Playspace.position += rest.Canvas.transform.right * (1.1f * before);
        }

        // The game's player for this scene cannot walk: its motor is off. The stick moves the play space instead.
        private static readonly AccessTools.FieldRef<LocomotionController, Footlong.Input.XRHand> moveHand = AccessTools.FieldRefAccess<LocomotionController, Footlong.Input.XRHand>("moveHand");
        private Vector3 strollFrom;
        private void Stroll(long now)
        {
            var head = rest.Player.Head;
            var legs = rest.Player.LocomotionController;
            var hand = moveHand(legs);
            var stick = Footlong.Singleton<Footlong.Input>.I.GetAxis2D(Footlong.Input.XRKeyCode.Stick, hand);
            var facing = legs.stickOrientation == LocomotionController.StickOrientation.Hand ? rest.Player.GetHandTransform(hand) : head;
            var way = Quaternion.Euler(0, facing.eulerAngles.y, 0) * new Vector3(stick.x, 0, stick.y) * 2.5f;
            // The desktop trial has no stick.
            if (ownTrial != null && now > rest.Since + 8000 && now < rest.Since + 9500) way = -rest.Canvas.transform.forward * (guest ? .5f : 1);
            else if (ownTrial != null && now <= rest.Since + 8000) strollFrom = head.position;
            if (!(way.sqrMagnitude > .0025f)) return;
            var from = head.position;
            var to = from + way * Mathf.Min(Time.unscaledDeltaTime, .1f);
            var away = Vector3.ProjectOnPlane(to - rest.From, Vector3.up);
            to += Vector3.ClampMagnitude(away, 7) - away;
            rest.Player.Playspace.position += to - from;
        }

        private void DropOther(ulong id)
        {
            if (rest.Views.TryGetValue(id, out var view)) { view.Dispose(); rest.Views.Remove(id); }
            if (!rest.Markers.TryGetValue(id, out var markers)) return;
            foreach (var marker in markers) if (marker) Object.Destroy(marker.gameObject);
            rest.Markers.Remove(id);
        }

        private void EndRest()
        {
            if (rest == null) return;
            foreach (ulong id in rest.Markers.Keys.ToArray()) DropOther(id);
            foreach (var copy in rest.Copies.Values)
            {
                if (copy.Root) Object.Destroy(copy.Root.transform.parent.gameObject);
                if (copy.Name) Object.Destroy(copy.Name.gameObject);
            }
            if (rest.Note) Object.Destroy(rest.Note.gameObject);
            rest.Voice?.Dispose();
            rest = null;
        }

        // Desktop trial: one of the two saves and leaves at the scoreboard, the other goes on alone.
        private System.Collections.IEnumerator RestLeaveTrial(bool leaves, FacilityScoreboard score, int stage)
        {
            // Without a headset the new level restores into hands that never woke up.
            new HarmonyLib.Harmony("lionmanofgod.coop.trial").Patch(AccessTools.Method(typeof(Player), "RestoreHolding"), prefix: new HarmonyLib.HarmonyMethod(typeof(PresencePlugin), nameof(WakeHands)));
            yield return new WaitForSecondsRealtime(leaves ? 3 : 1);
            float end = Time.realtimeSinceStartup + 90;
            if (leaves)
            {
                score.ButtonQuitToMenu();
                while (session != null && Time.realtimeSinceStartup < end) yield return null;
                yield return new WaitForSecondsRealtime(12);
                Debug.Log($"[OwnTrial] {(session == null ? "PASS" : "FAIL")} {ownTrial} left alone, now in {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}.");
                yield return new WaitForSecondsRealtime(40);
            }
            else
            {
                while (session != null && session.Tracks.Count > 0 && !session.HostGone(clock.ElapsedMilliseconds) && Time.realtimeSinceStartup < end) yield return null;
                yield return new WaitForSecondsRealtime(.3f);
                bool alone = session == null || session.Tracks.Count == 0 || restLeave;
                if (score) score.ButtonContinue();
                Footlong.Facility level = null;
                while (Time.realtimeSinceStartup < end + 60 && !((level = Object.FindFirstObjectByType<Footlong.Facility>()) && Object.FindFirstObjectByType<Player>() && (session == null || session.Playing))) yield return new WaitForSecondsRealtime(1);
                yield return new WaitForSecondsRealtime(6);
                Debug.Log($"[OwnTrial] {(alone && level ? "PASS" : "FAIL")} {ownTrial} went on alone to stage {Footlong.Facility.Run?.currentStage.stage}, room {(session == null ? "closed" : "open")}, holds {Object.FindFirstObjectByType<Player>()?.RightInteractionHand.HoldingInteractable} and {Object.FindFirstObjectByType<Player>()?.LeftInteractionHand.HoldingInteractable}.");
            }
            FinishAloneTrial();
        }

        // Desktop trial: the host looks around for a while and presses Continue.
        private int restPictures;
        private void UpdateRestTrial(long now)
        {
            if (ownTrial == null || now < rest.Since + 14000) return;
            // At the end of a raid the other one may come much later.
            if (restPictures == 0 && session.Tracks.Count > 0 && rest.Copies.Count == session.Others && rest.Views.Count == session.Others && rest.Markers.Count > 0)
            {
                restPictures++;
                var other = rest.Markers.Values.First()[0];
                StashPanel.Capture(rest.From + (rest.From - rest.Canvas.transform.position).normalized * 1.5f, rest.Canvas.transform, "rest-board.png", 0, 2);
                if (rest.Copies.Count > 0) StashPanel.Capture(rest.From, rest.Copies.Values.First().Root.transform, "rest-copy.png", 0, 2);
                StashPanel.Capture(other.position + other.forward * 2.2f + Vector3.up * .2f, other, "rest-other.png", 0, 2);
                StashPanel.Capture(rest.From + Vector3.up * 1.2f - (rest.Canvas.transform.position - rest.From).normalized * 4, rest.Canvas.transform, "rest-room.png", 0, 2);
                float apart = Vector3.ProjectOnPlane(other.position - rest.Player.Head.position, Vector3.up).magnitude;
                bool good = apart > .7f && rest.Copies.Count == session.Others && rest.Views.Count == session.Others;
                Debug.Log($"[OwnTrial] {(good ? "PASS" : "FAIL")} {ownTrial} sees {rest.Views.Count} players and {rest.Copies.Count} scoreboards at the {(rest.Final ? "end" : "intermission")}, {apart:F1} m apart.");
                float strolled = Vector3.ProjectOnPlane(rest.Player.Head.position - strollFrom, Vector3.up).magnitude;
                Debug.Log($"[OwnTrial] {(strolled > .4f ? "PASS" : "FAIL")} {ownTrial} walked {strolled:F1} m at the scoreboard, now at {rest.Player.Head.position:F1}.");
            }
            string leaver = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RESTLEAVE");
            if (!string.IsNullOrEmpty(leaver) && restPictures > 0)
            {
                if (restPictures == 1) { restPictures = 3; StartCoroutine(RestLeaveTrial(leaver == (guest ? "guest" : "host"), rest.Score, session.StageNumber)); }
                return;
            }
            if (!guest && now > rest.Since + 20000 && session.Rest == PoseSession.RestStep.Wait) rest.Score.ButtonContinue();
            // Three players: who is out of the raid does not wait for the others.
            if (guest && trioStarted && rest.Final && !rest.Alone && !session.HostRests) rest.Score.ButtonContinue();
            if (session.Rest == PoseSession.RestStep.Count && restPictures == 1)
            {
                restPictures++;
                Debug.Log($"[OwnTrial] PASS {ownTrial} counts down from {session.CountdownLeft(now)}: {rest.Note.text}. Boards: {string.Join(" | ", rest.Copies.Values.Select(c => System.Text.RegularExpressions.Regex.Replace(string.Join(" ", c.Root.GetComponentsInChildren<TMPro.TMP_Text>().Select(t => t.text)), "\\s+", " ")))}");
            }
        }
    }
}

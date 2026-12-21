using System;
using System.Linq;
using Footlong;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed class StashPanel : IDisposable
    {
        private readonly PoseSession session;
        private readonly CombatItems catalog;
        private readonly bool trial, guest;
        private uint trialItem;
        private bool hidden, releaseTrialGrip;
        public bool Verified { get; private set; }

        private TrackedPose trialHand;
        public PoseFrame Reach(PoseFrame frame)
        {
            // A deposited item retires its grip until the player releases the controller.
            if (releaseTrialGrip)
            {
                releaseTrialGrip = false;
                return shared.Request(frame, false, false);
            }
            if (trialItem == 0 || (hidden && !Verified)) return frame;
            var target = shared.States().FirstOrDefault(x => x.Id == trialItem);
            if (target.Id == 0) return frame;
            // Once gripped, the gun follows the controller with a native grip offset.
            // Feeding the gun pose back into the hand would add that offset every frame.
            if (target.Owner != session.LocalId || !trialHand.IsValid) trialHand = target.Pose;
            var p = trialHand;
            var head = new TrackedPose(p.X, p.Y + .25f, p.Z, 0, 0, 0, 1);
            return shared.Request(new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, p, p), false, true);
        }
        private RectTransform panel;
        private readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[11];
        private readonly Image[] backgrounds = new Image[11];
        private readonly Color normal = new Color(.09f, .16f, .22f);
        private readonly Color active = new Color(.02f, .42f, .35f);
        private readonly SharedItems shared;
        private bool pressed, trialDrawn, trialLogged;
        private long depositSince;
        private Grip depositing;
        private long trialAt, reportGripAt;
        private int hover = -1;

        public StashPanel(PoseSession session, CombatItems catalog, SharedItems shared, bool trial, bool guest)
        {
            this.session = session;
            this.catalog = catalog;
            this.shared = shared;
            this.trial = trial;
            this.guest = guest;
        }

        private void Label(int i, float x, float y, float width, string text)
        {
            var row = new GameObject("Row " + i, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)row.transform;
            rect.SetParent(panel, false);
            rect.sizeDelta = new Vector2(width, 48);
            rect.anchoredPosition = new Vector2(x, y);
            backgrounds[i] = row.GetComponent<Image>();
            backgrounds[i].color = normal;
            var label = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var t = labels[i] = label.GetComponent<TextMeshProUGUI>();
            t.rectTransform.SetParent(rect, false);
            t.rectTransform.sizeDelta = new Vector2(width - 14, 46);
            t.alignment = TextAlignmentOptions.Center;
            t.enableAutoSizing = true;
            t.fontSizeMin = 12;
            t.fontSizeMax = 23;
            t.richText = false;
            t.text = text;
        }

        private void Create()
        {
            var root = new GameObject("Private campaign stash", typeof(RectTransform), typeof(Canvas), typeof(Image));
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.GetComponent<Image>().color = new Color(.025f, .048f, .069f);
            panel = (RectTransform)root.transform;
            int rows = PoseSession.Rows;
            float height = 174 + 54 * rows;
            float top = height / 2 - 35;
            panel.sizeDelta = new Vector2(510, height);
            panel.localScale = Vector3.one * .0008f;
            for (int i = 0; i < PoseSession.Rows; i++)
            {
                Label(i, 0, top - 56 - 54 * i, 486, "");
                backgrounds[i].gameObject.SetActive(i < rows);
            }
            Label(PoseSession.Previous, -165, -top, 156, "Previous");
            Label(PoseSession.Next, 0, -top, 156, "Next");
            Label(PoseSession.Deposit, 165, -top, 156, "Store");
            Label(9, 0, top, 486, "");
            Label(10, 0, -top + 52, 486, "Touch a row and squeeze the right trigger");
            backgrounds[10].color = Color.clear;
            labels[10].fontSizeMax = 18;
        }

        internal static void Capture(Vector3 eye, Transform panel, string filename, int mask = 0)
        {
            var camera = new GameObject("Trial panel view").AddComponent<Camera>();
            camera.enabled = false;
            var texture = RenderTexture.GetTemporary(640, 540, 24);
            var previous = RenderTexture.active;
            var frame = new Texture2D(640, 540, TextureFormat.RGB24, false);
            try
            {
                camera.nearClipPlane = .04f;
                camera.fieldOfView = 48;
                camera.targetTexture = texture;
                camera.transform.position = eye;
                camera.transform.LookAt(panel.position);
                if (mask != 0)
                {
                    camera.cullingMask = mask;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = new Color(.16f,.21f,.27f);
                }
                else if (Camera.main) camera.cullingMask = Camera.main.cullingMask;
                camera.Render();
                RenderTexture.active = texture;
                frame.ReadPixels(new Rect(0, 0, 640, 540), 0, 0);
                frame.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(
                    Footlong.PortCompat.RecompPaths.PersistentDataPath, filename), frame.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(texture);
                Object.Destroy(frame);
                Object.Destroy(camera.gameObject);
            }
        }

        private void Select(Vector3 tip, bool trigger, long now)
        {
            hover = -1;
            for (int i = 0; i <= PoseSession.Deposit; i++)
            {
                if (!backgrounds[i].gameObject.activeSelf || (i < PoseSession.Rows && session.Visible[i] == 0)) continue;
                var rect = backgrounds[i].rectTransform;
                Vector3 local = rect.InverseTransformPoint(tip);
                if (Mathf.Abs(local.z) > 65 || !rect.rect.Contains(local)) continue;
                hover = i;
                if (trigger && !pressed && i != PoseSession.Deposit) session.Choose(i, now);
                break;
            }
            pressed = trigger;
        }

        public void Update(Player player, long now, Transform station)
        {
            if (!session.HasPage || !player.Head) return;
            if (!panel) Create();
            Vector3 forward = Vector3.ProjectOnPlane(player.Head.forward, Vector3.up).normalized;
            if (forward == Vector3.zero) return;
            var center = player.Head.position + forward * .5f - Vector3.up * .21f;
            if (trialAt == 0)
            {
                if (station && !trial)
                    panel.SetPositionAndRotation(station.position + station.right * .55f, station.rotation);
                else
                    panel.SetPositionAndRotation(center, Quaternion.LookRotation(center - player.Head.position, Vector3.up));
                trialAt = now + 700;
            }
            if (trial)
            {
                // A stale hand pose can reject the first withdrawal. Retry
                // only after the host reports that the fixture is still there.
                if (trialDrawn && !trialLogged && !session.Choosing && session.StashCount == 1 &&
                    now >= trialAt + 1500)
                {
                    trialDrawn = false;
                    trialAt = now;
                }
                if (now >= trialAt && !session.Choosing && !trialDrawn && session.StashCount == 1)
                {
                    Capture(player.Head.position, panel, "stash.png");
                    Select(backgrounds[0].transform.position, true, now);
                    Select(backgrounds[0].transform.position, false, now);
                    trialDrawn = true;
                }
                if (!guest && Verified && HandoffTrial.TravelTrial && now >= reportGripAt)
                {
                    reportGripAt = now + 5000;
                    var gun = shared.States().FirstOrDefault(s => s.Id == trialItem);
                    var grip = session.Tracks.TryGetValue(gun.Owner, out var track) ? track.Latest.RightGrip : default;
                    Debug.Log($"[Carry] Hub gun {gun.Id}/{gun.Epoch} hand={gun.Hand} equipped={HandoffTrial.Equipped(gun)} grip={grip.Id}/{grip.Epoch}");
                }
                if (trialDrawn && !Verified)
                {
                    var items = shared.States().Where(s => s.Id != 0 && catalog[s.Content].name == (HandoffTrial.TravelTrial ? "M1911A1" : "MetalContainer_Small"))
                        .OrderBy(s => s.Id).ToArray();
                    if (!trialLogged && items.Length == 2 && session.StashCount == 0)
                    {
                        trialItem = items[1].Id;
                        trialLogged = true;
                        Debug.Log("[Stash] PASS loadout views=" + string.Join(",", items.Select(s => s.Id)));
                    }
                    if (!trialLogged || session.Choosing) return;
                    if (!hidden && items.Length == 1 && items[0].Id != trialItem && session.StashCount == (guest ? 1 : 0))
                    {
                        hidden = true;
                        releaseTrialGrip = guest;
                        Debug.Log("[Stash] PASS private deposit");
                        if (guest) session.Choose(0, now);
                    }
                    if (guest && !hidden && session.StashCount == 0)
                        foreach (var item in items)
                            if (item.Id == trialItem && item.Owner == session.LocalId)
                                session.Choose(PoseSession.Deposit, now, item.Id, item.Epoch);
                    if (hidden && items.Length == 2 && items[1].Id > trialItem && session.StashCount == 0)
                    {
                        if (HandoffTrial.TravelTrial)
                        {
                            if (!items.All(HandoffTrial.Equipped))
                                throw new InvalidOperationException($"Lost stash parts mag={items[1].Magazine} rounds={items[1].Rounds} chamber={items[1].Chamber} parts={items[1].PartCount}");
                            if (!guest && items[1].Owner == 0) return;
                            trialItem = items[1].Id;
                        }
                        Verified = true;
                        Debug.Log("[Stash] PASS shared redraw=" + items[1].Id);
                    }
                }
            }
            else
            {
                var hand = player.RightInteractionHand;
                if (hand)
                {
                    var tip = hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip);
                    if (tip) Select(tip.position, hand.TriggerInputRaw && !hand.IsHoldingSomething, now);
                }
                Grip held = InSlot(player.LeftInteractionHand, Side.Left);
                if (held.Id == 0) held = InSlot(player.RightInteractionHand, Side.Right);
                if (held.Id == 0 || held.Id != depositing.Id || held.Epoch != depositing.Epoch)
                {
                    depositing = held;
                    depositSince = now;
                }
                if (held.Id != 0 && now - depositSince >= 500 && !session.Choosing)
                {
                    session.Choose(PoseSession.Deposit, now, held.Id, held.Epoch);
                    depositSince = now;
                }
            }
            labels[9].text = $"MY STASH    {session.StashCount} {(session.StashCount == 1 ? "item" : "items")}     |     PAGE {1 + session.PageStart / 6}/{System.Math.Max(1,(session.StashCount + 5) / 6)}";
            labels[10].text = "Right trigger to take   /   Hold gear over Store";
            for (int i = 0; i <= PoseSession.Deposit; i++)
            {
                backgrounds[i].color = hover == i ? new Color(.15f, .35f, .6f) :
                    i == PoseSession.Deposit ? active : normal;
                if (i >= PoseSession.Rows) continue;
                if (session.PageStart + i >= session.StashCount) backgrounds[i].color = Color.clear;
                labels[i].text = session.PageStart + i >= session.StashCount ? "" :
                    catalog.TryGetValue(session.Visible[i], out var def) ? def.name.Replace('_', ' ') : "Unavailable";
            }
        }

        private Grip InSlot(InteractionHand hand, Side side)
        {
            if (!hand) return default;
            var tip = hand.ControllerRefTransform(InteractionHand.ReferenceTransform.Tip);
            if (!tip || Vector3.Distance(tip.position, backgrounds[PoseSession.Deposit].transform.position) > .095f)
                return default;
            if (hand.IsHoldingSomething) return shared.Held(hand);
            foreach (var state in shared.States())
                if (state.Owner == session.LocalId && state.Hand == side) return new Grip(state.Id, state.Epoch);
            return default;
        }

        public void Dispose()
        {
            if (panel) Object.Destroy(panel.gameObject);
        }
    }
}

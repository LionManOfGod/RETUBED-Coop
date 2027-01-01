using System;
using System.Linq;
using Footlong;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class StashPanel : IDisposable
    {
        private readonly PoseSession session;
        private readonly CombatItems catalog;
        private readonly bool trial, guest;
        private uint trialItem;
        internal uint Redrawn { get; private set; }
        private bool hidden, releaseTrialGrip;
        public bool Verified { get; private set; }

        private TrackedPose trialHand;
        public PoseFrame Reach(PoseFrame frame)
        {
            // A desktop controller can be left on the floor when the simulated headset rises.
            // Reach toward the stash before either withdrawal.
            if (trial && guest && (trialDrawn || tradeSettled) && (trialItem == 0 || hidden && !Verified) && frame.Head.IsValid)
            {
                var h = frame.Head;
                var hand = new TrackedPose(h.X + .2f, h.Y - .25f, h.Z + .35f, 0, 0, 0, 1);
                frame = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, h, frame.LeftHand, hand);
            }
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
        private readonly TextMeshProUGUI[] labels = new TextMeshProUGUI[24];
        private readonly Image[] backgrounds = new Image[24];
        private readonly Color normal = new Color(.09f, .16f, .22f);
        private readonly Color active = new Color(.02f, .42f, .35f);
        private readonly SharedItems shared;
        private readonly CampaignStorage storage;
        private bool tradeSettled;
        private int tradeDraws;
        private uint purchasedRevision, originalContainer;
        private bool pressed, trialDrawn, trialLogged;
        private long depositSince;
        private Grip depositing;
        private long trialAt, reportGripAt;
        private int hover = -1;

        public StashPanel(PoseSession session, CombatItems catalog, SharedItems shared, bool trial, bool guest,
            CampaignStorage storage = null)
        {
            this.session = session;
            this.catalog = catalog;
            this.shared = shared;
            this.trial = trial;
            this.guest = guest;
            this.storage = storage;
        }

        private void TrialTradePark(Player player, long now)
        {
            if (Verified) return;
            if (!tradeSettled)
            {
                TrialTrade(player,now);
                if (!Verified) return;
                // A withdrawal clears Bought, even when the host rolls it back.
                tradeSettled = true;
                // Give the simulated right hand a pose above the floor before the
                // host validates this buyer's reach, just as for normal stash draws.
                if (guest) trialAt = System.Math.Max(trialAt, now + 200);
                purchasedRevision = session.StashRevision;
                originalContainer = session.Visible[0];
                Verified = false;
            }
            if (session.Choosing || now < trialAt) return;
            // An acknowledged page can also mean that the pose or revision was stale.
            // Retry only the unchanged purchased row. The host checks rollback and debit.
            if (guest && session.StashCount == 2)
            {
                if (tradeDraws >= 5 || session.StashRevision != purchasedRevision ||
                    originalContainer == 0 || session.Visible[0] != originalContainer ||
                    session.Visible[1] != review.Product || session.LocalBalance != 20)
                    throw new InvalidOperationException("Missing purchased pistol before retry.");
                if (session.Choose(1,now))
                {
                    tradeDraws++;
                    if (tradeDraws > 2) Debug.Log($"[TradePark] Retrying unchanged withdrawal choice {tradeDraws}");
                    trialAt = now + 200;
                }
                return;
            }
            if (guest)
            {
                if (tradeDraws < 2 || session.StashCount != 1 || session.Visible[0] != originalContainer ||
                    session.LocalBalance != 20)
                    throw new InvalidOperationException("Buyer withdrawal did not debit exactly one record.");
                if (trialItem == 0)
                    trialItem = shared.States().SingleOrDefault(s => s.Id != 0 && s.Content == review.Product &&
                        HandoffTrial.Equipped(s)).Id;
            }
            else trialItem = storage.TradeParkHubId;
            if (trialItem == 0) return;
            var gun = shared.States().FirstOrDefault(s => s.Id == trialItem);
            if (gun.Id == 0 || gun.Owner != (guest ? session.LocalId : storage.TradeParkOwner) ||
                gun.Hand != Side.Right || !HandoffTrial.Equipped(gun)) return;
            if (!guest)
            {
                if (!session.Tracks.TryGetValue(gun.Owner,out var track) || now - track.ReceivedAt > 150 ||
                    track.Latest.RightGrip.Id != gun.Id || track.Latest.RightGrip.Epoch != gun.Epoch) return;
                storage.ConfirmTradeGrip(shared);
            }
            Redrawn = gun.Id;
            Verified = true;
            Debug.Log($"[TradePark] PASS {(guest ? "guest" : "host")} right grip id={gun.Id} epoch={gun.Epoch}");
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
            Label(9, -68, top, 350, "");
            Label(11, 179, top, 128, "Trade");
            Label(10, 0, -top + 52, 486, "Touch a row and squeeze the right trigger");
            backgrounds[10].color = Color.clear;
            labels[10].fontSizeMax = 18;
            for (int n=0;n<12;n++)
            {
                Label(12+n,165*(n%3-1),top-164-54*(n/3),156,n<9 ? (n+1).ToString() :
                    n == 9 ? "Clear" : n == 10 ? "0" : "Delete");
                backgrounds[12+n].gameObject.SetActive(false);
            }
        }

        internal static void Capture(Vector3 eye, Transform panel, string filename, int mask = 0, int sharp = 1, float fov = 48)
        {
            var camera = new GameObject("Trial panel view").AddComponent<Camera>();
            camera.enabled = false;
            var texture = RenderTexture.GetTemporary(640 * sharp, 540 * sharp, 24);
            var previous = RenderTexture.active;
            var frame = new Texture2D(640 * sharp, 540 * sharp, TextureFormat.RGB24, false);
            try
            {
                camera.nearClipPlane = .04f;
                camera.fieldOfView = fov;
                camera.useOcclusionCulling = false;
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
                frame.ReadPixels(new Rect(0, 0, 640 * sharp, 540 * sharp), 0, 0);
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
            for (int i = 0; i < backgrounds.Length; i++)
            {
                if (i == 9 || i == 10 || !backgrounds[i].gameObject.activeSelf || labels[i].text == "") continue;
                var rect = backgrounds[i].rectTransform;
                Vector3 local = rect.InverseTransformPoint(tip);
                if (Mathf.Abs(local.z) > 65 || !rect.rect.Contains(local)) continue;
                hover = i;
                if (trigger && !pressed && !session.Choosing) Click(i,now);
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
            if (trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRADE") == "1")
            {
                if (CampaignStorage.TradeParkEnabled) TrialTradePark(player,now);
                else TrialTrade(player,now);
            }
            else if (trial)
            {
                int prior = CampaignStorage.PriorTrialItems;
                // A stale hand pose can reject the first withdrawal. Retry
                // only after the host reports that the fixture is still there.
                if (trialDrawn && !trialLogged && !session.Choosing && session.StashCount == prior+1 &&
                    now >= trialAt + 1500)
                {
                    trialDrawn = false;
                    trialAt = now;
                }
                if (now >= trialAt && !session.Choosing && !trialDrawn && session.StashCount == prior+1)
                {
                    Capture(player.Head.position, panel, "stash.png");
                    Select(backgrounds[prior].transform.position, true, now);
                    Select(backgrounds[prior].transform.position, false, now);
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
                    if (!trialLogged && now >= reportGripAt)
                    {
                        reportGripAt = now + 6000;
                        Debug.Log($"[Stash] Waiting for both withdrawals. Items={items.Length} stash={session.StashCount} pending={session.Choosing} guest={guest}.");
                    }
                    if (!trialLogged && items.Length == 2 && session.StashCount == prior)
                    {
                        trialItem = items[1].Id;
                        trialLogged = true;
                        Debug.Log("[Stash] PASS loadout views=" + string.Join(",", items.Select(s => s.Id)));
                    }
                    if (!trialLogged || session.Choosing) return;
                    if (!hidden && items.Length == 1 && items[0].Id != trialItem && session.StashCount == prior + (guest ? 1 : 0))
                    {
                        hidden = true;
                        releaseTrialGrip = guest;
                        Debug.Log("[Stash] PASS private deposit");
                        trialAt = now + 300;
                    }
                    if (guest && hidden && items.Length == 1 && session.StashCount == prior + 1 && now >= trialAt)
                    {
                        session.Choose(prior, now);
                        trialAt = now + 1500;
                    }
                    if (guest && !hidden && session.StashCount == prior)
                        foreach (var item in items)
                            if (item.Id == trialItem && item.Owner == session.LocalId)
                                session.Choose(PoseSession.Deposit, now, item.Id, item.Epoch);
                    if (hidden && items.Length == 2 && items[1].Id > trialItem && session.StashCount == prior)
                    {
                        if (HandoffTrial.TravelTrial)
                        {
                            if (!items.All(HandoffTrial.Equipped))
                                throw new InvalidOperationException($"Lost stash parts mag={items[1].Magazine} rounds={items[1].Rounds} chamber={items[1].Chamber} parts={items[1].PartCount}");
                            if (!guest && items[1].Owner == 0) return;
                            trialItem = items[1].Id;
                        }
                        Redrawn = items[1].Id;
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
                Grip held = view == View.Stash ? InSlot(player.LeftInteractionHand, Side.Left) : default;
                if (view == View.Stash && held.Id == 0) held = InSlot(player.RightInteractionHand, Side.Right);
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
            Render();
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

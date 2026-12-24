using System;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    // The guest closes a hand on the rim of a pack, pulls another off an enemy, hits
    // that enemy, and the players take a knife out of each other's hands.
    internal sealed partial class GunTrial
    {
        internal const string Knife = "M3TrenchKnife", Club = "Hammer";
        private readonly bool together = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "together";
        internal EnemyReplication Enemies;
        private Sosig dummy;
        private (Vector3 At, Quaternion Turn)[] stand;
        private float mustard;
        private int part;
        private Vector3 startedAt;
        private long noteAt;
        private long partAt, launchAt;
        private Interactable club;

        private void Part(long now, string done)
        {
            Debug.Log("[Hand] PASS " + done);
            part++;
            partAt = now;
            Handovers.TrialGrip = Side.None;
            Handovers.TrialPoint = null;
        }

        // The hand is open for a moment first, as a real one would be.
        private void Grip(Side side, Vector3 point, long now)
        {
            bool open = (now - partAt) % 1500 < 300;
            Handovers.TrialPoint = point;
            Handovers.TrialGrip = open ? Side.None : side;
        }

        private static Vector3 Rim(Transform root)
        {
            var far = root.position;
            foreach (var mesh in root.GetComponentsInChildren<MeshFilter>())
            {
                if (!mesh.sharedMesh) continue;
                var bounds = mesh.sharedMesh.bounds;
                var point = mesh.transform.TransformPoint(bounds.center + Vector3.up * bounds.extents.y);
                if ((point - root.position).sqrMagnitude > (far - root.position).sqrMagnitude) far = point;
            }
            return far;
        }

        private bool Holds(InteractionHand hand, string name) => SharedItems.Primary(hand.HoldingInteractable) is { } item && item &&
            item.TryGetComponent<Footlong.Serialization.SerializableObjectRoot>(out var root) && root.ItemDef.GetAsset().name == name;

        private void Open(InteractionHand hand)
        {
            hand.doNotDrop.Set(0);
            var solid = hand.collider;
            try { hand.collider = null; hand.ForceDrop(); }
            finally { hand.collider = solid; }
        }

        private bool CheckTogether(long now)
        {
            AvatarSource.PrepareDesktopHands(player);
            if (thingsAt == 0) { thingsAt = partAt = now; startedAt = player.Head.position; }
            if (now >= noteAt) { noteAt = now + 3000; Debug.Log($"[Hand] At {player.Head.position} started {startedAt} feet={player.transform.position} other={string.Join(" ", session.Tracks.Values.Select(t => $"{t.Latest.Head.X:F2},{t.Latest.Head.Y:F2},{t.Latest.Head.Z:F2}"))}"); }
            if (now - thingsAt > 60000) throw new TimeoutException($"Together trial stalled guest={guest} me={player.Head.position} from={startedAt} dummyAt={(dummy ? dummy.body.links[1].transform.position : default)} views={Enemies.TrialCount} known={session.Enemies.Count} part={part} sent={Handovers.Sent} returned={Handovers.Returned} " +
                $"holding={Handovers.Holding} strips={Handovers.Strips} passed={Handovers.Passed} blunt={EnemyPart.Blunts} cuts={EnemyPart.Cuts} struck={Enemies.Struck} touches={HeldSolid.Touches} solids={HeldSolid.All.Count} enemies={Enemies.TrialNear(player.Head.position)} dummy={(dummy ? Vector3.Distance(dummy.body.HeadLink.transform.position, player.Head.position) + " " + dummy.body.BodyState : "none")}");
            if (!guest)
            {
                // As on the guest: a desktop hand has no body to push away.
                var free = player.LeftInteractionHand;
                if (thingSkin == null) { thingSkin = free.collider; free.collider = null; }
                if (!HostTogether(now)) return false;
                free.collider = thingSkin;
                return Finish();
            }
            var right = player.RightInteractionHand;
            if (thingSkin == null) { thingSkin = right.collider; right.collider = null; }
            if (!GuestTogether(now)) return false;
            right.collider = thingSkin;
            return Finish();
        }

        private bool Finish()
        {
            Handovers.TrialGrip = Side.None;
            Handovers.TrialPoint = null;
            Debug.Log($"[Hand] Sounds sent={SoundRelay.Sent} played={SoundRelay.Played} skipped={SoundRelay.Skipped} wounds={PlayerView.Painted} own={PlayerView.OwnPainted} arrivals={PresencePlugin.ArrivalsShown} touches={HeldSolid.Touches}");
            if (SoundRelay.Sent == 0 || SoundRelay.Played == 0) throw new InvalidOperationException("No sounds were shared.");
            if (PlayerView.Painted + PlayerView.OwnPainted == 0) throw new InvalidOperationException("No wound was shown.");
            Debug.Log("[Hand] PASS players reach each other's things");
            return Older();
        }

        private bool GuestTogether(long now)
        {
            var hand = player.RightInteractionHand;
            switch (part)
            {
                case 0:
                {
                    if (Holds(hand, Pack))
                    {
                        hand.doNotDrop.Set(3);
                        if (now - partAt < 2500) return false;
                        Open(hand);
                        Part(now, "guest took a pack by its rim");
                        return false;
                    }
                    var view = GameObject.Find("Shared " + Pack);
                    if (!view) return false;
                    var rim = Rim(view.transform);
                    if ((rim - view.transform.position).magnitude < .1f) throw new InvalidOperationException("The pack has no rim to test.");
                    if (Handovers.Sent == 0) Grip(Side.Right, rim, now);
                    return false;
                }
                case 1:
                {
                    if (Handovers.Returned < 1) return false;
                    if (Handovers.Sent >= 2 && Holds(hand, Pack))
                    {
                        hand.doNotDrop.Set(3);
                        if (now - partAt < 2500) return false;
                        Open(hand);
                        Part(now, "guest pulled a pack off an enemy");
                        return false;
                    }
                    if (Handovers.Sent < 2 && Enemies.TrialLoot(player.Head.position, out var loot)) Grip(Side.Right, loot, now);
                    return false;
                }
                case 2:
                {
                    if (Handovers.Returned < 2) return false;
                    // A real hammer flies at the enemy's solid limb.
                    var limb = UnityEngine.Object.FindObjectsByType<EnemyPart>(FindObjectsSortMode.None).Where(p => p.Link == 1)
                        .OrderBy(p => (p.transform.position - player.Head.position).sqrMagnitude).FirstOrDefault();
                    if (!limb) return false;
                    // Blunt first, then point first.
                    string name = EnemyPart.Blunts == 0 ? Club : Knife;
                    if (club && !club.name.StartsWith(name, StringComparison.Ordinal))
                    {
                        club.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(club.gameObject);
                        club = null;
                    }
                    if (!club)
                    {
                        club = Items.SpawnItem(Named(name), limb.transform.position + Vector3.up, Quaternion.identity).GetComponent<Interactable>();
                        club.Rigidbody.useGravity = false;
                        launchAt = 0;
                    }
                    if (EnemyPart.Blunts == 0 || EnemyPart.Cuts == 0)
                    {
                        if (now - launchAt < 600) return false;
                        launchAt = now;
                        var side = Vector3.ProjectOnPlane(player.Head.position - limb.transform.position, Vector3.up).normalized;
                        var blade = club.GetComponentInChildren<MeleeBlade>();
                        if (blade) club.transform.rotation = Quaternion.LookRotation(-side) * Quaternion.Inverse(blade.transform.rotation) * club.transform.rotation;
                        club.transform.position = club.Rigidbody.position = limb.transform.position + side * .7f;
                        club.Rigidbody.rotation = club.transform.rotation;
                        club.Rigidbody.angularVelocity = Vector3.zero;
                        club.Rigidbody.linearVelocity = -side * 9;
                        HarmonyLib.AccessTools.PropertySetter(typeof(Throwable), nameof(Throwable.IsBeingThrown)).Invoke(club.throwable, new object[] { true });
                        return false;
                    }
                    club.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(club.gameObject);
                    Part(now, $"guest's hammer and knife met the enemy, blunt={EnemyPart.Blunts} cuts={EnemyPart.Cuts}");
                    return false;
                }
                case 3:
                    if (!given) { Take(Knife, now); return false; }
                    if (now - thingAt < 1500) { hand.doNotDrop.Set(3); return false; }
                    hand.doNotDrop.Set(0);
                    // The host takes it from here.
                    if (Holds(hand, Knife) || Handovers.Holding != 0) return false;
                    Part(now, "host took the knife out of the guest's hand");
                    return false;
                case 4:
                {
                    var solid = HeldSolid.All.FirstOrDefault(s => s.Item != 0 && s.Shown.name == "Shared " + Knife);
                    if (Holds(hand, Knife))
                    {
                        hand.doNotDrop.Set(3);
                        if (now - partAt < 4000) return false;
                        Open(hand);
                        Part(now, "guest took the knife back out of the host's hand");
                        return false;
                    }
                    if (solid && now - partAt > 2000) Grip(Side.Right, HeldSolid.Middle(solid.Shown), now);
                    return false;
                }
                default:
                    return Handovers.Holding == 0 && now - partAt > 1500;
            }
        }

        private bool HostTogether(long now)
        {
            var hand = player.LeftInteractionHand;
            if (!worked)
            {
                worked = true;
                var at = player.Head.position + Vector3.up * .3f;
                void Put(string name, Vector3 offset)
                {
                    var item = Items.SpawnItem(Named(name), at + offset, Quaternion.identity).GetComponent<Interactable>();
                    item.Rigidbody.useGravity = false;
                    item.Rigidbody.isKinematic = true;
                    shared.Register(item, true);
                }
                Put(Pack, new Vector3(.5f, 0, 0));
                Put(Knife, new Vector3(-.4f, 0, .4f));
                var manager = Singleton<AIManager>.I;
                var source = manager.sosigs.First(a => a && a.isActiveAndEnabled && a.profile && a.body && a.team != AIManager.Team.Friendly);
                // The start lies above a pit that removes whatever falls in.
                foreach (var pit in UnityEngine.Object.FindObjectsByType<DeathTrigger>(FindObjectsSortMode.None))
                    if ((pit.transform.position - player.Head.position).sqrMagnitude < 20 * 20) foreach (var volume in pit.GetComponentsInChildren<Collider>()) volume.enabled = false;
                dummy = manager.SpawnSosig(source.profile, player.Head.position + Vector3.forward * 1.1f - Vector3.up * 1.3f, Quaternion.identity, AIManager.Team.Hostile, true, 77);
                dummy.brain.enabled = false;
                // The desktop start has no floor to stand on.
                stand = dummy.body.links.Select(l => (l.transform.position, l.transform.rotation)).ToArray();
                foreach (var worn in dummy.body.wearing.ToArray()) if (worn && worn.GetComponent<Bag>()) dummy.body.RemoveWearable(worn);
                var pack = Items.SpawnItem(Named(Pack), at + Vector3.up, Quaternion.identity).GetComponent<SosigWearable>();
                dummy.body.WearWearable(pack);
                if (!pack.Wearing || !pack.Def.canPlayerSteal) throw new InvalidOperationException("The test pack cannot be pulled off.");
                mustard = dummy.body.Mustard;
                session.Tracks.Keys.ToList().ForEach(id => Handovers.TrialHurt?.Invoke(id));
                return false;
            }
            for (int i = 0; dummy && i < stand.Length; i++)
            {
                var body = dummy.body.links[i].GetComponent<VirtualRigidbody>();
                if (!body.IsKinematic) body.IsKinematic = true;
                dummy.body.links[i].transform.SetPositionAndRotation(stand[i].At, stand[i].Turn);
            }
            switch (part)
            {
                case 0:
                    if (Handovers.Returned < 1) return false;
                    Part(now, "host got the first pack back");
                    return false;
                case 1:
                    if (Handovers.Returned < 2) return false;
                    if (Handovers.Strips != 1 || dummy.body.wearing.Any(w => w && w.GetComponent<Bag>())) throw new InvalidOperationException("The enemy still wears its pack.");
                    Part(now, "enemy lost its pack");
                    return false;
                case 2:
                    if (Enemies.Struck < 2) return false;
                    Part(now, $"guest's blow reached the real enemy, mustard {mustard:F1} to {dummy.body.Mustard:F1}");
                    return false;
                case 3:
                {
                    if (Holds(hand, Knife))
                    {
                        hand.doNotDrop.Set(3);
                        if (Handovers.Passed != 1) throw new InvalidOperationException("The knife came some other way.");
                        Part(now, "host holds the guest's knife");
                        return false;
                    }
                    var solid = HeldSolid.All.FirstOrDefault(s => s.Shown.name.Contains(Knife));
                    if (solid && now - partAt > 1500) Grip(Side.Left, HeldSolid.Middle(solid.Shown), now);
                    return false;
                }
                case 4:
                    if (now - partAt < 2000) hand.doNotDrop.Set(3); else hand.doNotDrop.Set(0);
                    if (Holds(hand, Knife)) return false;
                    Part(now, "guest has the host's knife");
                    club = Items.SpawnItem(Named(Club), hand.transform.position, Quaternion.identity).GetComponent<Interactable>();
                    hand.ForceGrab(club);
                    return false;
                case 5:
                {
                    hand.doNotDrop.Set(3);
                    var solid = HeldSolid.All.FirstOrDefault(s => s.Shown.name.Contains(Knife));
                    if (solid && HeldSolid.Touches == 0) club.Rigidbody.position = solid.transform.position;
                    if (HeldSolid.Touches == 0) return false;
                    Open(hand);
                    Part(now, "host's hammer knocked against the guest's knife");
                    return false;
                }
                default:
                    if (Handovers.Returned < 4) return false;
                    if (dummy) { dummy.gameObject.SetActive(false); UnityEngine.Object.Destroy(dummy.gameObject); }
                    if (club) shared.Consume(club);
                    return true;
            }
        }
    }
}

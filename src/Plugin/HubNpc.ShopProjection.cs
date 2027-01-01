using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class HubNpc
    {
        // Each view belongs to one connection and one Hub.
        // A failed TryRestore must be retried from the station, even after disconnect.
        internal abstract class ShopProjection
        {
            private sealed class Slot
            {
                internal Store Shop;
                internal SosigNPCSpawner Npc;
                internal StoreCheckOut[] Tills;
                internal bool Visible, Registered, Activated, HidOriginal;
                internal uint Bit;
                internal Sosig Actor;
                internal SosigBody OriginalBody;
                internal Suppressed OriginalState;
                internal SpawnReceipt Spawn;
                internal SosigBody WatchedBody;
                internal Action OnDeath;
                internal int RemovedAt, IdleAt = -2;
                internal bool Removing;
            }

            private readonly List<Slot> slots = new();
            private readonly int scene;
            private uint? applied;
            private const uint Mask = 30u;
            private static readonly string[] Names = { "Starter", "Pocket", "Fashion", "Hoarding" };
            private static readonly AccessTools.FieldRef<Store,SosigNPCSpawner> Seller =
                AccessTools.FieldRefAccess<Store,SosigNPCSpawner>("merchant");

            // The guest-only trial uses the real host profile. Never manufacture
            // a mask from the expected role, fixture flags or guest observations.
            internal static uint? NativeVisibility(HubManager hub)
            {
                if (!hub || !FieldVendos.TrialProfile("Host")) return null;
                var all = Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(s => s && s.gameObject.scene == hub.gameObject.scene).ToArray();
                uint visible = 0;
                for (int i = 0; i < Names.Length; i++)
                {
                    string suffix = i + "_" + Names[i] + "Meat";
                    string key = "extref://footlong.base/Store/" + (i == 0 ? "Store_Starter" : "StoreHub_" + suffix);
                    string identity = "extref://footlong.base/" + (i == 0 ? "" : "NPCIdentity/") + "ID_" + Names[i] + "Meat";
                    var shop = all.SingleOrDefault(s => s.storeDef.RefId == key);
                    if (!shop || !shop.didStart || !shop.enabled || !shop.storeDef.TryGetAsset(out var def) ||
                        CampaignTravel.RoomBit(def.facilityFlag.RefId) != (2u << i) ||
                        shop.gameObject.activeSelf != shop.gameObject.activeInHierarchy) return null;
                    var npc = Seller(shop);
                    var tills = shop.GetComponentsInChildren<StoreCheckOut>(true);
                    if (!npc || npc.identity.RefId != identity || npc.GetComponentInParent<Store>(true) != shop ||
                        tills.Length != 2 || tills.Any(t => !t || t.store != shop || !t.enabled) ||
                        tills.Count(t => t.type == StoreCheckOut.Type.Static) != 1 ||
                        tills.Count(t => t.type == StoreCheckOut.Type.Handheld) != 1) return null;
                    if (!shop.gameObject.activeSelf)
                    {
                        if (npc.Sosig || tills.Any(t => t.isActiveAndEnabled)) return null;
                        continue;
                    }
                    var actor = npc.Sosig;
                    if (!npc.isActiveAndEnabled || !actor || !actor.isActiveAndEnabled || !actor.body ||
                        !npc.Alive || actor.inGrinder || SuppressedActor(actor) || !actor.identity ||
                        actor.identity.RefId.RefId != identity || actor.team != AIManager.Team.Friendly ||
                        !SosigNPCSpawner.All.Contains(npc) || shop.DisallowCheckout() ||
                        tills.Any(t => !t.didStart || !t.isActiveAndEnabled)) return null;
                    visible |= 2u << i;
                }
                return visible;
            }

            internal bool Host { get; }
            internal static bool TrialDead = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID") == "outfits";

            internal object Stamp { get; }
            internal static void TrialKillSeller()
            {
                if (!TrialDead) return;
                foreach (var shop in Object.FindObjectsByType<Store>(FindObjectsSortMode.None))
                {
                    var npc = Seller(shop);
                    if (!npc || !npc.Alive) continue;
                    npc.Sosig.body.Die(new Footlong.Damage.DamageSummary());
                    TrialDead = npc.Alive;
                    return;
                }
            }

            internal int Scene => scene;

            protected ShopProjection(PoseSession session,HubManager hub,bool host)
            {
                Host = host;
                Stamp = HubShopRuntime.ProjectionStamp(session,host,hub);
                scene = hub.gameObject.scene.handle;
                var all = Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(s => s && s.gameObject.scene.handle == scene).ToArray();
                for (int i = 0; i < Names.Length; i++)
                {
                    string suffix = i + "_" + Names[i] + "Meat";
                    string key = "extref://footlong.base/Store/" + (i == 0 ? "Store_Starter" : "StoreHub_" + suffix);
                    string identity = "extref://footlong.base/" + (i == 0 ? "" : "NPCIdentity/") + "ID_" + Names[i] + "Meat";
                    var shop = all.Single(s => s.storeDef.RefId == key);
                    var npc = Seller(shop);
                    var tills = shop.GetComponentsInChildren<StoreCheckOut>(true);
                    if (!HubShopRuntime.Ready(shop) || !shop.enabled || shop.gameObject.activeSelf != shop.gameObject.activeInHierarchy ||
                        !shop.storeDef.TryGetAsset(out var def) ||
                        def.facilityFlag.RefId != "extref://footlong.base/FacilityFlag/FoundMerchant_" + suffix ||
                        CampaignTravel.RoomBit(def.facilityFlag.RefId) != (2u << i) ||
                        !npc || !npc.enabled || npc.identity.RefId != identity || npc.GetComponentInParent<Store>(true) != shop ||
                        tills.Length != 2 || tills.Any(t => t.store != shop || !t.enabled) ||
                        tills.Count(t => t.type == StoreCheckOut.Type.Static) != 1 ||
                        tills.Count(t => t.type == StoreCheckOut.Type.Handheld) != 1)
                        throw new InvalidOperationException("Uninitialized or changed native shop " + key);
                    // Somebody killed him before the room opened. The room did not open at all then.
                    if (shop.gameObject.activeSelf && npc.isActiveAndEnabled && !npc.Alive)
                    {
                        npc.Spawn();
                        Debug.Log($"[Hub] The seller of {shop.name} was dead and is back, alive={npc.Alive}.");
                    }
                    var original = npc.Sosig;
                    if (shop.gameObject.activeSelf && (!original || !original.isActiveAndEnabled || !original.body ||
                        !npc.Alive || original.inGrinder || SuppressedActor(original)))
                        throw new InvalidOperationException("Missing live original seller.");
                    slots.Add(new Slot { Shop=shop, Npc=npc, Tills=tills, Bit=2u << i, Actor=original ? original : null,
                        OriginalBody=original ? original.body : null,
                        Visible=shop.gameObject.activeSelf, Registered=SosigNPCSpawner.All.Contains(npc) });
                }
            }

            internal bool Owns(Store shop) => slots.Any(s => ReferenceEquals(s.Shop,shop));
            internal bool Projected(Store shop) => slots.Any(s => ReferenceEquals(s.Shop,shop) && !s.Visible && s.Activated);
            internal IEnumerable<Store> Originals => slots.Where(s => s.Visible && s.Shop).Select(s => s.Shop);

            private bool Valid(Slot s) => s.Shop && s.Npc && s.Shop.gameObject.scene.handle == scene &&
                ReferenceEquals(Seller(s.Shop),s.Npc) && s.Npc.gameObject.scene.handle == scene &&
                s.Tills.All(t => t && ReferenceEquals(t.store,s.Shop) && t.gameObject.scene.handle == scene);

            internal bool CanSell(Store shop)
            {
                if (!Host || !applied.HasValue || !shop || !shop.isActiveAndEnabled) return false;
                foreach (var s in slots)
                {
                    if (!ReferenceEquals(shop,s.Shop)) continue;
                    if ((applied.Value & s.Bit) == 0 || !Valid(s) || !s.Npc.isActiveAndEnabled ||
                        !s.Actor || !s.Actor.isActiveAndEnabled || !s.Actor.body || s.Actor.inGrinder ||
                        !ReferenceEquals(s.Npc.Sosig,s.Actor) || !s.Npc.Alive || SuppressedActor(s.Actor) ||
                        s.Tills.Any(t => !t.didStart || !t.isActiveAndEnabled)) return false;
                    return s.Visible ? SameOriginal(s) && !s.HidOriginal :
                        s.Activated && !s.Removing && s.Spawn != null && s.Spawn.OwnsBody(s.Actor) &&
                        SosigNPCSpawner.All.Count(n => ReferenceEquals(n,s.Npc)) == 1;
                }
                return false;
            }

            internal bool Apply(uint? hostVisible)
            {
                if (!hostVisible.HasValue || !HubShopRuntime.Current(this)) return false;
                if ((hostVisible.Value & ~Mask) != 0 || applied.HasValue && applied != hostVisible)
                    throw new InvalidOperationException("Expected one stable host shop decision per Hub.");
                applied = hostVisible;
                bool ready = true;
                foreach (var s in slots)
                {
                    if (!Valid(s)) throw new InvalidOperationException("Shop binding changed.");
                    if (s.Visible && (!SameOriginal(s) || (s.HidOriginal
                        ? !OwnsSuppression(s) || !s.OriginalState.Hidden || s.Shop.gameObject.activeSelf
                        : !s.Actor.isActiveAndEnabled || !s.Shop.isActiveAndEnabled)))
                        throw new InvalidOperationException("Original seller changed during projection.");
                    bool show = (hostVisible.Value & s.Bit) != 0;
                    if (show == s.Visible)
                    {
                        if (show && (!s.Npc.isActiveAndEnabled || !SosigNPCSpawner.All.Contains(s.Npc) ||
                            s.Shop.DisallowCheckout() || s.Tills.Any(t => !t.didStart || !t.isActiveAndEnabled))) ready = false;
                        if (!show && (s.Shop.gameObject.activeSelf || s.Npc.Sosig))
                            throw new InvalidOperationException("Inactive merchant unexpectedly became available.");
                        continue;
                    }
                    if (!show)
                    {
                        if (!s.HidOriginal) s.HidOriginal = Hide(s);
                        ready &= s.HidOriginal;
                        continue;
                    }
                    if (!s.Activated)
                    {
                        // The local Start has already returned from the locked branch.
                        // Never replay Store.Start or run native inventory generation.
                        if (s.Npc.Sosig || AccessTools.FieldRefAccess<SosigNPCSpawner,bool>("respawnOnDeath")(s.Npc) ||
                            (!s.Npc.didStart && AccessTools.FieldRefAccess<SosigNPCSpawner,bool>("spawnOnStart")(s.Npc)))
                            throw new InvalidOperationException("Cannot establish exclusive merchant spawn ownership.");
                        s.Activated = true;
                        s.Shop.gameObject.SetActive(true);
                        ready = false;
                        continue;
                    }
                    if (!s.Npc.didStart || !s.Npc.isActiveAndEnabled ||
                        s.Tills.Any(t => !t.didStart || !t.isActiveAndEnabled)) { ready = false; continue; }
                    if (!SosigNPCSpawner.All.Contains(s.Npc))
                    {
                        if (s.Registered) throw new InvalidOperationException("Lost native merchant registration.");
                        SosigNPCSpawner.All.Add(s.Npc); // second join after our first registration was undone
                    }
                    if (!ReferenceEquals(s.Actor,null) && !ReferenceEquals(s.Actor,s.Npc.Sosig))
                        throw new InvalidOperationException("Shop merchant was replaced.");
                    if (ReferenceEquals(s.Actor,null))
                    {
                        if (s.Npc.Sosig) throw new InvalidOperationException("Unexpected pre-existing seller.");
                        void Witness(Sosig actor)
                        {
                            if (!actor || s.Actor || actor != s.Npc.Sosig || !actor.body)
                                throw new InvalidOperationException("Unexpected seller spawn callback.");
                            s.Actor = actor;
                            s.Spawn = new SpawnReceipt(actor);
                            var body = actor.body;
                            s.WatchedBody = body;
                            s.OnDeath = () =>
                            {
                                if (!HubShopRuntime.IsBound(this) || !Valid(s) || !actor || !body ||
                                    !ReferenceEquals(s.Actor,actor) || !ReferenceEquals(s.Npc.Sosig,actor) ||
                                    !ReferenceEquals(body,s.WatchedBody) || !ReferenceEquals(actor.body,body) ||
                                    !ReferenceEquals(body.sosig,actor) || !actor.Dead) return;
                                HubShopRuntime.MerchantLost();
                            };
                            body.OnDie += s.OnDeath;
                        }
                        s.Npc.onSpawn += Witness;
                        try { s.Npc.Spawn(); }
                        finally { s.Npc.onSpawn -= Witness; }
                    }
                    if (!s.Actor || !s.Actor.body || !s.Npc.Alive || !s.Actor.enabled ||
                        s.Actor.team != AIManager.Team.Friendly || !s.Actor.identity ||
                        s.Actor.identity.RefId.RefId != s.Npc.identity.RefId || s.Shop.DisallowCheckout())
                        throw new InvalidOperationException("Projected shop has no working native seller.");
                }
                return ready;
            }

            private static bool IdleRoot(Slot s)
            {
                if (!s.Shop.gameObject.activeSelf) return false;
                foreach (var talk in s.Shop.GetComponentsInChildren<SosigNPCConversationRuntime>(true))
                    if (talk.DialogBox && talk.DialogBox.Visible) return false;
                if (s.Shop.GetComponentsInChildren<Interactable>(true).Any(i =>
                    i && (i.IsBeingHeldOrJointedBodyIsHeld || i.IsCompoundBody))) return false;
                foreach (var t in s.Tills)
                    if (t.TryGetComponent<Interactable>(out var item) &&
                        (item.IsBeingHeldOrJointedBodyIsHeld || item.IsCompoundBody)) return false;
                return s.Tills.All(HubShopRuntime.Idle);
            }

            // The captured identity is never updated to follow a replacement, even
            // if Unity now compares the original destroyed object equal to null.
            private static bool SameOriginal(Slot s) =>
                s.Visible && s.Actor && s.OriginalBody && ReferenceEquals(s.Npc.Sosig,s.Actor) &&
                ReferenceEquals(s.Actor.body,s.OriginalBody) && ReferenceEquals(s.OriginalBody.sosig,s.Actor) &&
                !s.Actor.Dead && !s.Actor.inGrinder &&
                SosigNPCSpawner.All.Count(n => ReferenceEquals(n,s.Npc)) == (s.Registered ? 1 : 0);

            private static bool OwnsSuppression(Slot s) =>
                s.OriginalState != null && ReferenceEquals(s.OriginalState.Actor,s.Actor) &&
                hidden.Count(h => ReferenceEquals(h.Owner,s.Npc) || ReferenceEquals(h.State.Actor,s.Actor)) == 1 &&
                hidden.Any(h => ReferenceEquals(h.Owner,s.Npc) && h.Scene == s.Shop.gameObject.scene.handle &&
                    ReferenceEquals(h.State,s.OriginalState));

            private static bool Hide(Slot s)
            {
                if (!IdleRoot(s) || !SameOriginal(s) || SuppressedActor(s.Actor) ||
                    hidden.Any(h => ReferenceEquals(h.Owner,s.Npc))) return false;
                var state = new Suppressed(s.Actor);
                if (!state.Hidden) { state.Restore(); return false; }
                s.OriginalState = state;
                hidden.Add((s.Npc,s.Shop.gameObject.scene.handle,state));
                s.HidOriginal = true; // Keep the receipt even if a native disable callback fails.
                s.Shop.gameObject.SetActive(false);
                if (!SameOriginal(s) || !OwnsSuppression(s) || !state.Hidden)
                    throw new InvalidOperationException("Original seller changed while hiding shop.");
                return true;
            }

            private static bool RestoreActor(Slot s)
            {
                if (!SameOriginal(s) || !OwnsSuppression(s)) return false;
                var state = s.OriginalState;
                if (!state.Restored)
                {
                    if (!state.Hidden || s.Shop.gameObject.activeSelf) return false;
                    state.Restore();
                }
                if (!state.Restored || !SameOriginal(s) || !OwnsSuppression(s)) return false;
                if (!s.Shop.gameObject.activeSelf) s.Shop.gameObject.SetActive(true);
                // OnEnable can invoke native code. Revalidate before releasing the receipt.
                if (!s.Shop.isActiveAndEnabled || !s.Actor.isActiveAndEnabled || !SameOriginal(s) ||
                    !OwnsSuppression(s) || !state.Restored) return false;
                hidden.RemoveAt(hidden.FindIndex(h => ReferenceEquals(h.State,state)));
                s.OriginalState = null;
                s.HidOriginal = false;
                return true;
            }

            // This receipt exists only for the actor produced by this scope's
            // synchronous Spawn call. Never use it for a native solo merchant.
            private sealed class SpawnReceipt
            {
                private readonly SosigBody body;
                private readonly SosigLink[] links;
                private readonly SosigWearable[] clothes;
                private readonly HashSet<Transform> parts = new();
                private readonly bool empty;
                private readonly HashSet<Transform> originalGroups;
                internal SpawnReceipt(Sosig actor)
                {
                    body = actor.body;
                    links = body.links.ToArray();
                    clothes = body.wearing.ToArray();
                    empty = Empty(actor);
                    foreach (var root in Roots(actor))
                        foreach (var child in root.GetComponentsInChildren<Transform>(true)) parts.Add(child);
                    if (!CheckClothing(out originalGroups)) throw new InvalidOperationException("Unexpected merchant clothing at spawn.");
                }
                private IEnumerable<Transform> Roots(Sosig actor)
                {
                    yield return actor.transform;
                    foreach (var link in links) yield return link.transform;
                    foreach (var item in clothes)
                    {
                        yield return item.transform;
                        if (item.hardAttaches == null) continue;
                        foreach (var attach in item.hardAttaches)
                            if (attach != null && attach.attachObject) yield return attach.attachObject.transform;
                    }
                }
                internal bool OwnsBody(Sosig actor) => actor && body &&
                    ReferenceEquals(actor.body,body) && ReferenceEquals(body.sosig,actor);
                internal bool Removed => !body && links.All(x => !x) && clothes.All(x => !x) &&
                    originalGroups.All(x => !x) && parts.All(x => !x);
                private bool Empty(Sosig actor) => !body.GetAllStored().Any() && (!actor.hands ||
                    (!(actor.hands.leftHand?.Holding) && !(actor.hands.rightHand?.Holding)));
                // Native body setup installs this particle system after the spawn
                // callback. Accept only the current nonphysical leaf owned by this body.
                private static readonly AccessTools.FieldRef<SosigBody,ParticleSystem> Bleed =
                    AccessTools.FieldRefAccess<SosigBody,ParticleSystem>("bleedFX");
                private bool OwnedPart(Transform child)
                {
                    if (parts.Contains(child)) return true;
                    var effect = Bleed(body);
                    return effect && child == effect.transform && child.parent == body.transform &&
                        child.childCount == 0 && !child.GetComponent<Collider>() && !child.GetComponent<Rigidbody>() &&
                        !child.GetComponent<Joint>() && !child.GetComponent<Interactable>();
                }

                private bool OwnedJoint(Joint joint, HashSet<Transform> groups)
                {
                    var link = links.FirstOrDefault(l => l.joint && l.joint.Joint == joint);
                    if (!link || !link.virtualRigidbody || link.joint.virtualRigidbody != link.virtualRigidbody ||
                        !links.Any(l => l.virtualRigidbody && l.virtualRigidbody == link.joint.connectedVirtualBody))
                        return false;
                    Transform End(VirtualRigidbody v) => v.parent ? v.parent.transform : v.transform;
                    return joint.connectedBody && joint.transform == End(link.virtualRigidbody) &&
                        joint.connectedBody.transform == End(link.joint.connectedVirtualBody) &&
                        (parts.Contains(joint.transform) || groups.Contains(joint.transform)) &&
                        (parts.Contains(joint.connectedBody.transform) ||
                            groups.Contains(joint.connectedBody.transform));
                }

                private bool CheckClothing(out HashSet<Transform> groups)
                {
                    groups = new HashSet<Transform>();
                    foreach (var link in links)
                    {
                        var source = link.virtualRigidbody;
                        if (!source || !source.parent) continue;
                        var group = source.parent;
                        if (!group.interactable || group.interactable.IsBeingHeldOrJointedBodyIsHeld ||
                            group.ChildCount() < 2 || group.transform.childCount != group.ChildCount()) return false;
                        bool attached = false;
                        for (int i = 0; i < group.ChildCount(); i++)
                        {
                            var child = group.GetChild(i);
                            if (!child || child.parent != group || child.transform.parent != group.transform ||
                                !parts.Contains(child.transform)) return false;
                            if (child == source) attached = true;
                            if (child != source && !clothes.Any(w => w.hardAttaches != null &&
                                w.hardAttaches.Any(a => a != null && (int)a.link < links.Length && (int)a.link >= 0 && links[(int)a.link] == link && a.VirtualRigidbody == child))) return false;
                        }
                        if (!attached) return false;
                        groups.Add(group.transform);
                    }
                    return true;
                }

                // Replay only the observations. Never grab an actor, attach an object,
                // change the receipt or call the removal branch to test a refusal.
                internal void VerifyGuards(Sosig actor,Transform foreign)
                {
                    if (!CanRemove(actor) || !foreign || OwnedPart(foreign))
                        throw new InvalidOperationException("Expected a clean merchant and unrelated transform.");
                    var link = links.Select(l => l.GetComponent<Interactable>()).FirstOrDefault(i => i);
                    if (!link || CanRemove(actor,extra:foreign) || CanRemove(actor,held:link) ||
                        !CanRemove(actor))
                        throw new InvalidOperationException("Merchant removal guard replay failed.");
                }

                internal bool CanRemove(Sosig actor,Transform extra = null,Interactable held = null)
                {
                    if (!empty || !actor || !body || actor.body != body || body.sosig != actor ||
                        actor.Dead || actor.inGrinder || !Empty(actor) || links.Length != 4 ||
                        !links.SequenceEqual(body.links) || !clothes.SequenceEqual(body.wearing) ||
                        links.Any(x => !x || x.body != body || x.IsJointBroken || x.IsJointSevered) ||
                        clothes.Any(x => !x || x.WornBy != body)) return false;
                    if (!CheckClothing(out var groups) || !originalGroups.SetEquals(groups)) return false;
                    foreach (var root in Roots(actor))
                    {
                        IEnumerable<Transform> children = root.GetComponentsInChildren<Transform>(true);
                        if (extra && root == actor.transform) children = children.Concat(new[] { extra });
                        if (children.Any(t => !OwnedPart(t))) return false;
                        foreach (var item in root.GetComponentsInChildren<Interactable>(true))
                        {
                            bool grabbed = item.IsBeingHeldOrJointedBodyIsHeld || item == held;
                            if (grabbed || item.IsCompoundBody) return false;
                        }
                        foreach (var joint in root.GetComponentsInChildren<Joint>(true))
                            if (joint.connectedBody && !parts.Contains(joint.connectedBody.transform) && !OwnedJoint(joint,groups)) return false;
                    }
                    foreach (var joint in Object.FindObjectsByType<Joint>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                        if (joint && (groups.Contains(joint.transform) || joint.connectedBody &&
                            (groups.Contains(joint.connectedBody.transform) || parts.Contains(joint.connectedBody.transform) &&
                                !parts.Contains(joint.transform))) && !OwnedJoint(joint,groups)) return false;
                    return true;
                }
            }

            internal void VerifyGuards(Store shop)
            {
                var s = slots.Single(slot => slot.Shop == shop);
                if (!Valid(s) || s.Visible || !s.Activated || s.Removing || !s.Actor ||
                    s.Actor != s.Npc.Sosig || s.Spawn == null || !s.Spawn.OwnsBody(s.Actor))
                    throw new InvalidOperationException("Expected the projected Starter seller.");
                s.Spawn.VerifyGuards(s.Actor,shop.transform);
            }

            private static void DetachDeath(Slot s)
            {
                // The C# field is still accessible after Unity destroyed the native body.
                if (!ReferenceEquals(s.WatchedBody,null) && s.OnDeath != null)
                    s.WatchedBody.OnDie -= s.OnDeath;
                s.WatchedBody = null;
                s.OnDeath = null;
            }

            internal void DetachDeaths()
            {
                foreach (var s in slots) DetachDeath(s);
            }

            private static bool RetireProjection(Slot s)
            {
                if (s.Removing)
                {
                    if (s.RemovedAt == Time.frameCount || s.Actor || s.Npc.Sosig || !s.Spawn.Removed) return false;
                    s.Spawn = null;
                    s.Actor = null;
                    return true;
                }
                if (!IdleRoot(s)) { s.IdleAt = -2; return false; }
                // Recheck after native LastDrop, even when disconnect came from a grab callback.
                if (s.IdleAt != Time.frameCount-1)
                {
                    if (s.IdleAt != Time.frameCount) s.IdleAt = Time.frameCount;
                    return false;
                }
                if (!ReferenceEquals(s.Actor,null) &&
                    (!ReferenceEquals(s.Actor,s.Npc.Sosig) || s.Spawn == null || !s.Spawn.CanRemove(s.Actor))) return false;
                if (ReferenceEquals(s.Actor,null) && s.Npc.Sosig) return false;
                s.Shop.gameObject.SetActive(false);
                if (!s.Registered) SosigNPCSpawner.All.Remove(s.Npc);
                if (ReferenceEquals(s.Actor,null)) return !s.Npc.Sosig; // activation cancelled before Spawn
                // Synchronous OnDisable may transfer ownership or replace the NPC.
                if (!ReferenceEquals(s.Actor,s.Npc.Sosig) || !s.Spawn.CanRemove(s.Actor)) return false;
                DetachDeath(s);
                s.Removing = true;
                s.RemovedAt = Time.frameCount;
                s.Actor.DestroySosig(false,true); // hands must be empty. Remove only original wearables.
                return false;
            }

            internal bool TryRestore()
            {
                bool done = true;
                foreach (var s in slots)
                {
                    if (!Valid(s)) { done = false; continue; } // owner discards scope on Hub unload
                    foreach (var till in s.Tills) HubShopRuntime.ResetDisplay(till);
                    if (!s.Visible)
                    {
                        if (s.Activated && !RetireProjection(s)) { done = false; continue; }
                        s.Activated = false;
                        if (s.Shop.gameObject.activeSelf || s.Npc.Sosig ||
                            SosigNPCSpawner.All.Count(n => ReferenceEquals(n,s.Npc)) != (s.Registered ? 1 : 0))
                            done = false;
                        continue;
                    }
                    if (s.HidOriginal && !RestoreActor(s)) { done = false; continue; }
                    if (!SameOriginal(s) || !s.Actor.isActiveAndEnabled || !s.Shop.isActiveAndEnabled ||
                        SuppressedActor(s.Actor)) done = false;
                }
                return done;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // The guest lifts a loaded, suppressed pistol, gets the real one, fires it, drops
    // the magazine and lets go. Then they send an item of their own up the tube.
    internal sealed partial class GunTrial
    {
        private readonly bool whole = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") == "handover";
        private SelfLoadingFirearm real;
        private int seed;
        private bool fired, unloaded, pulled, letGo;
        private long pulledAt, flewAt;
        private int catching;
        private Vector3 leftHandAt;

        internal FacilityDoors Doors;
        private int reader = -1, cardStep;
        private long cardAt;

        // Then the guest slides a real keycard into a reader, which opens for both.
        private bool GuestCard(long now)
        {
            if (reader < 0) reader = Doors.TrialReader(out cardDef);
            var right = player.RightInteractionHand;
            if (cardStep == 0)
            {
                if (FarGrab.TrialPull(player,cardDef.name)) { cardStep = 1; cardAt = now; }
                return false;
            }
            if (cardStep < 4) right.doNotDrop.Set(3);
            if (cardStep == 1)
            {
                if (Handovers.Sent < 4) return false;
                cardStep = 2;
                cardAt = now;
            }
            if (cardStep == 2 && now-cardAt > 700)
            {
                if (SharedItems.Primary(right.HoldingInteractable) is not { } held || !held.GetComponent<SecCard>())
                    throw new InvalidOperationException("The keycard is not in the guest's hand.");
                var skin = right.collider;
                try { right.collider = null; Doors.TrialTouch(reader,held); }
                finally { right.collider = skin; }
                cardStep = 3;
                cardAt = now;
            }
            if (cardStep == 3 && now-cardAt > 400)
            {
                cardStep = 4;
                cardAt = now;
                right.doNotDrop.Set(0);
                var solid = right.collider;
                try { right.collider = null; right.ForceDrop(); }
                finally { right.collider = solid; }
            }
            if (cardStep != 4 || !Doors.TrialOpen(reader)) return false;
            if (Handovers.Returned != 4 || Handovers.Holding != 0) throw new InvalidOperationException("The used keycard was sent back.");
            // The host sets off one of each grenade once the reader is open.
            if (BlastDisplay.Natives + BlastDisplay.StandIns != blastCount)
            {
                blastCount = BlastDisplay.Natives + BlastDisplay.StandIns;
                cardAt = now;
            }
            if (blastCount == 0 || now-cardAt < 2000) return false;
            Debug.Log("[Hand] PASS guest slid a real keycard in");
            Debug.Log($"[Blast] natives={BlastDisplay.Natives} standins={BlastDisplay.StandIns}");
            if (BlastDisplay.StandIns != 0 || BlastDisplay.Natives < 3) throw new InvalidOperationException("The guest saw a stand-in explosion.");
            Debug.Log("[Hand] PASS guest saw the game's own explosions");
            return true;
        }

        private bool counted;
        private Storable pocketed;
        private int blastCount;
        private long blastAt;
        private Queue<ItemDef> grenades;

        private bool HostBlasts(long now)
        {
            grenades ??= new Queue<ItemDef>(ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d =>
            {
                // Opening every prefab in the game fills the graphics memory.
                if (!d || !d.name.StartsWith("Grenade_", StringComparison.Ordinal)) return false;
                var handle = d.Prefab.GetHandle();
                try { return handle.Object && handle.Object.GetComponent<HandGrenade>(); }
                finally { handle.Release(); }
            }).OrderBy(d => d.name, StringComparer.Ordinal));
            if (blastAt == 0) blastAt = now + 1500;
            if (now < blastAt) return false;
            if (grenades.Count == 0) return true;
            blastAt = now + 250;
            var def = grenades.Dequeue();
            var obj = Items.SpawnItem(def, player.Head.position + Vector3.up * 40, Quaternion.identity);
            Debug.Log("[Blast] Host sets off " + def.name);
            AccessTools.Method(typeof(HandGrenade), "Start").Invoke(obj.GetComponent<HandGrenade>(), null);
            AccessTools.Method(typeof(HandGrenade), "Explode").Invoke(obj.GetComponent<HandGrenade>(), null);
            return false;
        }

        private ItemDef cardDef;
        private bool HostCard(long now)
        {
            if (reader < 0)
            {
                reader = Doors.TrialReader(out cardDef);
                var card = Items.SpawnItem(cardDef,player.Head.position+Vector3.up*.3f+Vector3.right*.35f,Quaternion.identity).GetComponent<Interactable>();
                card.Rigidbody.useGravity = false;
                shared.Register(card,true);
            }
            if (!Doors.TrialOpen(reader)) return false;
            if (Handovers.CardsOut != 0) throw new InvalidOperationException("The host still counts the used keycard as carried.");
            if (!HostBlasts(now)) return false;
            Debug.Log("[Hand] PASS guest's keycard opened the reader once");
            return true;
        }

        private static int Seed(Component item) => item.GetComponent<SerializableObjectRoot>().InstanceSeed;

        private bool GuestGun(long now)
        {
            if (Handovers.Sent == 0) return false;
            if (receivedAt == 0) { receivedAt = now; real = Handovers.LastItem.GetComponent<SelfLoadingFirearm>(); }
            long t = now-receivedAt;
            var right = player.RightInteractionHand;
            if (t < 600) return false;
            if (!dropped && (!real || SharedItems.Primary(right.HoldingInteractable) != real.GetComponent<Interactable>()))
                throw new InvalidOperationException("The gun is not in the guest's hand.");
            var well = dropped ? null : real.GetMagazineWell(0);
            if (!fired)
            {
                fired = true;
                seed = Seed(real);
                var barrel = real.GetBarrel(0);
                if (!well.CurrentMagazine || well.CurrentMagazine.RoundCount() != 3 || !barrel.chamber.Loaded() ||
                    real.GetComponentInChildren<AttachmentMount>() == null || !barrel.AttachedMuzzles.Any())
                    throw new InvalidOperationException("The real gun arrived incomplete.");
                real.Fire(barrel.chamber,barrel);
                if (!real.GetComponent<SerializableObjectRoot>().ScoreableLoot) throw new InvalidOperationException("The gun is no longer loot.");
                // The game counts what is worn and in pockets, not what is in a hand.
                pocketed = Items.SpawnItem(Named(Extra),player.Head.position+Vector3.up,Quaternion.identity).GetComponent<Storable>();
                pocketed.GetComponent<SerializableObjectRoot>().ScoreableLoot = true;
                player.pockets.AllPockets().First(p => p && p.isActiveAndEnabled && !p.Occupied && p.CanStore(pocketed,true)).Store(pocketed,false,true);
                if (CarriedLoot.Mine(player).Length != 1) throw new InvalidOperationException($"{CarriedLoot.Mine(player).Length} pieces of loot in the pocket.");
                Debug.Log("[Hand] Guest fired the real gun.");
                CheckPause(right);
            }
            if (!unloaded && t > 1200)
            {
                unloaded = true;
                if (!well.RemoveMagazine()) throw new InvalidOperationException("The magazine did not come out.");
            }
            if (!dropped && t > 2200)
            {
                dropped = true;
                right.doNotDrop.Set(0);
                var solid = right.collider;
                try { right.collider = null; right.ForceDrop(); }
                finally { right.collider = solid; }
                var own = Items.SpawnItem(Named(Extra),player.Head.position+Vector3.up,Quaternion.identity);
                var facility = Singleton<Facility>.I;
                facility.ExtractLoot(new List<Storable> { own.GetComponent<Storable>() });
                var sent = (List<CompoundObjectState>)AccessTools.Field(typeof(Facility),"extractedLoot").GetValue(facility);
                var kept = GuestTube.Own(sent);
                if (kept.Count != 1 || kept[0].Objects[0].ItemDef.GetAsset().name != Extra)
                    throw new InvalidOperationException($"The guest's own extraction kept {kept.Count} of {sent.Count}.");
                if (pocketed) { pocketed.gameObject.SetActive(false); UnityEngine.Object.Destroy(pocketed.gameObject); }
                own.SetActive(false);
                UnityEngine.Object.Destroy(own);
            }
            if (!dropped || Handovers.Returned < 2) return false;
            if (goneAt == 0) goneAt = now;
            if (now-goneAt < 1000 || !pulled && Handovers.StillFalling != 0) return false;
            int copies = UnityEngine.Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include,FindObjectsSortMode.None).Count(r => r.InstanceSeed == seed);
            if (!pulled)
            {
                if (copies != 0 || Handovers.Holding != 0) throw new InvalidOperationException($"The guest kept {copies} guns, holding={Handovers.Holding}.");
                pulled = FarGrab.TrialPull(player,"M1911A1");
                return false;
            }
            if (!letGo) right.doNotDrop.Set(3);
            if (Handovers.Sent < 2) return false;
            if (pulledAt == 0) pulledAt = now;
            if (now-pulledAt < 700) return false;
            if (!letGo)
            {
                if (SharedItems.Primary(right.HoldingInteractable) is not { } held || Seed(held) != seed)
                    throw new InvalidOperationException("The pulled gun is not in the guest's hand.");
                Debug.Log("[Hand] Guest pulled the gun from a distance.");
                letGo = true;
                real = held.GetComponent<SelfLoadingFirearm>();
                right.doNotDrop.Set(0);
                var solid = right.collider;
                try { right.collider = null; right.ForceDrop(); }
                finally { right.collider = solid; }
                // The desktop hand is close to the floor. Toss the gun so that there is time to catch it.
                var tossed = held.Rigidbody;
                tossed.position = held.transform.position = player.Head.position + player.Head.forward * .5f;
                tossed.linearVelocity = Vector3.up * 3;
            }
            if (!GuestCatch(right, now)) return false;
            if (reader < 0) Debug.Log("[Hand] PASS guest used the real gun and gave it back");
            if (!GuestCard(now)) return false;
            Handovers.All = false;
            return true;
        }

        // The host has the gun already, but here it goes on falling until a hand catches it.
        private bool GuestCatch(InteractionHand right, long now)
        {
            if (catching == 3) return Handovers.Returned >= 4;
            if (Handovers.Returned < 3) return false;
            var held = SharedItems.Primary(right.HoldingInteractable);
            if (catching == 0)
            {
                if (Handovers.StillFalling != 1 || !real || !real.gameObject.activeInHierarchy) throw new InvalidOperationException($"The gun stopped falling. left={Handovers.StillFalling}");
                var body = real.GetComponent<Interactable>().Rigidbody;
                if (flewAt == 0) { flewAt = now; leftHandAt = body.position; Debug.Log($"[Hand] Falls on at {body.linearVelocity} spin={body.angularVelocity}"); return false; }
                if (now - flewAt < 60) return false;
                if ((body.position - leftHandAt).sqrMagnitude < .0001f) throw new InvalidOperationException("The gun hangs in the air.");
                AvatarSource.PrepareDesktopHands(player);
                right.ForceGrab(real.interactable.Root, real.mainGrip, InteractionHand.GrabInput.Grip);
                Debug.Log($"[Hand] Grabs {real.interactable.Root.name} held={real.interactable.Root.IsBeingHeld} hand={right.isActiveAndEnabled}");
                right.doNotDrop.Set(5);
                catching = 1;
                flewAt = now;
                return false;
            }
            if (catching == 1)
            {
                if (Handovers.Caught == 0) return now - flewAt > 4000 ? throw new TimeoutException("The host never let the gun be caught.") : false;
                catching = 2;
                flewAt = now;
            }
            if (now - flewAt < 1000) return false;
            int copies = UnityEngine.Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include,FindObjectsSortMode.None).Count(r => r.InstanceSeed == seed);
            if (copies != 1 || Handovers.StillFalling != 0 || held != real.GetComponent<Interactable>()) throw new InvalidOperationException($"The caught gun is wrong. copies={copies} falling={Handovers.StillFalling}");
            Debug.Log("[Hand] PASS guest caught the falling gun");
            Open(right);
            catching = 3;
            return false;
        }

        // Neither the menu nor anything else stops this player's game or empties the hand.
        private void CheckPause(InteractionHand right)
        {
            var held = right.HoldingInteractable;
            void Runs(string when)
            {
                if (Pause.IsPaused || Time.timeScale == 0 || right.HoldingInteractable != held) throw new InvalidOperationException($"The game stopped {when}.");
            }
            var menu = UnityEngine.Object.FindObjectsByType<PauseMenu>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (!menu) throw new InvalidOperationException("There is no pause menu to test.");
            Pause.PauseGame();
            Runs("when it was paused");
            menu.TogglePause();
            if (!menu.gameObject.activeSelf) throw new InvalidOperationException("The menu did not open.");
            Runs("when the menu opened");
            menu.ResumeGame();
            if (menu.gameObject.activeSelf) throw new InvalidOperationException("Resume did not close the menu.");
            menu.TogglePause();
            menu.TogglePause();
            if (menu.gameObject.activeSelf) throw new InvalidOperationException("The menu button did not close the menu.");
            Runs("when the menu closed");
            Debug.Log("[Hand] PASS the menu opens over a running game");
        }

        private bool HostGun(long now)
        {
            if (!worked)
            {
                worked = true;
                var obj = HandoffTrial.TravelPistol(items,player.Head.position+Vector3.up*.3f+Vector3.right*.35f);
                real = obj.GetComponent<SelfLoadingFirearm>();
                real.SetSafetyEngaged(false);
                real.GetComponent<SerializableObjectRoot>().ScoreableLoot = true;
                real.GetComponent<Interactable>().Rigidbody.useGravity = false;
                seed = Seed(real);
                shared.Register(real.GetComponent<Interactable>(),true);
                return false;
            }
            if (!counted && CarriedLoot.Reported != 0)
            {
                counted = true;
                var before = OrderCredit.Counted;
                int loot = CarriedLoot.Reported;
                CarriedLoot.Leave(true, true);
                Handovers.TrialCredits += loot; // A later step counts them all.
                if (OrderCredit.Counted != before + 2 * loot) throw new InvalidOperationException($"Carried loot counted {OrderCredit.Counted - before} times for {loot}.");
                Debug.Log($"[Hand] PASS what the guest carries counts for the orders: {loot}");
            }
            if (reader >= 0) return HostCard(now) && !(Handovers.All = false);
            if (Handovers.Returned < 4 || Handovers.Sent < 3 || Handovers.Credited < 1 || GuestFire.TrialShots == 0) return false;
            var guns = UnityEngine.Object.FindObjectsByType<SelfLoadingFirearm>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(g => Seed(g) == seed).ToArray();
            if (guns.Length != 1 || shared.LooseId(guns[0].GetComponent<Interactable>()) == 0) throw new InvalidOperationException($"Host has {guns.Length} guns.");
            var gun = guns[0];
            if (gun.GetMagazineWell(0).CurrentMagazine || !gun.GetBarrel(0).AttachedMuzzles.Any()) throw new InvalidOperationException("The gun came back changed.");
            var loose = UnityEngine.Object.FindObjectsByType<Magazine>(FindObjectsSortMode.None).Where(m => m.name.StartsWith("M1911A1_7rd",StringComparison.Ordinal) &&
                shared.LooseId(m.GetComponent<Interactable>()) != 0).ToArray();
            if (loose.Length != 1 || loose[0].RoundCount() is < 2 or > 3) throw new InvalidOperationException($"Host has {loose.Length} loose magazines.");
            Debug.Log($"[Hand] PASS gun and magazine came back once. rounds={loose[0].RoundCount()} chamber={SharedItems.Chambered(gun)}");
            if (!counted) throw new InvalidOperationException("The guest never told what it carries.");
            if (!gun.GetComponent<SerializableObjectRoot>().ScoreableLoot) throw new InvalidOperationException("The gun came back as something else than loot.");
            HostCard(now);
            return false;
        }
    }
}

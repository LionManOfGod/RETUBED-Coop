using System;
using System.Collections.Generic;
using Footlong;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The station can connect after HubManager.Start has already applied
    // the local rescue flag. Never copy another player's flags into a guest.
    internal sealed partial class HubNpc : IDisposable
    {
        private readonly HubManager hub;
        private readonly GameObject root;
        private readonly SosigNPCSpawner npc;
        private readonly bool previous,guest,trial;
        private bool verified;
        private Sosig original;
        private Suppressed originalState;
        private float retryAt;
        internal bool HiddenTest { get; }

        internal HubNpc(bool guest,string mode,bool reuseHidden = false)
        {
            this.guest = guest;
            hub = Object.FindFirstObjectByType<HubManager>();
            root = hub.cannedMeat;
            npc = root ? root.GetComponentInChildren<SosigNPCSpawner>(true) : null;
            previous = root && root.activeSelf;
            HiddenTest = mode == "hidden";
            trial = HiddenTest || mode is "threat" or "threat-read" or "threat2" or "threat2-read";
            if (reuseHidden)
            {
                // In the isolated second join, the first disconnect already
                // restored this guest's rescued actor. Never reseed a second one.
                if (!guest || !HiddenTest || !FieldVendos.TrialProfile("Guest") ||
                    Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_REPEAT") !=
                        Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") ||
                    !previous || !HostVisible || !npc || !npc.Alive || !npc.Sosig ||
                    !npc.Sosig.enabled || SuppressedActor(npc.Sosig) || !SosigNPCSpawner.All.Contains(npc))
                    throw new InvalidOperationException("Missing original rescued guest during repeat.");
                return;
            }
            if (!trial) return;
            if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host") || !npc || previous || HostVisible)
                throw new InvalidOperationException("Expected an isolated, locked Hub before rescue.");
            if (guest && HiddenTest)
            {
                CampaignOrders.SeedRescueTrial(hub,true);
                root.SetActive(true);
                previous = true;
            }
            else if (!guest && (mode == "threat" || mode == "threat2"))
                CampaignOrders.SeedRescueTrial(hub);
        }

        internal bool Prepared
        {
            get
            {
                if (!hub || hub.gameObject.scene != SceneManager.GetActiveScene())
                    throw new InvalidOperationException("Hub changed before campaign preparation finished.");
                if (!guest || !HiddenTest) return true;
                if (!npc.Alive || !SosigNPCSpawner.All.Contains(npc)) return false;
                original = npc.Sosig;
                return original && original.enabled;
            }
        }

        internal bool HostVisible => root && CampaignOrders.CannedMeatVisible(hub);
        private string Role => guest ? "guest" : "host";

        internal bool Apply(bool? visible)
        {
            if (!root || !visible.HasValue) return !trial;
            Set(visible.Value);
            if (!trial) return true;
            if (HiddenTest)
            {
                if (visible.Value || HostVisible != guest || root.activeSelf ||
                    (guest && (!original || original != npc.Sosig || originalState == null || !originalState.Hidden)))
                    throw new InvalidOperationException("Local NPC escaped the hidden host state.");
                if (!verified) Debug.Log($"[HubNPC] PASS {Role} hidden");
                verified = true;
                return true;
            }
            if (!visible.Value || HostVisible == guest)
                throw new InvalidOperationException("Incorrect host rescue state or guest flag mutation.");
            if (!npc || !npc.Alive || !npc.isActiveAndEnabled || !SosigNPCSpawner.All.Contains(npc)) return false;
            if (!verified)
            {
                Debug.Log(guest ? "[HubNPC] PASS guest visible with local rescue locked" :
                    "[HubNPC] PASS host visible with rescue flag 2");
                verified = true;
            }
            return true;
        }

        // Keep the actor's original state if a guest joins and leaves the same
        // Hub repeatedly. Unity can spawn a replacement after the root is hidden.
        private static SosigNPCSpawner unavailable;
        private static readonly List<(SosigNPCSpawner Owner, int Scene, Suppressed State)> hidden =
            new List<(SosigNPCSpawner,int,Suppressed)>();

        static HubNpc()
        {
            SceneManager.sceneUnloaded += scene =>
            {
                hidden.RemoveAll(h => h.Scene == scene.handle);
                if (!unavailable || unavailable.gameObject.scene.handle == scene.handle) unavailable = null;
            };
        }

        internal static bool SuppressedActor(Sosig actor)
        {
            if (actor && unavailable && unavailable.Sosig == actor) return true;
            if (actor)
                foreach (var entry in hidden)
                    if (entry.State.Actor == actor) return true;
            return false;
        }

        private void Set(bool visible)
        {
            if (visible)
            {
                if (unavailable == npc) unavailable = null;
                for (int i=hidden.Count-1;i>=0;i--)
                {
                    if (hidden[i].Owner != npc) continue;
                    hidden[i].State.Restore();
                    hidden.RemoveAt(i);
                }
                if (!root.activeSelf) root.SetActive(true);
                return;
            }
            unavailable = npc;
            if (root.activeSelf)
            {
                var talk = root.GetComponentInChildren<SosigNPCConversationRuntime>(true);
                if (talk)
                {
                    HarmonyLib.AccessTools.Method(typeof(SosigNPCConversationRuntime),"EndInteraction")
                        .Invoke(talk,new object[] {false});
                    talk.CancelConversation();
                    if (talk.DialogBox) talk.DialogBox.Visible = false;
                }
                root.SetActive(false);
            }
            if (!npc || !npc.Sosig || Time.unscaledTime < retryAt) return;
            foreach (var entry in hidden)
                if (entry.State.Actor == npc.Sosig) return;
            var state = new Suppressed(npc.Sosig);
            if (state.Hidden)
            {
                hidden.Add((npc,root.scene.handle,state));
                if (HiddenTest && guest) originalState = state;
            }
            else
            {
                state.Restore();
                retryAt = Time.unscaledTime + .25f;
            }
        }

        public void Dispose()
        {
            if (!hub || !root) return;
            Set(previous);
            if (!HiddenTest || !verified) return;
            if (root.activeSelf != previous || HostVisible != guest ||
                (guest && (!original || npc.Sosig != original || !original.enabled || SuppressedActor(original) || !originalState.Restored)))
                throw new InvalidOperationException("Guest NPC did not recover on disconnect.");
            Debug.Log($"[HubNPC] PASS {Role} original visibility restored");
        }
    }
}

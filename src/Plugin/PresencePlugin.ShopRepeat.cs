using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private RepeatShopTrial repeatShop;
        private bool RepeatShopRejoining => repeatShop?.Cycle == 2;

        private void PrepareShopRepeat()
        {
            string token = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SHOP_REPEAT");
            if (string.IsNullOrEmpty(token) || !smoke || !pair) return;
            string Trial(string key) => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_" + key);
            if (!shopObserver || !shopTrial || menu || token != launchId.ToString("D") ||
                overlayTrial == shopReader || Trial("SHOP_RESCUED") != "slot" || Trial("HOST_STOCK") != "1" ||
                !string.IsNullOrEmpty(Trial("PURCHASE")) || !string.IsNullOrEmpty(Trial("SHOP_COLD")) ||
                !string.IsNullOrEmpty(Trial("STORE")) && Trial("STORE") != "0" ||
                !FieldVendos.TrialProfile(shopReader ? "Guest" : "Host"))
                throw new InvalidOperationException("Expected isolated repeated Starter slot.");
            string lab = new DirectoryInfo(profileFolder).Parent.Parent.Parent.FullName;
            repeatShop = new RepeatShopTrial(shopReader,token,Path.Combine(lab,"shop-repeat-" + token));
        }

        // Capture both routes before either observation window ends. The host's
        // exit is deliberately later than the guest's.
        private bool RepeatShopReady() => repeatShop.Ready(session);

        private void ObserveShopRepeat()
        {
            repeatShop?.Joined(session,shopHub,shopRestore);
        }

        private IEnumerator RepeatShopJoin()
        {
            long until = clock.ElapsedMilliseconds + 20000;
            while (true)
            {
                try
                {
                    CheckTrialGuestFailure(clock.ElapsedMilliseconds);
                    if (clock.ElapsedMilliseconds >= until) throw new TimeoutException("Missing shop retirement barrier.");
                    if (repeatShop.CanReconnect())
                    {
                        Connect(IPAddress.Loopback,shopReader ? new IPEndPoint(IPAddress.Loopback,28761) : null,launchId,true);
                        if (!shopReader) repeatShop.Signal("Host.listening");
                        yield break;
                    }
                }
                catch (Exception error)
                {
                    Fail(error);
                    yield break;
                }
                yield return null;
            }
        }

        // Test-only observer. Keep exact native references through both joins.
        // Never retain a disposed transport or install a second scene observer.
        private sealed class RepeatShopTrial
        {
            private readonly string role, token, folder;
            private readonly bool guest;
            private ulong local, peer;
            private bool ready, joined, retired;
            private HubManager hub;
            private Store shop;
            private SosigNPCSpawner merchant, canned;
            private Sosig seller, original;
            private StoreCheckOut[] tills;
            private Object[] parts;
            private int scene, priorActor;
            internal int Cycle { get; private set; } = 1;

            internal RepeatShopTrial(bool guest,string token,string folder)
            {
                this.guest = guest;
                this.token = token;
                this.folder = folder;
                role = guest ? "Guest" : "Host";
                CheckFolder();
                if (Directory.EnumerateFileSystemEntries(folder).Any())
                    throw new InvalidOperationException("Stale shop repeat directory.");
            }

            private void CheckFolder()
            {
                for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
                    if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Unsafe repeat barrier.");
            }

            internal void Signal(string name)
            {
                CheckFolder();
                string path = Path.Combine(folder,name);
                using (var stream = new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    var data = Encoding.ASCII.GetBytes(token);
                    stream.Write(data,0,data.Length);
                    stream.Flush(true);
                }
                File.Move(path+".tmp",path);
            }

            private bool Received(string name)
            {
                string path = Path.Combine(folder,name);
                var file = new FileInfo(path);
                if (!file.Exists) return false;
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length != token.Length ||
                    !File.ReadAllBytes(path).SequenceEqual(Encoding.ASCII.GetBytes(token)))
                    throw new InvalidOperationException("Invalid shop repeat barrier.");
                return true;
            }

            internal bool Ready(PoseSession session)
            {
                if (session == null || !session.HasPage || !session.ProfilesReady || session.Tracks.Count != 1) return false;
                ulong other = session.Tracks.Keys.Single();
                if ((session.HostEndpoint != null) != guest || session.LocalId == 0 || other == 0 ||
                    session.LocalId == other || (ready ? local != session.LocalId || peer != other :
                    local == session.LocalId || peer == other))
                    throw new InvalidOperationException("Unexpected repeated Hub route.");
                local = session.LocalId;
                peer = other;
                ready = true;
                return true;
            }

            private void SameScene()
            {
                if (!hub || SceneManager.GetActiveScene().handle != scene || hub.gameObject.scene.handle != scene ||
                    !shop || shop.gameObject.scene.handle != scene || !merchant || !canned ||
                    !HubShopRuntime.Ready(shop) || tills.Any(t => !t || t.store != shop || !HubShopRuntime.Idle(t)) ||
                    !ReferenceEquals(hub.cannedMeat.GetComponentInChildren<SosigNPCSpawner>(true),canned) ||
                    (guest && (!original || !ReferenceEquals(original,canned.Sosig) || original.Dead)))
                    throw new InvalidOperationException("Native Hub or original merchant changed during repeat.");
            }

            internal void Joined(PoseSession session,HubManager current,ShopRestoreTrial trial)
            {
                if (!ready || joined || retired || session.LocalId != local || !current || trial == null ||
                    !HubShopRuntime.Installed(!guest) || HubShopRuntime.Installed(guest) ||
                    HubShopRuntime.Pending || HubShopRuntime.Faulted || HubShopRuntime.IsBound(null) ||
                    HubShopRuntime.ReadyForSales == guest)
                    throw new InvalidOperationException("Missing active shop repeat session.");
                if (Cycle == 1)
                {
                    hub = current;
                    scene = hub.gameObject.scene.handle;
                    shop = trial.RepeatStore;
                    merchant = trial.RepeatMerchant;
                    tills = trial.RepeatTills.ToArray();
                    canned = hub.cannedMeat.GetComponentInChildren<SosigNPCSpawner>(true);
                    if (guest) original = canned.Sosig;
                }
                SameScene();
                if (!ReferenceEquals(hub,current) || !ReferenceEquals(shop,trial.RepeatStore) ||
                    !ReferenceEquals(merchant,trial.RepeatMerchant) || tills.Length != 2 ||
                    !tills.SequenceEqual(trial.RepeatTills) || !merchant.Sosig || !merchant.Sosig.body ||
                    SosigNPCSpawner.All.Count(n => ReferenceEquals(n,merchant)) != 1 ||
                    (guest && !HubNpc.SuppressedActor(original)))
                    throw new InvalidOperationException("Repeated Hub used different native objects.");
                seller = merchant.Sosig;
                if (seller.GetInstanceID() == priorActor)
                    throw new InvalidOperationException("Reused a retired projected actor.");
                priorActor = seller.GetInstanceID();
                parts = seller.body.links.Cast<Object>().Concat(seller.body.wearing.Cast<Object>()).Append(seller.body).ToArray();
                joined = true;
                Debug.Log($"[ShopRepeat] joined role={role} cycle={Cycle} scene={scene} store={shop.GetInstanceID()} merchant={merchant.GetInstanceID()} actor={priorActor} tills=2");
            }

            private void CheckRetirement()
            {
                SameScene();
                if (HubShopRuntime.Pending || HubShopRuntime.Faulted || HubShopRuntime.ReadyForSales ||
                    HubShopRuntime.Installed(true) || HubShopRuntime.Installed(false) || !HubShopRuntime.IsBound(null) ||
                    seller || merchant.Sosig || parts.Any(part => part) || shop.gameObject.activeSelf ||
                    tills.Any(t => t.isActiveAndEnabled) || hub.cannedMeat.activeSelf != guest ||
                    (guest && (!original.enabled || HubNpc.SuppressedActor(original))))
                    throw new InvalidOperationException("Hub shop observer or projected actor survived disconnect.");
            }

            internal void Retired()
            {
                if (!joined || retired) throw new InvalidOperationException("Unexpected Hub shop retirement.");
                CheckRetirement();
                retired = true;
                Debug.Log($"[ShopRepeat] PASS retired role={role} cycle={Cycle} scene={scene} store={shop.GetInstanceID()} merchant={merchant.GetInstanceID()} neutral=True actorGone=True tills=2");
                if (Cycle == 1) Signal(role+".retired");
            }

            internal bool CanReconnect()
            {
                if (Cycle != 1 || !retired) throw new InvalidOperationException("Unexpected repeated Hub join.");
                CheckFolder();
                if (!Received("Host.retired") || !Received("Guest.retired") || (guest && !Received("Host.listening"))) return false;
                CheckRetirement();
                ready = joined = retired = false;
                Cycle++;
                return true;
            }
        }
    }
}

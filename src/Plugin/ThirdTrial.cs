using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using UnityEngine;

namespace RetubedCoop
{
    // Desktop-only. The launcher creates a new sibling of PairHost, PairGuest and
    // PairObserver. Publish stream IDs, never campaign credentials or room keys.
    internal sealed class ThirdTrial
    {
        private readonly string folder, role;
        private readonly PoseSession session;
        private readonly HashSet<string> sent = new();
        private ulong authority, viewer;
        internal ulong Actor { get; private set; }
        internal bool Passive => role == "Observer";
        internal bool BeltArmed { get; private set; }
        private bool bound, parked, receipt, returned, stacked;
        private uint lastPose;
        private int fresh;
        private long armedAt;
        private PlayerView.ThirdSnapshot rendered;

        internal static ThirdTrial Prepare(PoseSession session, Guid id, bool campaign, bool pair, bool menu)
        {
            string key = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_THIRD");
            if (string.IsNullOrEmpty(key)) return null;
            string role = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_ROLE");
            bool host = session.HostEndpoint == null;
            if (!campaign || !pair || menu || key != id.ToString("D") || role is not ("Host" or "Guest" or "Observer") ||
                !FieldVendos.TrialProfile(role) || host != (role == "Host") || session.LocalId == 0 ||
                !session.LocalEndpoint.Address.Equals(IPAddress.Loopback) ||
                !host && !session.HostEndpoint.Equals(new IPEndPoint(IPAddress.Loopback,28761)) ||
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SEED") != "-2000510018")
                throw new InvalidOperationException("Invalid third client trial.");
            foreach (string flag in new[] {"DISCONNECT","REPAIR","HAND_STACK","OUTFIT_LOSS"})
            {
                string value = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_"+flag);
                if (role == "Observer" ? !string.IsNullOrEmpty(value) : value != (flag == "REPAIR" ? "3" : "1"))
                    throw new InvalidOperationException("Wrong third client role settings.");
            }
            return new ThirdTrial(session,role,key);
        }

        private ThirdTrial(PoseSession session,string role,string key)
        {
            this.session = session;
            session.BurstPayment = role != "Observer" && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_BURST_PAYMENT") == "1";
            this.role = role;
            var profile = new DirectoryInfo(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA"));
            var lab = profile.Parent.Parent.Parent;
            folder = Path.Combine(lab.FullName,"third-"+key);
            if (lab.Parent.Name != "build" || !Directory.Exists(folder) ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Invalid third client barrier directory.");
            Publish("id");
            Debug.Log($"[Third] Bound role={role} player={session.LocalId} port={session.LocalEndpoint.Port} session={key}");
        }

        private void Publish(string what)
        {
            if (!sent.Add(what)) return;
            string path = Path.Combine(folder,role+"."+what);
            using (var file = new FileStream(path+".new",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var bytes = Encoding.ASCII.GetBytes(session.LocalId.ToString(CultureInfo.InvariantCulture));
                file.Write(bytes,0,bytes.Length);
            }
            File.Move(path+".new",path);
        }

        private ulong Read(string name)
        {
            string path = Path.Combine(folder,name);
            if (!File.Exists(path)) return 0;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                !ulong.TryParse(File.ReadAllText(path),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) || id == 0)
                throw new InvalidDataException("Invalid third client identity.");
            return id;
        }

        private bool Roster()
        {
            if (bound) return true;
            authority = Read("Host.id");
            Actor = Read("Guest.id");
            viewer = Read("Observer.id");
            if (authority == 0 || Actor == 0 || viewer == 0) return false;
            if (authority == Actor || Actor == viewer || authority == viewer ||
                (Passive ? viewer : role == "Host" ? authority : Actor) != session.LocalId)
                throw new InvalidOperationException("Third client identities overlap.");
            bound = true;
            return true;
        }

        internal bool ReadyToTravel(long now)
        {
            if (!Roster() || session.Tracks.Count != 2 || !session.ProfilesReady ||
                !session.ThirdReady(Actor,viewer,now)) return false;
            return true;
        }

        internal void Depart() =>
            Debug.Log($"[Third] Roster host={authority} guest={Actor} observer={viewer}");

        internal bool StartPause(AvatarSource appearance, SharedItems shared, long now, Wallets wallets)
        {
            if (!Roster()) return false;
            if (armedAt == 0) armedAt = now;
            if (role == "Host")
            {
                if (!BeltArmed)
                {
                    shared.CheckDisconnect(now,Actor);
                    session.FundBurst(Actor,wallets);
                    BeltArmed = true;
                    Publish("belt");
                }
                return true;
            }
            if (now-armedAt > 15000) throw new TimeoutException("Waiting for third client stack verification.");
            if (!stacked)
            {
                if (Read("Host.belt") != authority || Read("Observer.ready") != viewer) return false;
                if (session.BurstPayment && session.LocalBalance != 100) return false;
                appearance.DrawTetherTrial();
                stacked = true;
            }
            if (session.BurstPayment && session.LocalBalance != 50) return false;
            return Read("Host.stack") == authority && Read("Observer.stack") == viewer;
        }

        internal bool Finished()
        {
            if (role == "Host" && (!receipt || fresh < 10)) return false;
            if (Passive && !returned) return false;
            Publish("done");
            return Read("Guest.done") == Actor && Read("Observer.done") == viewer && Read("Host.done") == authority;
        }

        internal void Observe(long now,Dictionary<ulong,PlayerView> views)
        {
            if (!session.Playing || role == "Guest") return;
            if (!Roster() || session.StageNumber != 0 || session.CampaignSeed != -2000510018)
                throw new InvalidOperationException("Invalid third client facility.");
            ulong partner = Passive ? authority : viewer;
            if (!session.Tracks.TryGetValue(partner,out var tracker) || now-tracker.ReceivedAt > 1000)
            {
                if (session.Parked(partner) || sent.Contains("ready") || BeltArmed)
                    throw new InvalidOperationException("Third client lost continuous tracking.");
                return;
            }
            bool frozen = session.Parked(Actor);
            if (!views.TryGetValue(Actor,out var view) || !session.Looks.TryGetValue(Actor,out var look) ||
                !look.Seen[0] || !view.Dressed) return;
            if (!frozen && !parked)
            {
                if (Passive && views.TryGetValue(authority,out var hostView) && hostView.Dressed) Publish("ready");
                if (look.RightStack != 2 || look.RemovedGear != 0) return;
                if (Passive && rendered?.Sequence != look.Sequence[0]) rendered = view.CaptureThird(look);
                Publish("stack");
                return;
            }
            if (frozen)
            {
                if (!parked)
                {
                    if (!sent.Contains("stack")) throw new InvalidOperationException("No complete third client stack.");
                    parked = true;
                    if (Passive)
                    {
                        rendered.RequireCurrent(look);
                        Debug.Log($"[Third] rendered owner={Actor} seq={look.Sequence[0]} stamp={look.EquipmentStamp} rightStack=2");
                    }
                }
                if (receipt || look.RemovedGear == 0) return;
                if (Passive)
                {
                    session.ThirdNotice(Actor,look);
                    if (!rendered.Destroyed(view,look)) return;
                    Debug.Log($"[Third] removed owner={Actor} seq={look.Sequence[0]} stamp={look.EquipmentStamp} mask={look.RemovedGear}");
                }
                else session.ThirdReceipt(Actor,look);
                receipt = true;
                return;
            }
            if (!receipt || !session.Tracks.TryGetValue(Actor,out var resumed))
                throw new InvalidOperationException("Missing third client transfer.");
            if (fresh == 0 || unchecked((int)(resumed.Latest.Sequence-lastPose)) > 0)
            {
                lastPose = resumed.Latest.Sequence;
                fresh++;
            }
            if (!Passive || returned || fresh < 10 || !rendered.Redrawn(view,look)) return;
            returned = true;
            Debug.Log($"[Third] returned owner={Actor} seq={look.Sequence[0]} stamp={look.EquipmentStamp}");
        }
    }
}

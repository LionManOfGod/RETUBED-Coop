using System;
using System.IO;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class CampaignTransit
    {
        private Action interruptTrial;

        private bool TornTrial(string phase) =>
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TORN") == session.ToString("D") &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == phase &&
            FieldVendos.TrialProfile(storage == null ? "Guest" : "Host");

        // The original files stay intact. Only this private copy can be
        // interrupted, once during staging or after validating the destination.
        private void ProbeIncomplete(Snapshot saved,byte[] bytes,bool recovery)
        {
            string root = Path.Combine(Path.GetTempPath(),"coop-transit-"+Guid.NewGuid().ToString("N"));
            var copy = new CampaignTransit(root,session,profile,storage,
                new System.Collections.Generic.List<SharedItems.Carry>(),squad,false);
            Guid key = saved.Transition.Value;
            int half = bytes.Length / 2;
            string path;
            using (var stream = TransitCheckpoint.BeginStage(copy.directory,key,bytes))
            {
                path = stream.Name;
                stream.Write(bytes,0,recovery ? bytes.Length : half);
                stream.Flush(true);
            }
            bool interrupted = !recovery;
            copy.interruptTrial = () =>
            {
                if (!recovery || interrupted) throw new InvalidOperationException("Unexpected promotion attempt.");
                using var stream = File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None);
                stream.SetLength(half);
                stream.Flush(true);
                interrupted = true;
            };
            var checkpoint = TransitCheckpoint.Find(copy.directory,key);
            try
            {
                copy.Prepare(key,saved.Stage,saved.Seed,saved.RoomEligibility);
                throw new InvalidOperationException("Accepted an incomplete travel file.");
            }
            catch (InvalidDataException error) when (error.Message == "Incomplete or unverified staged checkpoint.")
            {
                if (!interrupted || copy.resume != null || copy.pending != null || copy.preparedHealth != null ||
                    copy.trialHealth != null || copy.carried.Count != 0 || copy.Recovery != Guid.Empty ||
                    File.Exists(checkpoint.Final) || !File.ReadAllBytes(path).SequenceEqual(bytes.Take(half)))
                    throw new InvalidOperationException("Failed travel published partial state.");
                Debug.Log($"[Transit] PASS torn file step={saved.Stage} host={saved.Host} recovery={recovery} key={key:N} bytes={half}/{bytes.Length}");
            }
            finally
            {
                File.Delete(path);
                Directory.Delete(copy.directory);
                Directory.Delete(root);
            }
        }

        private bool replacementRefused;
        internal bool ProbeReplacement(PoseSession pair,bool guest)
        {
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_REPLACEMENT") != session.ToString("D"))
                return false;
            if (!CampaignTravel.RestartTrial || !FieldVendos.TrialProfile(guest ? "Guest" : "Host") ||
                !pair.LocalEndpoint.Address.Equals(System.Net.IPAddress.Loopback) || pair.CampaignSeed.HasValue)
                throw new InvalidOperationException("Invalid replacement trial.");
            var folder = new DirectoryInfo(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA"));
            string marker = Path.Combine(folder.Parent.Parent.Parent.FullName,"replacement-"+session.ToString("N"));
            if (guest)
            {
                if (!File.Exists(marker)) return false;
                if (File.ReadAllText(marker) != pair.LocalId.ToString())
                    throw new InvalidOperationException("Unexpected replacement peer.");
                Debug.Log($"[Transit] PASS replacement stayed in Hub stream={pair.LocalId}");
                return true;
            }
            if (replacementRefused) return true;
            if (!pair.ProfilesReady || pair.Tracks.Count == 0 || !pair.HasPage || !PreparedPartyMatches()) return false;
            if (!TrialPair || pair.Tracks.Count != 1 || storage.TravelParty().Length != 1)
                throw new InvalidOperationException("Expected one replacement.");
            CheckPartyRefusal(pair,true);
            using (var stream = new FileStream(marker+".new",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                var bytes = Encoding.ASCII.GetBytes(pair.Tracks.Keys.Single().ToString());
                stream.Write(bytes,0,bytes.Length);
            }
            File.Move(marker+".new",marker);
            replacementRefused = true;
            return true;
        }

        // The host has joined its squad, but the first Hub Pump has not run.
        // Use the actual empty roster and the unmodified recovery file.
        internal void ProbeMissingGuest(PoseSession pair)
        {
            if (!TrialPair || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_MISSING_GUEST") != session.ToString("D"))
                return;
            CheckPartyRefusal(pair,false);
        }

        private void CheckPartyRefusal(PoseSession pair,bool replacement)
        {
            var host = squad.StandingMember(pair.LocalId);
            int count = replacement ? 1 : 0;
            if (host == null || !Requested || pair.Tracks.Count != count || storage.TravelParty().Length != count ||
                Recovery == Guid.Empty || resume != null || pending != null || preparedHealth != null ||
                trialHealth != null || carried.Count != 0 || !PreparedPartyMatches())
                throw new InvalidOperationException("Expected unprepared host with the trial roster.");

            var file = TransitCheckpoint.Find(directory);
            string source = file.Staged ? Directory.GetFiles(directory).Single(path =>
                path.EndsWith(".json.new",StringComparison.OrdinalIgnoreCase)) : file.Final;
            using var guard = File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read);
            byte[] before = file.Read();
            var json = new UTF8Encoding(false,true).GetString(before).TrimStart('\uFEFF');
            var original = JsonConvert.DeserializeObject<Snapshot>(json,SaveManager.GetJsonSettings());
            if (original == null || !original.Host || original.Owner != profile || original.Version != 4 ||
                original.Transition != file.Key || file.Key != Recovery || !ValidParty(original) ||
                original.Guests.Length != 1 || original.Guests[0] == Guid.Empty || original.Guests[0] == profile)
                throw new InvalidDataException("Expected one missing guest in the host checkpoint.");

            if (replacement && (storage.TravelParty().Single() == original.Guests[0] ||
                storage.TravelParty().Single() == Guid.Empty || storage.TravelParty().Single() == profile))
                throw new InvalidOperationException("Expected a different authenticated guest.");
            float health = host.Health;
            uint revision = host.State.Revision;
            if (TryPrepareHost() || resume != null || pending != null || preparedHealth != null ||
                trialHealth != null || carried.Count != 0 || Recovery != file.Key ||
                host.Health != health || host.State.Revision != revision ||
                !File.Exists(source) || TransitCheckpoint.Find(directory).Staged != file.Staged ||
                !before.SequenceEqual(file.Read()))
                throw new InvalidOperationException("Missing guest prepared or changed host recovery.");
            using var hash = System.Security.Cryptography.SHA256.Create();
            string digest = BitConverter.ToString(hash.ComputeHash(before)).Replace("-","");
            if (replacement)
                Debug.Log($"[Transit] PASS replacement refused stream={pair.Tracks.Keys.Single()} step={original.Stage} staged={file.Staged} sha256={digest}");
            else Debug.Log($"[Transit] PASS missing guest refused step={original.Stage} staged={file.Staged} sha256={digest}");
        }

        // Exercise the native reader with a different Load argument, never edit
        // the staged bytes or the session decision. The real Load follows.
        internal void ProbeStagedGuest(Guid key,int stage,int seed,uint rooms)
        {
            if (storage != null || !FieldVendos.TrialProfile("Guest") ||
                resume != null || pending != null || Recovery != Guid.Empty)
                throw new InvalidOperationException("Expected an isolated guest before transit recovery.");
            var file = TransitCheckpoint.Find(directory,key);
            if (!file.Staged) return;
            string source = Directory.GetFiles(directory).Single(path =>
                Path.GetFileName(path).StartsWith(key.ToString("N")+".",StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".json.new",StringComparison.OrdinalIgnoreCase));
            using var guard = File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read);
            byte[] before = file.Read(); // Also verifies the digest in the staged name.
            var json = new UTF8Encoding(false,true).GetString(before).TrimStart('\uFEFF');
            var original = JsonConvert.DeserializeObject<Snapshot>(json,SaveManager.GetJsonSettings());
            if (original == null || original.Version != 4 || original.Host || original.Transition != key ||
                original.RoomEligibility != rooms || original.RescueRoomEligible != ((rooms & 1u) != 0))
                throw new InvalidDataException("Expected a matching staged v4 guest checkpoint.");

            uint wrong = rooms ^ 16u; // Hoarding Meat differs, Canned Meat still agrees.
            try { Prepare(key,stage,seed,wrong); }
            catch (InvalidDataException ex) when (ex.Message == "Recovery requires the original campaign, host and party.")
            {
                if (resume != null || pending != null || Recovery != Guid.Empty || File.Exists(file.Final) ||
                    !File.Exists(source) || !TransitCheckpoint.Find(directory,key).Staged ||
                    !before.SequenceEqual(file.Read()))
                    throw new InvalidDataException("Guest rejection changed the staged checkpoint.");
                string hash = Path.GetFileName(source).Split('.')[1];
                Debug.Log($"[Transit] PASS staged guest rejected mask={wrong} kept={rooms} key={key:N} sha={hash}");
                return;
            }
            throw new InvalidOperationException("Guest accepted a different merchant decision.");
        }
    }
}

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

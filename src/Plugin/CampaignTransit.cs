using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Footlong;
using Footlong.Serialization;
using Newtonsoft.Json;
using UnityEngine;

namespace RetubedCoop
{
    // Each PC owns its native player state. Only the host retains a manifest
    // of the separate guest leases already staged in campaign accounts.
    internal sealed partial class CampaignTransit
    {
        internal sealed class Lease
        {
            public Guid Owner;
            public int Index, Required;
            public string Record;
            public Side Slot;
            public uint Content;
            public bool HasGripPose;
            public Vector3 Offset, GripOffset;
            public Quaternion Rotation, GripRotation;
        }

        // Read the original token before Json.NET can coerce a quoted version.
        private sealed class VersionConverter : JsonConverter
        {
            public override bool CanConvert(Type type) => type == typeof(int);
            public override object ReadJson(JsonReader reader,Type type,object existing,JsonSerializer serializer)
            {
                if (reader.TokenType != JsonToken.Integer || reader.Value is not long value ||
                    value < 1 || value > 4)
                    throw new InvalidDataException("Invalid campaign checkpoint version.");
                return (int)value;
            }
            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer) =>
                writer.WriteValue((int)value);
        }

        // Json.NET otherwise accepts numbers and quoted strings as booleans.
        private sealed class RescueDecisionConverter : JsonConverter
        {
            public override bool CanConvert(Type type) => type == typeof(bool?);
            public override object ReadJson(JsonReader reader,Type type,object existing,JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Boolean) return (bool)reader.Value;
                if (reader.TokenType == JsonToken.Null) return null;
                throw new InvalidDataException("Invalid rescue room decision.");
            }
            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer)
            {
                if (value == null) writer.WriteNull();
                else writer.WriteValue((bool)value);
            }
        }

        private sealed class EligibilityConverter : JsonConverter
        {
            public override bool CanConvert(Type type) => type == typeof(uint?);
            public override object ReadJson(JsonReader reader,Type type,object existing,JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return null;
                if (reader.TokenType != JsonToken.Integer || reader.Value is not long value ||
                    value < 0 || value > uint.MaxValue || !PoseSession.ValidStageValue((uint)value))
                    throw new InvalidDataException("Invalid campaign room eligibility.");
                return (uint)value;
            }
            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer)
            {
                if (value == null) writer.WriteNull();
                else writer.WriteValue((uint)value);
            }
        }

        private sealed class Snapshot
        {
            [JsonConverterAttribute(typeof(VersionConverter))]
            public int Version;
            public int Stage, Seed, Biome, Floor, LevelSeed;
            public Guid? Transition;
            public Guid Owner;
            public bool Host;
            public string Level;
            public uint? Route;
            [JsonConverterAttribute(typeof(RescueDecisionConverter))]
            public bool? RescueRoomEligible;
            [JsonConverterAttribute(typeof(EligibilityConverter))]
            public uint? RoomEligibility;
            public FacilityRun.Config Config;
            public CompletedLevel[] Completed;
            public int TotalScore;
            public SavedPlayerState Player;
            public Guid[] Guests;
            public float[] Health;
            public Lease[] Leases;
        }

        // Even v1 writers emitted both arrays. Guest files contain no party state.
        private static bool ValidParty(Snapshot saved)
        {
            if (saved.Guests == null || saved.Leases == null) return false;
            if (!saved.Host) return saved.Guests.Length == 0 && saved.Leases.Length == 0 && saved.Health == null;
            return saved.Health != null && saved.Health.Length == saved.Guests.Length + 1 &&
                saved.Health.All(value => value > 0 && !float.IsInfinity(value)) &&
                saved.Leases.All(entry => entry != null);
        }

        private readonly string directory;
        private readonly Guid session, profile;
        private readonly CampaignStorage storage;
        private readonly List<SharedItems.Carry> carried;
        private string pending;
        private readonly Squad squad;
        private Snapshot resume;
        private Squad.TravelHealthBatch preparedHealth;
        internal bool PreparedHealthValid() =>
            storage == null || !Requested || preparedHealth?.Valid == true;
        internal Guid Recovery { get; private set; }
        internal int ResumeStage => resume?.Stage ?? 0;
        internal uint? SavedRoute => resume?.Route;
        internal uint? SavedRoomEligibility => resume?.RoomEligibility;
        internal bool? SavedRescueRoomEligible => resume?.RescueRoomEligible;
        internal bool Requested { get; }
        // A cancelled pull may retry only with the original checkpoint owners.
        // Prepare will rebind any changed stream IDs from the saved leases.
        internal bool PreparedPartyMatches() =>
            !Requested || (storage.RecoveryMembersReady(squad) &&
                (resume == null || resume.Guests.SequenceEqual(storage.TravelParty())));
        internal FacilityRun.Config Config => resume.Config;

        internal CampaignTransit(string folder,Guid session,Guid profile,CampaignStorage storage,List<SharedItems.Carry> carried,Squad squad,bool request)
        {
            directory = Path.Combine(folder,"transit");
            this.session = session;
            this.profile = profile;
            this.storage = storage;
            this.carried = carried;
            this.squad = squad;
            Requested = request;
            if (request) Recovery = TransitCheckpoint.Find(directory).Key;
        }

        // A stage-specific name lets both peers locate the same transition
        // without recording the session key in a filename or player record.
        private string Key(int stage)
        {
            using var digest = System.Security.Cryptography.SHA256.Create();
            var bytes = digest.ComputeHash(Encoding.UTF8.GetBytes("travel/" + session.ToString("N") + "/" + stage));
            return BitConverter.ToString(bytes,0,16).Replace("-","");
        }

        // The two desktop processes are restarted from copies with the same
        // account owners. Compare stream tags only within this transition.
        private (Squad.Member Player,float Health,uint Revision)[] trialHealth;
        private bool TrialPair => storage != null && FieldVendos.TrialProfile("Host") &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRAVEL_HEALTH") ==
            Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION");

        private void VerifyTrialStreams(Snapshot snapshot, bool restore)
        {
            var members = storage.TrialTravelMembers(snapshot.Guests);
            if (members.Length != 2 || members[0] == members[1] || carried.Count < 3 ||
                carried.Any(entry => entry.Owner != members[1]))
                throw new InvalidOperationException("Missing trial pair or guest lease.");
            using var hash = System.Security.Cryptography.SHA256.Create();
            string Tag(ulong id) => BitConverter.ToString(hash.ComputeHash(
                snapshot.Transition.Value.ToByteArray().Concat(BitConverter.GetBytes(id)).ToArray()),0,16).Replace("-","");
            if (restore)
            {
                for (int i = 0; i < members.Length; i++)
                {
                    var member = squad.StandingMember(members[i]);
                    if (member == null || member != trialHealth[i].Player || member.Health != snapshot.Health[i] ||
                        member.State.Health != snapshot.Health[i] || member.State.Revision != unchecked(trialHealth[i].Revision + 1u))
                        throw new InvalidOperationException("Expected exactly one travel health update.");
                }
                if (trialHealth[0].Health == snapshot.Health[0])
                    throw new InvalidOperationException("Expected a distinct Hub and saved host health.");
            }
            Debug.Log($"[Transit] Trial streams step={snapshot.Stage} key={snapshot.Transition.Value:N} host={Tag(members[0])} guest={Tag(members[1])} leases={carried.Count} applied={restore}");
        }

        internal void Stage(FacilityRun.Level next,int stage,uint roomEligibility)
        {
            var run = Facility.Run;
            var player = FLSceneManager.PlayerStateBetweenScenes;
            if (pending != null || stage <= 0 || next == null || run == null)
                throw new InvalidOperationException("Missing or overlapping campaign transition.");
            string key = Key(stage);
            var save = new Snapshot {
                Transition=Guid.ParseExact(key,"N"), Version=4, Route=CampaignTravel.RouteOptions(run), Completed=Scores(run), TotalScore=run.GetTotalScore(),
                RescueRoomEligible=(roomEligibility & 1u) != 0, RoomEligibility=roomEligibility,
                Stage=stage, Seed=run.seed, Biome=next.pointer.biome, Floor=next.pointer.stage,
                LevelSeed=next.seed, Level=next.level.RefId, Config=run.config, Owner=profile,
                Host=storage != null, Player=player,
                Guests=storage?.TravelParty() ?? Array.Empty<Guid>(),
                Leases=storage?.TravelLeases(carried) ?? Array.Empty<Lease>()
            };
            save.Health = storage?.TravelHealth(squad,save.Guests);
            var settings = SaveManager.GetJsonSettings();
            // Only bytes that passed the complete native round trip can be staged.
            string json = JsonConvert.SerializeObject(save,settings);
            var restored = JsonConvert.DeserializeObject<Snapshot>(json,settings);
            if (restored == null || restored.Transition != save.Transition || restored.Version != save.Version || restored.Stage != stage || restored.Seed != run.seed ||
                restored.RescueRoomEligible != save.RescueRoomEligible || restored.RoomEligibility != save.RoomEligibility ||
                restored.Biome != next.pointer.biome || restored.Floor != next.pointer.stage || restored.LevelSeed != next.seed ||
                restored.Route != save.Route || restored.Level != next.level.RefId || restored.Owner != profile || restored.Host != save.Host ||
                restored.Config?.campaign.RefId != run.config.campaign.RefId ||
                !ValidParty(restored) || !restored.Guests.SequenceEqual(save.Guests) || restored.Leases.Length != carried.Count ||
                JsonConvert.SerializeObject(restored.Player,settings) != JsonConvert.SerializeObject(player,settings))
                throw new InvalidDataException("Lost campaign state while saving travel.");
            VerifyScores(run,restored);
            var rebound = storage?.BindTravel(restored.Leases);
            var bytes = Encoding.UTF8.GetBytes(json);
            if (TornTrial("write")) ProbeIncomplete(save,bytes,false);
            var file = TransitCheckpoint.Stage(directory,save.Transition.Value,bytes);
            file.Promote();
            pending = file.Final;
            if (rebound != null)
            {
                carried.Clear();
                carried.AddRange(rebound);
            }
            if (TrialPair &&
                Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TRANSIT") == "write")
                VerifyTrialStreams(restored,false);
            FLSceneManager.PlayerStateBetweenScenes = restored.Player;
            Debug.Log($"[Transit] Saved scores levels={save.Completed.Length} total={save.TotalScore}");
            Debug.Log($"[Transit] Saved {key} step={stage} seed={run.seed} destination={save.Level} levelSeed={next.seed} native={player!=null} leases={carried.Count}");
        }

        internal void Prepare(Guid key,int stage,int seed,uint? hostEligibility = null)
        {
            if (!TryPrepare(key,stage,seed,hostEligibility))
                throw new InvalidDataException("Recovery requires the original campaign, host and party.");
        }

        internal bool TryPrepareHost() => Requested && storage != null && TryPrepare(Recovery,0,0,null);

        private bool TryPrepare(Guid key,int stage,int seed,uint? hostEligibility)
        {
            var file = TransitCheckpoint.Find(directory,storage == null ? key : (Guid?)null);
            if (file.Key != key) throw new InvalidDataException("Campaign transition changed.");
            var json = new UTF8Encoding(false,true).GetString(file.Read()).TrimStart('\uFEFF');
            var saved = JsonConvert.DeserializeObject<Snapshot>(json,SaveManager.GetJsonSettings());
            if (saved == null || saved.Owner != profile || saved.Host != (storage != null) || !ValidParty(saved) ||
                !TransitEligibility.Valid(saved.Version,saved.RescueRoomEligible,saved.RoomEligibility,
                    storage == null,hostEligibility) ||
                (saved.Transition.HasValue && saved.Transition != key) ||
                ((file.Staged || saved.Version >= 3) && (saved.Version < 2 || saved.Transition != key || !saved.Route.HasValue ||
                    (file.Staged && saved.Player == null))) ||
                saved.Config == null || !saved.Config.isMultiLevelRun || saved.Stage < 1 || saved.Stage > 65535 ||
                (storage == null && (saved.Stage != stage || saved.Seed != seed)))
                throw new InvalidDataException("Recovery requires the original campaign, host and party.");
            // The first pull has no prepared snapshot yet. Missing or different
            // guests are a retryable Hub condition, even on that first pull.
            if (storage != null && !saved.Guests.SequenceEqual(storage.TravelParty()))
            {
                Debug.LogWarning("[Transit] Waiting for the original party before recovery.");
                return false;
            }
            saved.Config.randomizeSeed = false;
            saved.Config.seed = saved.Seed;
            var run = CampaignTravel.PreviewCheckpoint(saved.Config,saved.Route);
            run.currentStage = new FacilityRun.StagePointer(saved.Biome,saved.Floor);
            var next = FindLevel(run,run.currentStage);
            if (next == null || next.level.RefId != saved.Level || next.seed != saved.LevelSeed)
                throw new InvalidDataException("Saved destination no longer matches installed content.");
            RestoreScores(run,saved);
            if (interruptTrial == null && TornTrial("read"))
                ProbeIncomplete(saved,file.Read(),true);
            SharedItems.Carry[] leases = null;
            var health = preparedHealth;
            var evidence = trialHealth;
            if (storage != null)
            {
                leases = storage.BindTravel(saved.Leases);
                if (CampaignTravel.RestartTrial && TrialPair)
                    evidence = storage.TrialTravelMembers(saved.Guests).Select(squad.StandingMember)
                        .Select(member => (member,member.Health,member.State.Revision)).ToArray();
                health = storage.PrepareTravelHealth(squad,saved.Guests,saved.Health);
            }
            if (file.Staged)
            {
                interruptTrial?.Invoke();
                file.Promote();
                Debug.Log($"[Transit] Recovered verified staged checkpoint step={saved.Stage} host={saved.Host}");
            }
            // Do not publish leases or deferred health if promotion failed.
            if (leases != null)
            {
                preparedHealth = health;
                trialHealth = evidence;
                carried.Clear();
                carried.AddRange(leases);
            }
            resume = saved;
            Recovery = key;
            pending = file.Final;
            return true;
        }

        internal void RestoreRun()
        {
            var run = Facility.Run;
            run.currentStage = new FacilityRun.StagePointer(resume.Biome,resume.Floor);
            if (run.seed != resume.Seed || run.GetCurrentLevel().seed != resume.LevelSeed ||
                run.GetCurrentLevel().level.RefId != resume.Level)
                throw new InvalidDataException("Wrong campaign recovery destination.");
            RestoreScores(run,resume);
            // Only an accepted host pull reaches this point. The guest supplies
            // its own native state and receives health from the host as usual.
            if (storage != null)
            {
                if (preparedHealth == null) throw new InvalidOperationException("Missing prepared travel health.");
                if (trialHealth != null && trialHealth.Any(entry => entry.Player.Health != entry.Health ||
                    entry.Player.State.Revision != entry.Revision))
                    throw new InvalidOperationException("Hub health changed before accepted launch.");
                preparedHealth.Apply();
                if (trialHealth != null)
                {
                    VerifyTrialStreams(resume,true);
                    trialHealth = null;
                }
            }
            FLSceneManager.BeforeSceneExit += SupplyPlayer;
            Debug.Log($"[Transit] Resuming {Recovery:N} step={resume.Stage} seed={run.seed} destination={resume.Level} levelSeed={resume.LevelSeed} leases={carried.Count}");
        }

        private void SupplyPlayer()
        {
            Detach();
            FLSceneManager.PlayerStateBetweenScenes = resume.Player;
            Debug.Log("[Transit] Supplied native player state before loading.");
        }

        internal void Detach() => FLSceneManager.BeforeSceneExit -= SupplyPlayer;

        internal void AbandonPrevious()
        {
            if (storage == null || Requested || !Directory.Exists(directory)) return;
            TransitCheckpoint.Abandon(directory);
        }

        internal void VerifyTrialWear(Player player)
        {
            if (resume?.Player?.Wearables == null || resume.Player.Wearables.Length != 2)
                throw new InvalidDataException("Missing original guest wearables.");
            var actual = player.SaveWearables();
            foreach (var item in resume.Player.Wearables)
            {
                var source = item.State.Objects[0];
                var worn = actual.Single(w => w.Slot == item.Slot).State.Objects[0];
                if (source.InstanceSeed != worn.InstanceSeed || worn.ItemDef.RefId != source.ItemDef.RefId)
                    throw new InvalidDataException("Restored a different guest wearable.");
            }
            Debug.Log("[Transit] PASS original guest rig and belt identities.");
        }

        internal bool DeferArrivalTrial;

        internal void Arrived(bool nextLoad = false)
        {
            if (pending == null) return;
            if (DeferArrivalTrial && !nextLoad)
            {
                Debug.Log("[Transit] Deferring guest checkpoint retirement until next Load.");
                return;
            }
            if (resume?.Version >= 2)
            {
                VerifyScores(Facility.Run,resume);
                Debug.Log($"[Transit] Restored scores levels={resume.Completed.Length} total={resume.TotalScore}");
            }
            File.Delete(pending);
            if (DeferArrivalTrial)
            {
                if (File.Exists(pending)) throw new IOException("Prior guest checkpoint still present.");
                Debug.Log("[Transit] PASS next Load retired prior guest checkpoint.");
                DeferArrivalTrial = false;
            }
            pending = null;
            resume = null;
            preparedHealth = null;
            Recovery = Guid.Empty;
            Debug.Log("[Transit] Retired checkpoint after layout agreement.");
        }
    }

    internal sealed partial class CampaignStorage
    {
        // Pump can accept a new profile and track before Render creates
        // the corresponding squad member later in the same Hub tick.
        internal bool RecoveryMembersReady(Squad squad) =>
            squad.StandingMember(session.LocalId) != null &&
            session.RewardGuests().All(id => squad.StandingMember(id) != null);

        internal Guid[] TravelParty() => session.RewardGuests().Select(id => owners[id]).OrderBy(id => id).ToArray();

        private IEnumerable<ulong> TravelMembers(Guid[] guests)
        {
            yield return session.LocalId;
            var ids = session.RewardGuests().ToDictionary(id => owners[id]);
            foreach (var guest in guests) yield return ids[guest];
        }

        internal ulong[] TrialTravelMembers(Guid[] guests) => TravelMembers(guests).ToArray();

        internal float[] TravelHealth(Squad squad,Guid[] guests) =>
            TravelMembers(guests).Select(squad.TravelHealth).ToArray();

        internal Squad.TravelHealthBatch PrepareTravelHealth(Squad squad,Guid[] guests,float[] health) =>
            new Squad.TravelHealthBatch(squad,TravelMembers(guests).ToArray(),health);

        internal CampaignTransit.Lease[] TravelLeases(List<SharedItems.Carry> entries) =>
            entries.Select(e => new CampaignTransit.Lease {
                Owner=owners[e.Owner], Index=accounts[e.Owner].TravelIndex(e.Checkpoint), Record=e.Checkpoint.Json,
                Content=e.Content, Slot=e.Slot, Required=e.Required, Offset=e.Offset, Rotation=e.Rotation,
                HasGripPose=e.HasGripPose, GripRotation=e.GripRotation, GripOffset=e.GripOffset
            }).ToArray();

        internal SharedItems.Carry[] BindTravel(CampaignTransit.Lease[] entries)
        {
            var guests = session.RewardGuests().ToDictionary(id => owners[id]);
            var used = new HashSet<(Guid,int)>();
            var slots = new HashSet<(Guid,Side)>();
            return entries.Select(e =>
            {
                if (!guests.TryGetValue(e.Owner,out var id) || !used.Add((e.Owner,e.Index)) ||
                    e.Slot < Side.Left || e.Slot > Side.LastPocket || !slots.Add((e.Owner,e.Slot)))
                    throw new InvalidDataException("Invalid guest travel lease.");
                var ticket = accounts[id].BindTravel(e.Owner,e.Index,e.Record);
                return new SharedItems.Carry {
                    Owner=id, Checkpoint=ticket, Saved=Load(ticket.Json), Content=e.Content,
                    Slot=e.Slot, Required=e.Required, Offset=e.Offset, Rotation=e.Rotation,
                    HasGripPose=e.HasGripPose, GripRotation=e.GripRotation, GripOffset=e.GripOffset
                };
            }).ToArray();
        }
    }
}

using System;
using System.IO;
using Math = System.Math;
using Footlong;
using Footlong.Content;

namespace RetubedCoop
{
    // The host reports cumulative earned amounts. The private Hub spends
    // resources locally. Remember spending per host account across launches.
    internal sealed partial class PersonalRewards : IDisposable
    {
        private readonly string directory;
        private Guid ledger;
        private string file;
        private Resources3 spent, applied, last;
        private int xp;
        private bool initialized, dirty;
        private EventTracker tracker;

        internal PersonalRewards(string data)
        {
            directory = Path.Combine(data, "personal");
            profile = CampaignAccount.Profile(data);
            ProtectUploadSaves();
        }

        private static Resources3 Current() => new Resources3(EconomyManager.CurrentMeat,
            EconomyManager.CurrentMetal, EconomyManager.CurrentMustard);

        // A purchase followed by a refund or recycling in the same frame
        // can hide the debit from the next LateUpdate. Sample each native
        // balance change, then flush outside the game's transaction.
        private void Observe(EventTracker.EventType kind, object source, object[] payload)
        {
            if ((kind == EventTracker.EventType.CurrencyAdded || kind == EventTracker.EventType.CurrencySubtracted) &&
                ReferenceEquals(source, Singleton<EconomyManager>.I))
                AccountForSpending();
        }

        private void Listen(EventTracker next)
        {
            if (ReferenceEquals(next, tracker)) return;
            if (tracker) tracker.OnEventTracked.RemoveListener(Observe);
            tracker = next;
            if (tracker) tracker.OnEventTracked.AddListener(Observe);
        }

        private void AccountForSpending()
        {
            var value = Current();
            int meat = Math.Min(applied.Meat, Math.Max(0, last.Meat - value.Meat));
            int metal = Math.Min(applied.Metal, Math.Max(0, last.Metal - value.Metal));
            int mustard = Math.Min(applied.Mustard, Math.Max(0, last.Mustard - value.Mustard));
            last = value;
            if ((meat | metal | mustard) == 0) return;
            spent = new Resources3(spent.Meat + meat, spent.Metal + metal, spent.Mustard + mustard);
            applied = new Resources3(applied.Meat - meat, applied.Metal - metal, applied.Mustard - mustard);
            dirty = true;
        }

        private void FlushSpending()
        {
            if (!dirty) return;
            Directory.CreateDirectory(directory);
            using (var writer = new BinaryWriter(File.Create(file + ".new")))
            {
                writer.Write(spent.Meat);
                writer.Write(spent.Metal);
                writer.Write(spent.Mustard);
                writer.Flush();
                ((FileStream)writer.BaseStream).Flush(true);
            }
            if (File.Exists(file)) File.Replace(file + ".new", file, null);
            else File.Move(file + ".new", file);
            dirty = false;
        }

        internal void Update(PoseSession session)
        {
            if (session.Sandbox)
            {
                if (live != null) CloseUploads();
                return;
            }
            if (uploadTrial != null && live == null) SeedUploadBaseline();
            UpdateUploads(session.UploadScope,session.Playing);
            if (uploadTrial != null) CheckUploadTrial(session);
            if (session.RewardId == Guid.Empty || !Singleton<EconomyManager>.I ||
                !Singleton<ExperienceManager>.I) return;
            if (!initialized)
            {
                ledger = session.RewardId;
                file = Path.Combine(directory, ledger.ToString("N") + ".spent");
                if (File.Exists(file))
                {
                    using (var reader = new BinaryReader(File.OpenRead(file)))
                        spent = new Resources3(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                    if ((spent.Meat | spent.Metal | spent.Mustard) < 0) throw new InvalidDataException("Invalid resource spending.");
                }
                initialized = true;
            }
            if (session.RewardId != ledger) return;
            Listen(Singleton<EventTracker>.I);
            AccountForSpending();
            FlushSpending();
            var earned = session.Earned;
            int meat = Math.Max(0, earned.Meat - spent.Meat - applied.Meat);
            int metal = Math.Max(0, earned.Metal - spent.Metal - applied.Metal);
            int mustard = Math.Max(0, earned.Mustard - spent.Mustard - applied.Mustard);
            if ((meat | metal | mustard) != 0)
            {
                var cap = EconomyManager.GetCurrencyCaps();
                meat = Math.Min(meat, Math.Max(0, cap.Meat - last.Meat));
                metal = Math.Min(metal, Math.Max(0, cap.Metal - last.Metal));
                mustard = Math.Min(mustard, Math.Max(0, cap.Mustard - last.Mustard));
                if ((meat | metal | mustard) != 0)
                {
                    EconomyManager.AddCurrency(new Currencies { Meat = meat, Metal = metal, Mustard = mustard });
                    applied = new Resources3(applied.Meat + meat, applied.Metal + metal, applied.Mustard + mustard);
                    last = Current();
                }
            }
            if (session.EarnedXP > xp)
            {
                AdjustXP(session.EarnedXP - xp);
                xp = session.EarnedXP;
            }
        }

        internal void CheckTrialRemainder(PoseSession session)
        {
            if (!initialized || ledger != session.RewardId || xp != session.EarnedXP ||
                spent.Meat != 1 || spent.Metal != 2 || spent.Mustard != 3 ||
                applied.Meat != 2 || applied.Metal != 2 || applied.Mustard != 2)
                throw new InvalidDataException("Unexpected private reward or spending after restart.");
        }

        internal void TrialSpend(PoseSession session)
        {
            var before = spent;
            var cost = new Currencies { Meat = 1, Metal = 2, Mustard = 3 };
            EconomyManager.SubtractCurrency(cost);
            EconomyManager.AddCurrency(cost);
            Update(session);
            using var reader = new BinaryReader(File.OpenRead(file));
            if (reader.ReadInt32() != before.Meat + 1 || reader.ReadInt32() != before.Metal + 2 ||
                reader.ReadInt32() != before.Mustard + 3)
                throw new InvalidDataException("Same-frame purchase lost from private spending ledger.");
        }

        // Hydrate earned XP without generating another round of level-up loot on rejoin.
        private static void AdjustXP(int delta)
        {
            var location = Singleton<ExperienceManager>.I.SaveDataLocation;
            var data = SaveManager.CurrentProfile.GetOrCreateComponent<ExperienceManager.ExperienceSaveData>(
                location.Namespace, location.Name);
            data.Experience = Math.Max(0, checked(data.Experience + delta));
            data.SetDirty();
        }

        public void Dispose()
        {
            try { CloseUploads(); }
            finally { StopUploadProtection(); }
            Listen(null);
            if (!initialized) return;
            initialized = false;
            try
            {
                if (Singleton<EconomyManager>.I)
                {
                    AccountForSpending();
                    if ((applied.Meat | applied.Metal | applied.Mustard) != 0)
                        EconomyManager.SubtractCurrency(new Currencies { Meat = applied.Meat, Metal = applied.Metal, Mustard = applied.Mustard });
                }
                if (xp != 0 && Singleton<ExperienceManager>.I) AdjustXP(-xp);
            }
            finally { FlushSpending(); }
        }
    }
}

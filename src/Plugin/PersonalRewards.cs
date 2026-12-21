using System;
using System.IO;
using Math = System.Math;
using Footlong;
using Footlong.Content;

namespace RetubedCoop
{
    // The host reports cumulative earned amounts. The private Hub spends
    // resources locally. Remember spending per host account across launches.
    internal sealed class PersonalRewards : IDisposable
    {
        private readonly string directory;
        private Guid ledger;
        private string file;
        private Resources3 spent, applied, last;
        private int xp;
        private bool initialized;

        internal PersonalRewards(string data) => directory = Path.Combine(data, "personal");

        private static Resources3 Current() => new Resources3(EconomyManager.CurrentMeat,
            EconomyManager.CurrentMetal, EconomyManager.CurrentMustard);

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
            Directory.CreateDirectory(directory);
            using (var writer = new BinaryWriter(File.Create(file + ".new")))
            {
                writer.Write(spent.Meat);
                writer.Write(spent.Metal);
                writer.Write(spent.Mustard);
            }
            if (File.Exists(file)) File.Replace(file + ".new", file, null);
            else File.Move(file + ".new", file);
        }

        internal void Update(PoseSession session)
        {
            if (session.Sandbox || session.RewardId == Guid.Empty || !Singleton<EconomyManager>.I ||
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
            AccountForSpending();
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
            if (!initialized || !Singleton<EconomyManager>.I || !Singleton<ExperienceManager>.I) return;
            AccountForSpending();
            if ((applied.Meat | applied.Metal | applied.Mustard) != 0)
                EconomyManager.SubtractCurrency(new Currencies { Meat = applied.Meat, Metal = applied.Metal, Mustard = applied.Mustard });
            if (xp != 0) AdjustXP(-xp);
            initialized = false;
        }
    }
}

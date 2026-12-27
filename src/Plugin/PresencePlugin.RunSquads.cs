using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private Facility squadLevel;
        private PoseSession squadSession;
        private bool squadsOff, squadsBound, squadsSpawned;
        private long squadsAt;
        // Other trials count enemies and do not want more of them.
        private static readonly bool squadsAllowed = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OWNSAVE") == null &&
            Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION") == null || Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_SQUADS") == "1";

        private IEnumerable<RaidBots> AllBots => campaign?.Raid == null ? RunSquads.Bots : campaign.Raid.Bots.Concat(RunSquads.Bots);
        // Outside a raid all players are one squad.
        private int SquadNumber(ulong id) => session?.Raid == true ? session.SquadOf(id) : 1;

        // Every frame, with a room and without one.
        private void UpdateRunSquads(long now)
        {
            if (!squadsAllowed) return;
            try
            {
                WriteLists();
                if (raidTrial == "solo") UpdateSoloTrial(now);
                var facility = Present.First<Facility>();
                if (facility != squadLevel)
                {
                    LeaveRunSquads();
                    squadLevel = facility;
                    squadSession = session;
                    squadsOff = squadsBound = false;
                    squadsAt = 0;
                }
                if (!facility || squadsOff) return;
                // The room closed, or this is no level for them.
                if (session != squadSession || session != null && (session.Raid || session.Sandbox || !session.CampaignSeed.HasValue)) { LeaveRunSquads(); squadsOff = true; return; }
                if (!squadsBound)
                {
                    if (!facility.levelGen || !facility.levelGen.DoneGenerating) return;
                    if (RunSquads.Here(out _) == null || !(guest && session != null) && (!RunSquads.On.Value || RunSquads.Chance.Value <= 0 && RunSquads.Others.Value <= 0)) { squadsOff = true; return; }
                    squadsBound = true;
                    // The screen is still black. Later this would be a hitch at the first bot.
                    Debug.Log($"[Bots] Knows {BotGear.Arms.Count}, {BotGear.Big.Count} and {BotGear.Plain.Count} guns.");
                    VoiceBank.Refresh();
                    BotVoice.Start();
                    BotVoice.Spoken = session != null ? SoundRelay.Speak : (Action<Sosig, string>)null;
                    RaidBots.Preys = session != null ? RaidPreys : (Func<IEnumerable<RaidBots.Prey>>)PreyAlone;
                    RaidBots.Share = item => { if (item && session != null) shared?.Register(item, true); };
                }
                if (session != null ? !session.Playing || !player || shared == null : facility.State != Facility.GameState.Playing || !Singleton<Player>.I) return;
                if (!guest || session == null)
                {
                    if (squadsAt == 0) squadsAt = now + 3000;
                    if (now < squadsAt) return;
                    var eyes = session != null ? RaidEyes().ToList() : new List<Vector3> { Singleton<Player>.I.Head.position };
                    if (eyes.Count == 0) return;
                    if (!squadsSpawned) { squadsSpawned = true; RunSquads.Spawn(facility, session == null, eyes); }
                    if (session != null)
                    {
                        Boast(session.LocalId, local.Phase);
                        foreach (var pair in targets) Boast(pair.Key, pair.Value.Member.Phase);
                    }
                    RunSquads.Tick(eyes);
                }
                ShowBotTags();
            }
            // A run works without them.
            catch (Exception error)
            {
                Debug.LogError("[Bots] No squad in this level: " + error);
                LeaveRunSquads();
                squadsOff = true;
                if (raidTrial == "solo") { rescueStep = 9; Application.Quit(1); }
            }
        }

        private static IEnumerable<RaidBots.Prey> PreyAlone()
        {
            var one = Singleton<Player>.I;
            if (one && one.Head) yield return new RaidBots.Prey { Eye = one.Head.position, Look = one.Head.forward,
                Weak = !one.LeftInteractionHand.IsHoldingSomething && !one.RightInteractionHand.IsHoldingSomething };
        }

        private void LeaveRunSquads()
        {
            RunSquads.Leave();
            squadsSpawned = false;
            if (!squadsBound) return;
            squadsBound = false;
            RaidBots.Share = null;
            RaidBots.Preys = null;
            BotVoice.Spoken = null;
            BotVoice.Stop();
            foreach (var tag in botTags.Values) tag.Dispose();
            botTags.Clear();
            standing.Clear();
        }
    }
}

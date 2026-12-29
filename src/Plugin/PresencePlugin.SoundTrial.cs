using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using FMODUnity;
using Footlong;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // How loud shots, explosions and voices arrive from far away, what the ones nobody hears cost, and whether
        // enemies far from the host speak and step for a guest. Everything is mixed and nothing is played aloud.
        private int soundStep;
        private long soundAt;
        private string soundFault;

        private void UpdateSoundTrial(long now)
        {
            if (soundFault != null) throw new InvalidOperationException("Sound trial: " + soundFault);
            if (!session.CampaignSeed.HasValue)
            {
                if (!session.PartyReady || !session.HasPage || session.Tracks.Count != 1) { soundAt = 0; return; }
                if (guest) return;
                if (soundAt == 0) { soundAt = now + 14000; RunSquads.TrialOdds(0, 0); }
                if (now < soundAt) return;
                soundAt = now + 60000;
                campaign.StartOwnTrial();
                return;
            }
            if (!session.Playing || session.Tracks.Count != 1 || soundStep != 0) return;
            soundStep = 1;
            StartCoroutine(Guarded(MeasureSounds()));
        }

        private IEnumerator Guarded(IEnumerator work)
        {
            while (true)
            {
                object next;
                try { if (!work.MoveNext()) yield break; next = work.Current; }
                catch (Exception error) { soundFault = error.ToString(); yield break; }
                yield return next;
            }
        }

        private static string Db(float level) => level <= 1e-6f ? "silent" : (20 * Mathf.Log10(level)).ToString("0");

        private IEnumerator MeasureSounds()
        {
            RuntimeManager.CoreSystem.setOutput(FMOD.OUTPUTTYPE.NOSOUND);
            yield return new WaitForSeconds(guest ? 10 : 8);
            // Only what weapons and explosions make. The level itself hums.
            var meters = new List<FMOD.DSP>();
            foreach (string name in new[] { "bus:/SFX/Wpn", "bus:/SFX/Expl" })
            {
                RaidNeed(RuntimeManager.StudioSystem.getBus(name, out var part) == FMOD.RESULT.OK, "no " + name);
                part.lockChannelGroup();
                RuntimeManager.StudioSystem.flushCommands();
                RaidNeed(part.getChannelGroup(out var all) == FMOD.RESULT.OK, "no group for " + name);
                all.getDSP(FMOD.CHANNELCONTROL_DSP_INDEX.HEAD, out var one);
                one.setMeteringEnabled(false, true);
                meters.Add(one);
            }
            float Level()
            {
                float most = 0;
                foreach (var meter in meters) if (meter.getMeteringInfo(IntPtr.Zero, out var mix) == FMOD.RESULT.OK) for (int c = 0; c < mix.numchannels; c++) most = Mathf.Max(most, mix.rmslevel[c]);
                return most;
            }
            var audio = Singleton<global::Audio>.I;
            var samples = new (string Name, string Path, bool Shot)[]
            {
                ("rifle", "Wpn/Shots/Rifle/wpn_Shot_RifleAK_A", true), ("guard rifle", "Wpn/Bot/Shots/Rifle/bwpn_RifleIntermediate_Shot_A", true),
                ("shotgun", "Wpn/Shots/Shotgun/wpn_Shot_Shotgun12gDelay_A", true), ("pistol", "Wpn/Shots/Pistol/wpn_Shot_Pistol9mm_A", true),
                ("guard pistol", "Wpn/Bot/Shots/Pistol/bwpn_Pistol_Shot_A", true), ("pocket pistol", "Wpn/Shots/Pistol/wpn_Shot_PistolPocket_A", true),
                ("silenced rifle", "Wpn/Shots/Rifle/wpn_Shot_RifleSup223", true), ("grenade", "Wpn/Grenades/Explosions/xpl_Grenade_Explosion_A", false)
            };
            var line = new List<string>();
            var ends = new Dictionary<string, float>();
            foreach (var sample in samples)
            {
                EventReference sound;
                try { sound = new EventReference { Guid = RuntimeManager.PathToGUID("event:/Sfx/" + sample.Path) }; }
                catch (Exception) { Debug.LogWarning("[SoundTrial] no " + sample.Path); continue; }
                line.Clear();
                foreach (float away in new[] { 20f, 50, 100, 140, 200, 340, 500, 690 })
                {
                    var head = player.Head;
                    int dropped = GunSound.Dropped;
                    var how = sample.Shot ? new SoundParamsGunshot { Intensity = 1 } : new SoundParams();
                    how.WorldPos = head.position + head.forward * away;
                    how.OcclusionGroup = AudioOcclusionGroup.Far;
                    how.SkipDistanceDelay = true;
                    float before = Level(), most = 0;
                    var played = audio.PlaySound(sound, how);
                    bool skipped = GunSound.Dropped > dropped;
                    string last = GunSound.Last;
                    for (float until = Time.realtimeSinceStartup + (skipped ? 0 : .5f); Time.realtimeSinceStartup < until;) { yield return null; most = Mathf.Max(most, Level()); }
                    if (!skipped) { played?.Stop(); ends[sample.Name] = away; for (float until = Time.realtimeSinceStartup + .4f; Time.realtimeSinceStartup < until;) yield return null; }
                    line.Add($"{away:0}m={(skipped ? "skipped" : Db(most) + $"({Db(before)}) [{last}]")}");
                }
                Debug.Log($"[SoundTrial] {sample.Name}: {string.Join("; ", line)}");
            }
            float End(string name) => ends.TryGetValue(name, out float far) ? far : 0;
            RaidNeed(End("rifle") == 690 && End("guard rifle") == 690 && End("shotgun") == 690 && End("grenade") == 690, "a loud sound ends early");
            RaidNeed(End("pistol") == End("guard pistol") && End("pistol") >= 140 && End("pistol") <= 340 && End("pocket pistol") <= 140 && End("silenced rifle") <= 50, "a small gun carries too far or too short");
            RaidPass("heard loud guns across the largest map and small ones not");

            // Forty shots a second from too far away, for three seconds each way.
            var small = new EventReference { Guid = RuntimeManager.PathToGUID("event:/Sfx/Wpn/Shots/Pistol/wpn_Shot_PistolPocket_A") };
            var loud = new EventReference { Guid = RuntimeManager.PathToGUID("event:/Sfx/Wpn/Shots/Rifle/wpn_Shot_RifleAK_A") };
            foreach (var (what, sound, keep, rate) in new[] { ("nothing", small, false, 0), ("shots too far away, skipped", small, false, 40), ("the same shots, played", small, true, 40), ("rifles 300 m away, heard", loud, false, 40) })
            {
                GunSound.TrialKeep = keep;
                var watch = new Stopwatch();
                int calls = 0, frames = 0, most = 0;
                float mixing = 0, began = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - began < 3)
                {
                    while (calls < (Time.realtimeSinceStartup - began) * rate)
                    {
                        calls++;
                        watch.Start();
                        audio.PlaySound(sound, new SoundParamsGunshot { Intensity = 1, WorldPos = player.Head.position + player.Head.forward * 300, SkipDistanceDelay = true });
                        watch.Stop();
                    }
                    RuntimeManager.CoreSystem.getCPUUsage(out var usage);
                    mixing += usage.dsp;
                    RuntimeManager.CoreSystem.getChannelsPlaying(out int channels);
                    most = Mathf.Max(most, channels);
                    frames++;
                    yield return null;
                }
                Debug.Log($"[SoundTrial] cost of {what}: {(calls == 0 ? 0 : watch.Elapsed.TotalMilliseconds * 1000 / calls):F0} us a shot, {calls} shots, {frames / 3f:F0} frames a second, mixing {mixing / frames:F1}% of a core, at most {most} channels");
                for (float until = Time.realtimeSinceStartup + 2; Time.realtimeSinceStartup < until;) yield return null;
            }
            GunSound.TrialKeep = false;

            // Voices. Each talks without a break.
            RaidNeed(voice != null, "no voice");
            int at = 0;
            voice.TrialSource = (pcm, time) => { for (int i = 0; i < pcm.Length; i++, at++) pcm[i] = .3f * Mathf.Sin(2 * Mathf.PI * 500 * at / VoicePacket.Rate); return true; };
            ulong other = session.Tracks.Keys.First();
            for (float until = Time.realtimeSinceStartup + 40; Time.realtimeSinceStartup < until && voice.Level(other) < .05f;) yield return null;
            RaidNeed(voice.Level(other) > .05f, "the other's voice did not arrive");
            RaidNeed(voice.TrialMixed(other), "the voice is not in the game's mix");
            RaidNeed(RuntimeManager.StudioSystem.getBus(VoiceLine.Where, out var bus) == FMOD.RESULT.OK && bus.getChannelGroup(out _) == FMOD.RESULT.OK, "no line");
            bus.getChannelGroup(out var group);
            group.getDSP(FMOD.CHANNELCONTROL_DSP_INDEX.HEAD, out var speech);
            speech.setMeteringEnabled(false, true);
            line.Clear();
            var heard = new List<float>();
            foreach (float away in new[] { 0f, 25, 50, 100, 200, 400, 700 })
            {
                ProximityVoice.TrialShift = away == 0 ? Vector3.zero : player.Head.position + player.Head.forward * away;
                float most = 0;
                for (float from = Time.realtimeSinceStartup; Time.realtimeSinceStartup < from + 1.6f;)
                {
                    yield return null;
                    if (Time.realtimeSinceStartup > from + .8f && speech.getMeteringInfo(IntPtr.Zero, out var mix) == FMOD.RESULT.OK) for (int c = 0; c < mix.numchannels; c++) most = Mathf.Max(most, mix.rmslevel[c]);
                }
                heard.Add(most);
                line.Add($"{away:0}m={Db(most)} volume {voice.TrialVolume(other):F3} muffle {voice.TrialMuffle(other):F2}");
            }
            ProximityVoice.TrialShift = Vector3.zero;
            Debug.Log($"[SoundTrial] voice on {VoiceLine.Where}: {string.Join("; ", line)}; skips {voice.TrialSkips(other)}");
            RaidNeed(heard[0] > .02f && heard[1] < heard[0] && heard[3] < heard[1] && heard[6] < heard[3] && heard[6] > 0, "the voice does not fade");
            RaidPass("heard the voice through the game's mix down to the end");
            // What the speakers play, for the echo.
            SpeakerTap.Start();
            yield return new WaitForSecondsRealtime(2);
            var ears = new float[VoicePacket.Samples];
            int full = 0, blocks = SpeakerTap.Blocks;
            string tone = "";
            for (int i = 0; i < 40; i++)
            {
                yield return new WaitForSecondsRealtime(.05f);
                if (SpeakerTap.Sound?.Read(ears, 3000) != true) continue;
                int turns = 0;
                for (int k = 1; k < ears.Length; k++) if (ears[k - 1] <= 0 && ears[k] > 0) turns++;
                tone = $"{turns} turns, loudness {VoiceStream.Loudness(ears):F3}";
                if (turns >= 9 && turns <= 11 && VoiceStream.Loudness(ears) > .01f) full++;
            }
            RaidNeed(full >= 25 && SpeakerTap.Blocks > blocks, $"the speakers' sound is not the voice: {full} of 40, {tone}, {SpeakerTap.Blocks} blocks");
            SpeakerTap.Stop();
            RaidPass($"knows what the speakers play: {full} of 40, {tone}, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            yield return new WaitForSecondsRealtime(4);

            // A guest far from the host meets enemies.
            if (guest)
            {
                var host = At(session.Tracks.First().Value.Latest.Head);
                var rooms = Singleton<Facility>.I.levelGen.level.layout.rooms.Where(r => r.instance).Select(r => r.instance.transform.position).OrderByDescending(p => (p - host).sqrMagnitude).ToList();
                var end = Time.realtimeSinceStartup + 45;
                int before = SoundRelay.Played, turn = 0;
                while (Time.realtimeSinceStartup < end && turn < rooms.Count && (rooms[turn] - host).magnitude > 45)
                {
                    if (NavMesh.SamplePosition(rooms[turn] + Vector3.up, out var floor, 6, NavMesh.AllAreas)) player.Teleport(floor.position + Vector3.up * .05f, Vector3.forward);
                    turn++;
                    yield return new WaitForSecondsRealtime(5);
                }
                Debug.Log($"[SoundTrial] guest visited {turn} rooms far from the host and was sent {SoundRelay.Played - before} sounds.");
                RaidPass("walked far from the host");
                yield return new WaitForSecondsRealtime(6);
            }
            else
            {
                int spoke = NearAnyone.Spoke, sent = SoundRelay.Sent, moving = NearAnyone.Moving;
                // One that only the guest is near loses its head, and has to fall over.
                Sosig shot = null;
                float shotAt = 0;
                string fell = null;
                var hidden = AccessTools.FieldRefAccess<Footlong.PROcclusion.PROccludable, bool>("superOccluded");
                for (float until = Time.realtimeSinceStartup + 50; Time.realtimeSinceStartup < until && session.Tracks.Count > 0;)
                {
                    if (local.Phase == Life.Standing && local.Health < local.Maximum * .9f) local.Heal(local.Maximum);
                    var far = At(session.Tracks.First().Value.Latest.Head);
                    if (!shot && fell == null) shot = Singleton<AIManager>.I.sosigs.FirstOrDefault(s => s && s.isActiveAndEnabled && s.Alive && s.team != AIManager.Team.Friendly && s.body.FullyInControl && s.body.occludable &&
                        hidden(s.body.occludable) && !s.body.occludable.RecentlyVisible && s.body.links[1].transform.up.y > .9f && (s.transform.position - far).magnitude < 30 && (s.transform.position - player.Head.position).magnitude > 30);
                    if (shot && shotAt == 0)
                    {
                        shotAt = Time.realtimeSinceStartup;
                        shot.body.ExplodeLink(shot.body.HeadLink, default);
                    }
                    if (shot && fell == null && Time.realtimeSinceStartup > shotAt + 4)
                    {
                        var trunk = shot.body.links[1];
                        fell = $"dead={shot.Dead} upright={trunk.transform.up.y:F2} held={trunk.rigidbody.isKinematic} hidden={hidden(shot.body.occludable)} {(shot.transform.position - player.Head.position).magnitude:F0} m from the host";
                        RaidNeed(shot.Dead && trunk.transform.up.y < .7f && !trunk.rigidbody.isKinematic, "an enemy without a head goes on standing: " + fell);
                    }
                    yield return null;
                }
                RaidNeed(fell != null, "no enemy near the guest that the host cannot see");
                RaidPass($"enemies near the guest fall over: {fell}, {NearAnyone.Moving - moving} times kept moving, headset {player.Head.position.y - player.transform.position.y:F2} m up");
                Debug.Log($"[SoundTrial] host let far enemies speak {NearAnyone.Spoke - spoke} times, sent {SoundRelay.Sent - sent} sounds.");
                RaidNeed(NearAnyone.Spoke > spoke && SoundRelay.Sent > sent, "enemies near the guest stay silent");
                RaidPass("let enemies near the guest be heard");
            }
            FinishAloneTrial();
        }
    }
}

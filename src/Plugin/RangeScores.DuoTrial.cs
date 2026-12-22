using System.Linq;
using Footlong;
using Footlong.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class RangeScores
    {
        // Only the disposable wrapper supplies this session-bound opt-in.
        private readonly bool duoTrial = DuoRequested();
        private static bool DuoRequested() =>
            System.Guid.TryParse(System.Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_DUO"),out var trialId) &&
            trialId != System.Guid.Empty && trialId.ToString() == System.Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION");
        private SelfLoadingFirearm duoGun;
        private long duoResultAt, duoIdleAt;
        private bool duoDismissed;
        private uint duoRevision, duoSequence, duoEpoch;
        private int duoUpdates;
        private ulong duoOwner;
        private RangeScore duoResult;

        private void CheckDuoGrip(SharedItems items,uint id)
        {
            var s = items.States().Single(item => item.Id == id);
            if (duoOwner == 0)
            {
                if (!FieldVendos.TrialProfile(guest ? "Guest" : "Host") || !session.Sandbox ||
                    s.Owner == 0 || (s.Owner == session.LocalId) != guest || !HandoffTrial.Equipped(s))
                    throw new System.Exception("Invalid dual shooter trial.");
                duoOwner = s.Owner;
                duoEpoch = s.Epoch;
            }
            if (s.Owner != duoOwner || s.Epoch != duoEpoch || s.Hand != Side.Right ||
                s.Magazine == 0 || s.PartCount != 1)
                throw new System.Exception("Range restart changed the guest hand or equipment.");
        }

        private void PrepareDuoGun()
        {
            var origin = Singleton<Player>.I.Head.position + Vector3.up * .8f;
            var obj = Items.SpawnItem(new CombatItems().TrialItem("extref://footlong.base/M1911A1"),
                origin, Quaternion.identity);
            restoreCourse.Push(() => { if (obj) Object.Destroy(obj.gameObject); });
            duoGun = obj.GetComponent<SelfLoadingFirearm>();
            // Isolate this disposable host fixture from the loose shared pickup scan.
            obj.GetComponent<Rigidbody>().isKinematic = true;
        }

        private void DuoCounts(string label,int shots,int outside)
        {
            int Count(string field) => (int)AccessTools.Field(typeof(PracticalShootingChallenge),field).GetValue(course);
            if (Count("shotsFired") != shots || Count("shotsOOB") != outside)
                throw new System.Exception($"Unexpected {label} counts {Count("shotsFired")}/{Count("shotsOOB")}");
            Debug.Log($"[Duo] {label} shots={shots} outside={outside}");
        }

        private void FireDuoHost(SelfLoadingFirearm remote,bool outside)
        {
            if (!duoGun || duoGun == remote || SharedTriggers.Holder(duoGun) != null ||
                SharedTriggers.Holder(remote) == null ||
                sharedBox.IsInside(Singleton<Player>.I.Head.position) == outside)
                throw new System.Exception("Missing independent host firearm or firing position.");
            var barrel = duoGun.GetBarrel(0);
            var chamber = barrel.chamber;
            if (chamber.Loaded() && chamber.LoadedRound().fired) chamber.roundHolder.RemoveRound();
            if (!chamber.Loaded())
                chamber.LoadRound(new RoundData(new CombatItems().TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911")),true);
            if (!chamber.Loaded() || chamber.LoadedRound().fired)
                throw new System.Exception("Missing live round for host.");
            var muzzle = barrel.MuzzleTransform;
            duoGun.transform.rotation = Quaternion.FromToRotation(muzzle.forward,Vector3.up) * duoGun.transform.rotation;
            duoGun.transform.position += Singleton<Player>.I.Head.position + Vector3.up - muzzle.position;
            Physics.SyncTransforms();
            duoGun.SetSafetyEngaged(false);
            duoGun.Fire(chamber,barrel);
            DuoCounts(outside ? "host outside" : "host inside",outside ? 2 : 4,outside ? 1 : 2);
        }

        private bool CheckDuoResult(uint id,long now)
        {
            var card = manager.scoreCard;
            uint Sequence() => (uint)AccessTools.Field(typeof(PoseSession),"scoreSequence").GetValue(session);
            if (duoResultAt == 0)
            {
                if (guest && state.Phase != RangePhase.Practical) return false;
                if (state.Phase != RangePhase.Practical || state.Shots != 4 || state.Outside != 2 ||
                    state.Time <= 0 || !card.gameObject.activeSelf || !card.ipscCard.activeSelf ||
                    card.shotsfiredText.text != "Shots Fired: 4")
                    throw new System.Exception("Missing interleaved native result.");
                duoResultAt = now;
                duoResult = state;
                duoRevision = state.Revision;
                Debug.Log($"[Duo] PASS result id={id} revision={duoRevision} shots=4 outside=2 points={state.Points} penalties={state.Penalties} total={state.Total}");
                if (guest)
                {
                    duoSequence = Sequence();
                    card.DismissCard();
                }
                return false;
            }
            if (!duoDismissed)
            {
                if (!duoResult.Equals(state)) throw new System.Exception("Changed interleaved score.");
                long elapsed = now-duoResultAt;
                if (guest)
                {
                    uint seen = Sequence();
                    if (duoSequence != seen) { duoSequence = seen; duoUpdates++; }
                    if (elapsed < 950) return false;
                    if (!card.dismissedCard || card.gameObject.activeSelf)
                        throw new System.Exception("Repeated host result reopened guest card.");
                    if (duoUpdates < 2) return false;
                    Debug.Log($"[Duo] PASS guest dismissed ms={elapsed} updates={duoUpdates}");
                }
                else
                {
                    if (!card.gameObject.activeSelf || card.dismissedCard)
                        throw new System.Exception("Guest dismissal closed host card.");
                    if (elapsed < 2500) return false;
                    Debug.Log($"[Duo] PASS host kept card ms={elapsed}");
                    card.DismissCard();
                    var c = course;
                    c.DisableChallenge();
                    manager.challengeSceneRunner.Reset();
                    c.Setup(-1);
                    DuoCounts("fresh setup",0,0);
                    c.DisableChallenge();
                    manager.challengeSceneRunner.Reset();
                    Change(RangePhase.Idle);
                }
                duoDismissed = true;
                return false;
            }
            if (state.Phase != RangePhase.Idle || card.gameObject.activeSelf) return false;
            if (state.Revision != duoRevision+1 || !state.Equals(new RangeScore { Revision=state.Revision }))
                throw new System.Exception("Interleaved score did not reset.");
            // Let the host finish the native card fade before the guest requests travel.
            if (duoIdleAt == 0) duoIdleAt = now;
            if (guest && now-duoIdleAt < 800) return false;
            Debug.Log($"[Duo] PASS idle id={id} revision={state.Revision} owner={duoOwner} epoch={duoEpoch}");
            return true;
        }
    }
}

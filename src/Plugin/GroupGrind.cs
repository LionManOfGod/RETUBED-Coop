using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Hand = Footlong.Input.XRHand;

namespace RetubedCoop
{
    // The game's machine only takes the player who pulls its lever. This does the same to everybody else, where they
    // stand: they sink away, cannot be hurt, and keep what they hold and wear.
    internal sealed class GroupGrind
    {
        private static readonly FieldInfo loop = AccessTools.Field(typeof(SosigGrinder), "grindSoundLoop"), dust = AccessTools.Field(typeof(SosigGrinder), "playerGrindVFX"),
            throttle = AccessTools.Field(typeof(SosigGrinder), "bladesThrottle"), length = AccessTools.Field(typeof(SosigGrinder), "playerGrindDuration");
        private const float Fade = .25f;

        private sealed class Show
        {
            internal IPlayingSound Sound;
            internal ParticleSystem Dust;
            internal SosigGrinder Machine;
            internal float Until;
        }
        private readonly List<Show> shows = new List<Show>();
        private readonly List<Rigidbody> passing = new List<Rigidbody>();
        private Player one;
        private Vector3 start, offset, middle;
        private float seconds, began;
        private bool faded;

        internal bool On => one;
        internal bool Done => one && Time.realtimeSinceStartup - began >= seconds;
        internal float Left => one ? Mathf.Max(0, began + seconds - Time.realtimeSinceStartup) : 0;
        internal float Waited => one ? Time.realtimeSinceStartup - began - seconds : 0;
        // For trials.
        internal static int Ground { get; private set; }
        internal float Sunk => one ? start.y - one.transform.position.y : 0;

        internal static float Length(SosigGrinder machine) => machine ? Mathf.Clamp((float)length.GetValue(machine), 1, 4) : 2;

        internal void Begin(Player player, float time, Vector3? into)
        {
            if (one || !player) return;
            one = player;
            seconds = time;
            began = Time.realtimeSinceStartup;
            faded = false;
            start = player.transform.position;
            middle = into ?? start;
            offset = start - middle;
            Pause.BlockPauseUnpause = true;
            passing.Clear();
            foreach (var side in new[] { Hand.Left, Hand.Right }) Keep(player.GetInteractionHand(side));
            Ground++;
            Debug.Log($"[Grind] This player, {time:F1} s. Left {Name(Hand.Left)}, right {Name(Hand.Right)}.");
        }

        private string Name(Hand side)
        {
            var hand = one.GetInteractionHand(side);
            return hand && hand.HoldingInteractable ? hand.HoldingInteractable.name : "empty";
        }

        // As the game's own machine does it.
        private void Keep(InteractionHand hand)
        {
            if (!hand || !hand.HoldingInteractable || !hand.HoldingInteractable.throwable) return;
            var stored = hand.HoldingStorable;
            if (stored && stored.IsHarnessed)
            {
                var home = stored.HarnessedTo;
                DownedFireGate.Release(hand);
                home.Store(stored, true);
                return;
            }
            var body = hand.HoldingInteractable.Rigidbody;
            if (!body || !body.detectCollisions) return;
            body.detectCollisions = false;
            passing.Add(body);
        }

        internal void Tick()
        {
            for (int i = shows.Count - 1; i >= 0; i--)
            {
                var show = shows[i];
                if (show.Machine) throttle.SetValue(show.Machine, 1f);
                if (Time.realtimeSinceStartup < show.Until) continue;
                shows.RemoveAt(i);
                End(show);
            }
            if (!one) { one = null; return; }
            float part = Mathf.Clamp01((Time.realtimeSinceStartup - began) / seconds);
            offset = Vector3.Lerp(offset, Vector3.zero, Mathf.Clamp01(Time.deltaTime * 5));
            one.CharacterController.DisableAllPhysics.Set(.3f);
            one.CharacterController.SetPosition(middle + offset + Vector3.down * (one.Head.localPosition.y * part), true);
            one.invincibleTimer.Set(1);
            foreach (var hand in new[] { one.LeftInteractionHand, one.RightInteractionHand })
            {
                if (!hand) continue;
                hand.doNotGrab.Set(1);
                if (hand.HoldingInteractable && hand.HoldingInteractable.throwable) hand.doNotDrop.Set(1);
            }
            if (faded || Left > Fade + .05f) return;
            faded = true;
            ViewFade.FadeToColor(Color.black, Fade);
        }

        // Nobody was taken along after all, or this player waits here for the others.
        internal void Release()
        {
            if (!one) { one = null; return; }
            var player = one;
            one = null;
            player.CharacterController.SetPosition(start + Vector3.up * .05f, false);
            player.CharacterController.DisableAllPhysics.Set(.1f, true);
            foreach (var body in passing) if (body) body.detectCollisions = true;
            foreach (var hand in new[] { player.LeftInteractionHand, player.RightInteractionHand })
                if (hand) { hand.doNotGrab.Set(0, true); hand.doNotDrop.Set(.5f, true); }
            passing.Clear();
            Pause.BlockPauseUnpause = false;
            ViewFade.FadeToColor(default, .25f);
        }

        // The sound, the bits that fly about, and the blades if it happens in a machine.
        internal void Play(Vector3 feet, float time)
        {
            var machines = SosigGrinder.All.Where(m => m).OrderBy(m => (m.GetPosition() - feet).sqrMagnitude).ToArray();
            var like = machines.FirstOrDefault(m => dust.GetValue(m) is ParticleSystem p && p) ?? machines.FirstOrDefault() ??
                UnityEngine.Object.FindFirstObjectByType<SosigGrinder>(FindObjectsInactive.Include);
            if (!like || shows.Count > 12) return;
            var show = new Show { Until = Time.realtimeSinceStartup + time };
            if (machines.Length != 0 && (machines[0].GetPosition() - feet).sqrMagnitude < 2.5f * 2.5f) show.Machine = machines[0];
            if (dust.GetValue(like) is ParticleSystem from && from)
            {
                show.Dust = UnityEngine.Object.Instantiate(from, feet, from.transform.rotation);
                show.Dust.gameObject.SetActive(true);
                show.Dust.Play(true);
            }
            var sound = (FMODUnity.EventReference)loop.GetValue(like);
            var ear = Singleton<Player>.I ? Singleton<Player>.I.Head : null;
            if (!sound.IsNull && ear && (ear.position - feet).sqrMagnitude < 40 * 40 && shows.Count(s => s.Sound != null) < 4)
                show.Sound = Singleton<Audio>.I.PlaySound(sound, new SoundParams { WorldPos = feet, OcclusionGroup = AudioOcclusionGroup.Mid });
            shows.Add(show);
        }

        internal void Quiet()
        {
            foreach (var show in shows) End(show);
            shows.Clear();
        }

        private static void End(Show show)
        {
            show.Sound?.SetParameterByName("OnOff", 1);
            if (!show.Dust) return;
            show.Dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            UnityEngine.Object.Destroy(show.Dust.gameObject, 3);
        }
    }
}

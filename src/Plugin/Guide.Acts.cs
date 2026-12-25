using Footlong;
using UnityEngine;
using Flight = RetubedCoop.GuideFlight;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Two things he does with his whole body: he knocks himself out for the lesson, and he takes
    // the shirt off his own back for somebody who likes it.
    internal sealed partial class Guide
    {
        internal const byte ShirtOn = 0, ShirtOffered = 1, ShirtGone = 2;
        // He winds up, holds still for a moment and hits.
        private const float WindUp = .75f, Swing = .95f, Contact = 1.05f;
        private const float PullSeconds = 2.2f, OffAt = .84f, TakeLate = 3;
        internal static float OfferSeconds = 15;

        // Who this player is, as the host names them. Alone it is zero.
        internal ulong Me;
        private readonly Transform[] cloth = new Transform[4];
        private SosigSkeleton clothSkeleton;
        private readonly MaterialPropertyBlock clothMatrices = new MaterialPropertyBlock();
        private Renderer shirt;
        private GameObject folded;
        // 0 is worn, 1 is in his hand.
        private float pulled;
        private float offerUntil;
        private bool offered, handled;
        private float punchAt;
        private byte punched;
        private bool landed;

        internal float Pulled => pulled;
        internal bool ShirtShown => shirt && shirt.enabled;
        internal float Punch => punchAt > 0 && !state.Down ? Time.unscaledTime - punchAt : -1;
        private bool Busy => state.Down || waking || downUntil < 0 || state.Flight != Flight.None;

        private void MakeShirt()
        {
            shirt = null;
            foreach (var skin in skins) if (skin && skin.name == "Shirt") shirt = skin;
            // The shirt has bones of its own, so it can slide off him.
            var holder = new GameObject("Shirt bones");
            holder.SetActive(false);
            holder.transform.SetParent(figure.transform, false);
            clothSkeleton = holder.AddComponent<SosigSkeleton>();
            for (int i = 0; i < cloth.Length; i++)
            {
                var field = HarmonyLib.AccessTools.Field(typeof(SosigSkeleton), "bone" + i);
                cloth[i] = new GameObject("Shirt bone " + i).transform;
                cloth[i].SetParent(holder.transform, false);
                field.SetValue(clothSkeleton, new SosigSkeleton.Bone { transform = cloth[i], bindPose = ((SosigSkeleton.Bone)field.GetValue(skeleton)).bindPose });
            }
            holder.SetActive(true);
            var pile = GuideShirt.Folded;
            folded = null;
            if (pile)
            {
                folded = new GameObject("Shirt in his hand");
                folded.transform.SetParent(figure.transform, false);
                folded.transform.localScale = pile.transform.lossyScale;
                folded.AddComponent<MeshFilter>().sharedMesh = pile.GetComponent<MeshFilter>().sharedMesh;
                folded.AddComponent<MeshRenderer>().sharedMaterial = pile.sharedMaterial;
                folded.SetActive(false);
            }
            punchAt = 0;
            if (downUntil < 0) downUntil = 0;
            // A new one of him is dressed. A guest's copy is as the host's.
            if (!Follows) { state.Shirt = ShirtOn; offerUntil = 0; }
            pulled = state.Shirt == ShirtOn ? 0 : 1;
        }

        // Host: somebody likes his shirt.
        private void Compliment(ulong who)
        {
            if (!shirt || state.Shirt != ShirtOn || pulled > 0) { Say(GuideLine.Huh); return; }
            state.Shirt = ShirtOffered;
            state.For = who;
            offered = false;
            offerUntil = 0;
            Debug.Log("[Guide] Takes his shirt off.");
            Tell(Time.unscaledTime);
        }

        // Host: the shirt is in somebody's hands. They may have grabbed it just as he pulled it back.
        private void Taken(ulong who)
        {
            if (who != state.For || state.Shirt == ShirtGone || state.Shirt == ShirtOn && (offerUntil == 0 || Time.unscaledTime > offerUntil + TakeLate)) return;
            state.Shirt = ShirtGone;
            Debug.Log("[Guide] Gave his shirt away.");
            Tell(Time.unscaledTime);
        }

        private void KeepShirt(float now)
        {
            if (state.Shirt != ShirtOffered) return;
            state.Shirt = ShirtOn;
            offerUntil = offered ? now : 0;
            Debug.Log("[Guide] Puts his shirt back on.");
            Tell(now);
        }

        private void Offer(float now)
        {
            if (state.Shirt != ShirtOffered || pulled < 1) return;
            if (!offered)
            {
                offered = true;
                Say(GuideLine.Shirt);
                offerUntil = speakingUntil + OfferSeconds;
            }
            else if (now > offerUntil) KeepShirt(now);
        }

        // Every game moves its own copy of the shirt, and the one who asked gets the real one.
        private void MoveShirt(float now)
        {
            pulled = Mathf.MoveTowards(pulled, state.Shirt == ShirtOn ? 0 : 1, Time.unscaledDeltaTime / PullSeconds);
            for (int i = 0; i < cloth.Length; i++) cloth[i].SetPositionAndRotation(bones[i].position, bones[i].rotation);
            if (shirt) shirt.enabled = pulled < OffAt;
            if (pulled > 0 && pulled < OffAt)
            {
                // It gets stuck on his head, and he tugs at it.
                float stuck = Stuck;
                var up = bones[2].up * Lift + bones[2].right * (Mathf.Sin(now * 23) * .008f * stuck) + bones[2].up * (Mathf.Sin(now * 17) * .06f * stuck);
                var turn = Quaternion.AngleAxis(Mathf.Sin(now * 19) * 16 * stuck, bones[2].up);
                foreach (var bone in cloth) bone.SetPositionAndRotation(bones[2].position + turn * (bone.position - bones[2].position) + up, turn * bone.rotation);
            }
            if (state.Shirt == ShirtOffered && pulled >= 1 && state.For == Me && !handled) { handled = true; Give(); }
            if (state.Shirt == ShirtOn) handled = false;
            bool real = gifts.Count > 0;
            if (!folded) return;
            folded.SetActive(pulled >= OffAt && state.Shirt != ShirtGone && !real);
            if (folded.activeSelf) Carry(folded.transform);
        }

        private float Lift => pulled < .3f ? Mathf.SmoothStep(0, .5f, pulled / .3f) : pulled < .66f ? .5f : Mathf.Lerp(.5f, 1.15f, Mathf.Pow((pulled - .66f) / (OffAt - .66f), 2));
        private float Stuck => Mathf.Clamp01((pulled - .26f) * 25) * Mathf.Clamp01((.7f - pulled) * 25);

        // Shirt or picture of it, on his open right hand.
        private void Carry(Transform thing)
        {
            var toward = Vector3.ProjectOnPlane(bones[2].forward, Vector3.up);
            var wrist = Wrist(1);
            var at = wrist ? wrist.position + wrist.forward * .1f : bones[2].TransformPoint(.2f, 0, .5f);
            thing.SetPositionAndRotation(at + Vector3.up * .085f, Quaternion.LookRotation(toward.sqrMagnitude > .01f ? toward : facing * Vector3.forward));
        }

        // The end of "Like this" starts the punch, in every game by itself.
        private void MovePunch(float now)
        {
            if (state.Down) { if (punchAt > 0) Land(); punchAt = 0; punched = state.Count; return; }
            if (state.Line == (byte)GuideLine.ShowYou && punched != state.Count && !Speaking && !waking && (pulled <= 0 || pulled >= 1))
            {
                punched = state.Count;
                punchAt = now;
                landed = false;
            }
            if (punchAt <= 0) return;
            float t = now - punchAt;
            // His head leans away from what is coming.
            if (t < Contact) bones[3].RotateAround(bones[3].position - bones[3].up * .2f, bones[2].forward, 13 * Mathf.SmoothStep(0, 1, t / WindUp));
            else Land();
            // The host says when he is down. Without that word he stops looking silly.
            if (t > 4) punchAt = 0;
        }

        private void Land()
        {
            if (landed) return;
            landed = true;
            PresencePlugin.Thud(bones[3].position, 30, 3);
            Debug.Log($"[Guide] Punches himself, fist {(Wrist(1) ? Vector3.Distance(Wrist(1).position, bones[3].position) : -1):F2} m from the middle of his head.");
        }

        private Hold? Acting(int side, float now)
        {
            float t = Punch;
            if (t >= 0 && side == 1)
            {
                // Around and around, far out to the side, and then right against the head.
                float wide = Mathf.SmoothStep(0, 1, t / .25f);
                if (t < WindUp) return new Hold(.5f + .12f * wide + .13f * Mathf.Cos(t * 19), .38f + .15f * Mathf.Sin(t * 19), .1f, new Vector3(-1, .2f, 0), Vector3.up, 78);
                if (t < Swing) return new Hold(.78f, .45f, .05f, new Vector3(-1, .05f, 0), Vector3.up, 78);
                return new Hold(.24f, .42f, .02f, new Vector3(-1, 0, 0), Vector3.up, 78);
            }
            if (pulled > 0 && pulled < 1)
            {
                // Both hands hold the hem, over his head and off.
                if (pulled < OffAt) return new Hold(.2f, -.24f + Mathf.Min(Lift, .92f), .06f, new Vector3(-.5f, .8f, .1f), new Vector3(1, .3f, 0), 62);
            }
            if (side == 1 && pulled >= OffAt && state.Shirt != ShirtGone)
                return new Hold(.2f, -.04f + Mathf.Sin(now * 2.3f) * .015f, .42f, new Vector3(-.1f, .1f, 1), Vector3.down, 10);
            return null;
        }
    }
}

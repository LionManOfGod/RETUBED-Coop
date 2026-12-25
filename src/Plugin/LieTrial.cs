using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.Ballistics;
using Footlong.Content;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Lowers a figure in this player's clothes from standing to the floor. Checks that nothing sinks in, that
    // bullets meet the body where it lies, and that the name tag stays on the head and turns to the viewer.
    internal static class LieTrial
    {
        internal static readonly bool On = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_LIE") == "1";
        internal static bool Started, Done;

        internal static IEnumerator Run(Player player, RemoteTarget target, CombatItems items, Appearance look, Func<string, float, Transform> marker)
        {
            Started = true;
            var markers = new[] { marker("lying head", .2f), marker("lying left", .09f), marker("lying right", .09f) };
            var view = new PlayerView(items, markers);
            float height = look.Height, ground = player.Playspace.position.y;
            var home = player.Head.position + Vector3.right * 1.5f;
            var turn = Quaternion.Euler(0, 200, 0);
            uint hat = look.Worn[0];
            try
            {
                var hats = new[] { ("own", hat) }.Concat(new[] { "HardHat", "LightHelmet", "MediumHelmet" }
                    .Select(n => (n, items.TryGetId(items.TrialItem("extref://footlong.base/SosigHeadwear_" + n), out uint id) ? id : 0))).ToArray();
                foreach (var step in OwnHits(player, turn)) yield return step;
                OwnGear.TrialHead = null;
                foreach (float at in new[] { 1.65f, 1.3f, 1.05f, .95f, .7f, .4f, .2f, .1f, 1.2f, 1.65f })
                {
                    for (int frame = 0; frame < 60; frame++)
                    {
                        markers[0].SetPositionAndRotation(new Vector3(home.x, ground + at, home.z), turn * Quaternion.Euler(at < .5f ? -15 : 0, at < .5f ? 40 : 0, 0));
                        for (int side = 0; side < 2; side++)
                            markers[side + 1].SetPositionAndRotation(markers[0].position + turn * new Vector3(side == 0 ? -.25f : .25f, Mathf.Max(-.35f, .06f - at), .3f), turn);
                        look.Height = at;
                        view.Update(look, 1, null);
                        view.ShowTag("Brother", player.Head.position);
                        look.Height = height;
                        if (view.TrialLowest(ground) < -.03f) Debug.Log($"[Lie] {at} {frame} limbs {view.TrialLimbs(ground)}");
                        if (frame % 6 == 0) Check(view.TrialLowest(ground), at, frame);
                        yield return null;
                    }
                    Debug.Log($"[Lie] height={at} lying={view.Posture.Lying:F2} lowest skin={view.TrialLowest(ground):F3} gear={view.TrialGearLowest(ground):F3}");
                    if (view.Posture.Lying > .5f != at < .72f) throw new InvalidOperationException("The body is in the wrong pose.");
                    if (at < .72f && view.TrialGearLowest(ground) < 0) throw new InvalidOperationException("Worn gear is in the floor.");
                    view.TrialPicture($"lie-{at * 100:F0}.png", new Vector3(1.6f, .9f, 1.4f), 0, look);
                    if (at != .2f) continue;
                    view.AlignBody(target);
                    if (!target.Lies) throw new InvalidOperationException("The hit area did not lie down.");
                    yield return null;
                    yield return null;
                    var round = items.TrialItem("extref://footlong.base/Round_9x19mm_FMJ_115gr").GetProperty<ItemRoundDef>();
                    foreach (float along in new[] { .1f, .5f, .9f })
                    {
                        view.AlignBody(target);
                        int hits = target.HitCount;
                        float before = target.Health;
                        var aim = Vector3.Lerp(target.Feet, target.Neck, along);
                        Ballistics.Instance.Spawn(round.ProjectileDef.Baked(), Vector3.down * 337).WithPosition(aim + Vector3.up * .5f).WithSource(player.GetDamageSource());
                        yield return new WaitForSeconds(.1f);
                        if (target.HitCount == hits) throw new InvalidOperationException($"A bullet missed the lying body at {along}.");
                        Debug.Log($"[Lie] hit at {along} damage={before - target.Health:F1}");
                    }
                    target.Lies = false;
                }
                foreach (var step in Rolls(player, view, look, markers, home, ground, turn)) yield return step;
                foreach (var (name, id) in hats)
                {
                    look.Worn[0] = id;
                    look.Sequence[0]++;
                    view.Update(look, 1, null);
                    yield return null;
                    foreach (int around in new[] { 0, 90, 180 })
                    {
                        view.Update(look, 1, null);
                        view.TrialPicture($"tag-{name}-{around}.png", Quaternion.Euler(0, around, 0) * new Vector3(0, .1f, .95f), 1, look);
                    }
                    foreach (float low in new[] { .25f, .5f, .9f }) view.TrialPicture($"tag-{name}-low-{low * 100:F0}.png", new Vector3(.1f, -low, .8f), 1, look);
                    foreach (int feet in new[] { 10, 30, 60 })
                        view.TrialPicture($"dist-{name}-{feet}-name.png", new Vector3(.06f, .02f, .3048f).normalized * feet * .3048f, 1, look, 2);
                    if (view.Tag == null || !view.Tag.Shown) throw new InvalidOperationException("No name tag.");
                    if (name == "HardHat")
                        foreach (var (paint, color) in new[] { ("tan", new Color(.8f, .68f, .48f)), ("yellow", new Color(.95f, .8f, .1f)), ("white", Color.white) })
                        {
                            view.TrialPaint(color);
                            view.TrialPicture($"paint-{paint}-3.png", new Vector3(0, .1f, .95f), 1, look, 2);
                            view.TrialPicture($"paint-{paint}-30.png", new Vector3(.06f, .02f, .3048f).normalized * 30 * .3048f, 1, look, 2);
                        }
                    yield return null;
                }
                view.TrialPicture("tag-above.png", new Vector3(.2f, .9f, .5f), 1, look);
                Debug.Log("[Lie] PASS the body stays above the floor, is hit where it lies and wears its name.");
            }
            finally
            {
                OwnGear.TrialHead = null;
                look.Worn[0] = hat;
                look.Height = height;
                view.Dispose();
                foreach (var each in markers) Object.Destroy(each.gameObject);
                Done = true;
            }
        }

        private static IEnumerable OwnHits(Player player, Quaternion turn)
        {
            OwnGear.TrialHead = (turn, .22f);
            for (int frame = 0; frame < 30; frame++) yield return null;
            var box = (PlayerHitbox)HarmonyLib.AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(player);
            for (int i = 0; i < 3; i++)
            {
                var from = Vector3.Lerp(OwnGear.Body.Feet, OwnGear.Body.Neck, .1f + .4f * i) + Vector3.up * .5f;
                if (!Physics.RaycastAll(from, Vector3.down, 1, ~0, QueryTriggerInteraction.Collide).Any(h => h.collider == box.Collider))
                    throw new InvalidOperationException("The player's own hit area did not lie down.");
            }
            Debug.Log("[Lie] own hit area lies down.");
        }

        // The head of somebody on the floor who looks ahead, to the left, turns on a side, on the back, looks down
        // at the belt from there and turns over again.
        private static IEnumerable Rolls(Player player, PlayerView view, Appearance look, Transform[] markers, Vector3 home, float ground, Quaternion turn)
        {
            var crown = turn * Vector3.forward;
            Quaternion Head(Vector3 face, Vector3 up) => Quaternion.LookRotation(face, up);
            Vector3 right = turn * Vector3.right, sky = Vector3.up;
            var belt = player.wearableSlots.belt.transform;
            var chest = player.wearableSlots.chest.transform;
            if (!belt.IsChildOf(player.Torso) || !chest.IsChildOf(player.Torso)) throw new InvalidOperationException("Worn gear is not on the torso.");
            Vector3 beltRest = player.Torso.InverseTransformPoint(belt.position);
            foreach (var (name, head, roll) in new[] {
                ("belly", Head(crown, sky), 0f), ("look left", Head((crown - right * 2).normalized, sky), 0f), ("face down", Head(-sky, crown), 0f),
                ("right side", Head(-right, crown), 90f), ("back", Head(sky, crown), 180f), ("back, eyes on the belt", Head((sky - crown).normalized, (crown + sky).normalized), 180f),
                ("back again", Head(sky, crown), 180f), ("left side", Head(right, crown), 90f), ("belly again", Head(crown, sky), 0f) })
            {
                for (int frame = 0; frame < 90; frame++)
                {
                    markers[0].SetPositionAndRotation(new Vector3(home.x, ground + .22f, home.z), head);
                    OwnGear.TrialHead = (head, .22f);
                    look.Height = .22f;
                    view.Update(look, 1, null);
                    view.ShowTag("Brother", player.Head.position);
                    yield return null;
                }
                var own = OwnGear.Body;
                float under = player.Head.position.y - .22f, off = Mathf.DeltaAngle(view.Posture.Roll, own.Roll);
                var hips = belt.position - player.Head.position;
                Debug.Log($"[Lie] {name}: roll={view.Posture.Roll:F0} own={own.Roll:F0} belt is {belt.position.y - under:F2} up, {-Vector3.Dot(hips, crown):F2} behind; chest front={player.Torso.forward} skin={view.TrialLowest(ground):F3}");
                if (Mathf.Abs(Mathf.Abs(view.Posture.Roll) - roll) > 22 || Mathf.Abs(off) > 6) throw new InvalidOperationException("The body rolled wrong: " + name);
                if (belt.position.y < under - .05f || Vector3.Dot(hips, crown) > -.3f) throw new InvalidOperationException("The belt is out of reach: " + name);
                Check(view.TrialLowest(ground), .22f, 0);
                view.TrialPicture($"roll-{name.Replace(' ', '-').Replace(",", "")}.png", new Vector3(1.3f, 1.2f, 1.1f), 0, look);
            }
            OwnGear.TrialHead = (turn, 1.65f);
            for (int frame = 0; frame < 60; frame++) yield return null;
            if ((player.Torso.InverseTransformPoint(belt.position) - beltRest).magnitude > .02f || Vector3.Dot(player.Torso.up, Vector3.up) < .99f)
                throw new InvalidOperationException("The belt did not come back.");
            OwnGear.TrialHead = null;
        }

        private static void Check(float lowest, float at, int frame)
        {
            if (lowest < -.03f) throw new InvalidOperationException($"The body is {-lowest:F2} m in the floor at height {at}, frame {frame}.");
        }
    }

    internal sealed partial class PlayerView
    {
        private static (int Limb, Vector3 At)[] skinPoints;

        // The lowest point of the body's skin over the floor, each point with the limb it belongs to. The head stays
        // where the player's is, so its neck end may go a little under the floor, which hides it.
        internal float TrialLowest(float ground)
        {
            skinPoints ??= GuideShirt.Read(bodyMesh).Item1.Select(p =>
            {
                int limb = Enumerable.Range(0, 4).OrderBy(i => (bind[i].rotation * p + bind[i].position).sqrMagnitude).First();
                return (limb, bind[limb].rotation * p + bind[limb].position);
            }).ToArray();
            return skinPoints.Min(p => bones[p.Limb].TransformPoint(p.At).y + (p.Limb == 3 ? .09f : 0)) - ground;
        }

        internal void TrialPaint(Color color)
        {
            foreach (var r in parts[0].Gear)
            {
                r.SetPropertyBlock(null);
                r.material.SetTexture("_BaseMap", Texture2D.whiteTexture);
                r.material.SetColor("_BaseColor", color);
            }
        }

        internal string TrialLimbs(float ground) => string.Join(" ", Enumerable.Range(0, 4).Select(i =>
            $"{i}: at={bones[i].position.y - ground:F2} up={bones[i].up.y:F2} low={skinPoints.Where(p => p.Limb == i).Min(p => bones[i].TransformPoint(p.At).y) - ground:F2}"));

        internal float TrialGearLowest(float ground) => new[] { 2, 3, 4 }.Select(i => parts[i]?.Mount).Where(m => m && m.gameObject.activeSelf)
            .Select(m => m.position.y - ground).DefaultIfEmpty(1).Min();

        internal void TrialPicture(string file, Vector3 from, int kind, Appearance state, int sharp = 1)
        {
            var focus = new GameObject("Focus").transform;
            focus.position = kind == 0 ? (bones[0].position + bones[3].position) / 2 : bones[3].position;
            var eye = focus.position + (kind == 0 ? from : markers[0].rotation * from);
            ShowTag("Brother", eye);
            var shown = root.GetComponentsInChildren<Renderer>().Concat(markers.SelectMany(m => m.GetComponentsInChildren<Renderer>())).Concat(tag.Renderers).ToArray();
            var layers = shown.Select(r => r.gameObject.layer).ToArray();
            GameObject floorShown = null;
            try
            {
                if (kind == 0)
                {
                    floorShown = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(floorShown.GetComponent<Collider>());
                    floorShown.GetComponent<Renderer>().sharedMaterial = markers[1].GetComponentInChildren<Renderer>(true).sharedMaterial;
                    floorShown.transform.position = new Vector3(focus.position.x, posture.Floor - .01f, focus.position.z);
                    floorShown.transform.localScale = new Vector3(2.4f, .02f, 2.4f);
                    floorShown.layer = 30;
                }
                foreach (var r in shown) r.gameObject.layer = 30;
                StashPanel.Capture(eye, focus, file, 1 << 30, sharp);
            }
            finally
            {
                for (int i = 0; i < shown.Length; i++) shown[i].gameObject.layer = layers[i];
                if (floorShown) Object.Destroy(floorShown);
                Object.Destroy(focus.gameObject);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Flight = RetubedCoop.GuideFlight;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace RetubedCoop
{
    // The guide in the Hub. Wave at him to talk, as with the game's own characters. He shows
    // how to wake a friend by going down himself. Every game has its own copy of him. The host
    // decides what he does, and each player gets their own choices.
    internal sealed partial class Guide : IDisposable
    {
        internal enum Choice : byte { Revive, God, Shirt, Goodbye, Hello, ShirtFrom, Take, Clothes }
        internal static readonly string[] Options = { "How do I revive my friends?", "God", "Nice shirt", "Where did you get that shirt?", "How do I get custom clothes?", "Goodbye" };
        private static readonly Choice[] choices = { Choice.Revive, Choice.God, Choice.Shirt, Choice.ShirtFrom, Choice.Clothes, Choice.Goodbye };
        // The only page he ever opens, and only when this player presses the button.
        // It comes from shop.txt in the build: his answer, the address and the button. Without that file nobody is asked.
        private static readonly string[] shop = ReadShop();
        internal static string ShopAnswer => shop?[0];
        internal static string Shop => shop?[1];
        internal static string OpenShop => shop?[2];
        internal const string ShopOpened = "It's open on your desktop", Back = "Back";
        private static string[] ReadShop()
        {
            var data = GuideShirt.Resource("shop.txt");
            if (data == null) return null;
            var lines = System.Text.Encoding.UTF8.GetString(data).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            return lines.Length == 3 && lines[1].StartsWith("https://", StringComparison.Ordinal) ? lines : null;
        }
        internal static Action<string> OpenPage = Application.OpenURL;
        // As the game does it for its own characters.
        private const float TalkWithin = 3, LeaveBeyond = 5;
        // How long he waits for the next blow before he gets up by himself.
        internal static float LessonSeconds = 20;

        internal static Guide Current { get; private set; }
        internal static Sosig Actor => Current?.actor;
        internal static bool Is(SosigBody body) => Current != null && body && body == Current.actor?.body;

        private static readonly AccessTools.FieldRef<SosigBody, float> limpFor = AccessTools.FieldRefAccess<SosigBody, float>("recoveringFromBallisticTick");
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.guide");
        private readonly Vector3 post;
        private readonly Quaternion facing;
        private readonly Transform stand;
        private readonly SosigProfile profile;
        private readonly SosigBehaviorGuard guard;
        private readonly GestureRecognition.WaveEitherHand wave = new GestureRecognition.WaveEitherHand();
        private readonly Chatter chatter = new Chatter();
        private readonly Stars stars = new Stars();
        private readonly Transform[] bones = new Transform[4];
        private Sosig actor;
        private GameObject figure;
        private SosigSkeleton skeleton;
        private readonly List<Renderer> skins = new List<Renderer>();
        private readonly MaterialPropertyBlock matrices = new MaterialPropertyBlock();
        private AudioSource voice;
        private IPlayingSound spoken;
        private float spokenAt;
        private bool Sounds => voice && (GameSound.Plays(spoken) || voice.isPlaying);
        private NPCDialogBox box;
        private bool talking, waking;
        private GuideState state;
        private byte heard;
        private float speakingUntil, downUntil, nextPlea, nextSend, nextTry, quietUntil, lastBlow, lastHostWord = float.MinValue;
        private readonly float[] window = new float[512];
        private readonly List<(GameObject Thing, Storable Item)> gifts = new List<(GameObject, Storable)>();

        internal bool Follows;
        internal Action<GuideState> Publish;
        internal Func<byte, bool> Ask;
        internal GuideState State => state;
        internal bool Talking => talking && box;
        internal string Recording => Sounds && voice.clip ? voice.clip.name : null;
        internal bool Speaking => Time.unscaledTime < speakingUntil;
        internal NPCDialogBox Box => box;
        internal int StarsShown => stars.Count;
        internal float Leaning => chatter.Lean.magnitude;
        internal string Words => Speaking ? said : "";
        private string said = "";
        internal IEnumerable<GameObject> Gifts => gifts.Select(g => g.Thing);
        internal static int Shot, Cut, Blows;

        internal Guide(HubManager hub, Player player)
        {
            var outlet = (Transform)AccessTools.Field(typeof(SosigExtruder), "extruderPosition").GetValue(hub.mainExtruder);
            var forward = Vector3.ProjectOnPlane(outlet.forward, Vector3.up).normalized;
            // On the other side of the machine from the multiplayer screen.
            var at = outlet.position - Vector3.Cross(Vector3.up, forward) * 1.25f + forward * .75f;
            var ground = player.CharacterController.Motor.StableGroundLayers;
            post = Physics.Raycast(at - Vector3.up * .5f, Vector3.down, out var floor, 10, ground, QueryTriggerInteraction.Ignore) ? floor.point : at - Vector3.up * 1.9f;
            facing = Quaternion.LookRotation(forward);
            stand = new GameObject("Co-op guide post").transform;
            stand.SetPositionAndRotation(post, facing);

            var model = ContentLoadManager.GetAssetsOfType<SosigProfile>().First(p => p.name == "SProfile_NPC_ForeMeat");
            profile = Object.Instantiate(model);
            profile.name = "Co-op guide";
            foreach (string name in new[] { "outfit", "equipment", "scannable" })
            {
                var field = AccessTools.Field(typeof(SosigProfile), name);
                field.SetValue(profile, Activator.CreateInstance(field.FieldType));
            }
            AccessTools.Field(typeof(SosigProfile), "behaviors").SetValue(profile, Array.Empty<ExternalReference<SosigBehavior>>());
            var other = Object.FindFirstObjectByType<SosigNPCSpawner>(FindObjectsInactive.Include);
            guard = ((ExternalReference<SosigBehaviorGuard>)AccessTools.Field(typeof(SosigNPCSpawner), "standBehavior").GetValue(other)).GetAsset();
            Current = this;
            Protect();
        }

        public void Dispose()
        {
            patch.UnpatchSelf();
            if (Current == this) Current = null;
            EndTalk(false);
            stars.Dispose();
            foreach (var gift in gifts) Settle(gift.Item);
            if (figure) Object.Destroy(figure);
            if (actor) Object.Destroy(actor.gameObject);
            if (stand) Object.Destroy(stand.gameObject);
            wounds?.Dispose();
            if (profile) Object.Destroy(profile);
            if (stats) Object.Destroy(stats);
        }

        private void Spawn()
        {
            if (figure) Object.Destroy(figure);
            if (actor) Object.Destroy(actor.gameObject);
            actor = Singleton<AIManager>.I.SpawnSosig(profile, post, facing, AIManager.Team.Friendly, true, 1);
            actor.name = "Co-op guide";
            ((SosigBehaviorGuard)actor.brain.AddBehavior(guard)).guardPointTransform = stand;
            if (GuideShirt.Worn) actor.body.WearWearable(Object.Instantiate(GuideShirt.Worn).GetComponent<SosigWearable>());

            // His meshes follow bones of their own, so his head can move while he talks without
            // pushing the real one.
            figure = new GameObject("Co-op guide figure");
            figure.SetActive(false);
            skeleton = figure.AddComponent<SosigSkeleton>();
            for (int i = 0; i < bones.Length; i++)
            {
                var field = AccessTools.Field(typeof(SosigSkeleton), "bone" + i);
                var source = (SosigSkeleton.Bone)field.GetValue(actor.body.skeleton);
                bones[i] = new GameObject("Bone " + i).transform;
                bones[i].SetParent(figure.transform, false);
                bones[i].SetPositionAndRotation(source.transform.position, source.transform.rotation);
                field.SetValue(skeleton, new SosigSkeleton.Bone { transform = bones[i], bindPose = source.bindPose });
            }
            figure.SetActive(true);
            skins.Clear();
            foreach (var skin in actor.GetComponentsInChildren<SosigSkinner>(true))
            {
                // Without a skeleton it leaves the drawing to Show.
                skin.skeleton = null;
                skins.Add(skin.Renderer);
            }

            var mouth = new GameObject("Voice");
            mouth.transform.SetParent(figure.transform, false);
            voice = mouth.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1;
            voice.dopplerLevel = 0;
            voice.minDistance = 2;
            voice.maxDistance = 25;
            // A new one of him starts at his place.
            if (!Follows) state.Flight = Flight.None;
            state.Down = waking = false;
            state.Progress = 0;
            MakeHands();
            MakeShirt();
            MakeAgile();
            wounds?.Dispose();
            wounds = actor.body.damageRenderer ? new WoundPainter(actor.body.damageRenderer) : null;
            cuts.Clear();
        }

        private bool Ready => actor && actor.body && actor.isActiveAndEnabled && actor.body.links.All(l => l && !l.IsExploded);

        internal void Update(Player player)
        {
            float now = Time.unscaledTime;
            // Somebody may carry him off or drop him down a shaft.
            if (!Ready || !Follows && state.Flight == Flight.None && (actor.body.links[1].transform.position - post).sqrMagnitude > 15 * 15)
            {
                if (now < nextTry) return;
                nextTry = now + 3;
                Spawn();
                return;
            }
            // A guest shows what the host's guide does. Alone, or without word from the host, he acts by himself.
            if (!Follows || now - lastHostWord > 4) Act(now);
            MoveFlight();
            Turn();
            Show(player, now);
            if (player && player.Head) Listen(player);
            Gifts_(now);
        }

        // What he does, where that is decided.
        private void Act(float now)
        {
            var body = actor.body;
            if (state.Flight != Flight.None)
            {
                Escape(now);
                if (now > nextSend) Tell(now);
                return;
            }
            if (downUntil < 0 && !state.Down && landed && Punch >= Contact) GoDown(now);
            Offer(now);
            if (state.Down)
            {
                limpFor(body) = 2;
                if (state.Progress >= Squad.WakeFull || now > downUntil)
                {
                    bool woken = state.Progress >= Squad.WakeFull;
                    state.Down = false;
                    state.Progress = 0;
                    body.RecoverFromBallistic();
                    waking = true;
                    wokenUp = woken;
                    nextPlea = now + 1;
                    Tell(now);
                }
                else if (!Speaking && now > nextPlea)
                {
                    bool close = !cheered && state.Progress > Squad.WakeFull * .55f;
                    cheered |= close;
                    Say(close ? GuideLine.Almost : GuideLine.BeatMe);
                }
            }
            else if (waking && now > nextPlea) { waking = false; Say(wokenUp ? GuideLine.Awake : GuideLine.GaveUp); }
            if (now > nextSend) Tell(now);
        }

        private float nextOw;
        private bool wokenUp, cheered;

        private void Complain()
        {
            if (Time.unscaledTime < nextOw || Busy || Speaking) return;
            nextOw = Time.unscaledTime + 4;
            Say(GuideLine.Ow);
        }

        private void Tell(float now)
        {
            nextSend = now + .5f;
            Publish?.Invoke(state);
        }

        private void GoDown(float now)
        {
            state.Down = true;
            state.Progress = 0;
            downUntil = now + LessonSeconds;
            cheered = false;
            nextPlea = now + 1.2f;
            actor.body.GoBallistic(3);
            // His own fist sends the head one way, and his feet leave the ground the other way.
            var links = actor.body.links;
            var away = -Vector3.ProjectOnPlane(links[2].transform.right, Vector3.up).normalized;
            links[3].rigidbody.AddForce(away * 5 + Vector3.up * 1.2f, ForceMode.VelocityChange);
            links[2].rigidbody.AddForce(away * 2 + Vector3.up * 1.2f, ForceMode.VelocityChange);
            links[0].rigidbody.AddForce(-away * 3.5f + Vector3.up * 2.2f, ForceMode.VelocityChange);
            Tell(now);
        }

        private void Say(GuideLine line)
        {
            state.Line = (byte)line;
            state.Count++;
            Hear();
            // The next plea comes a little after this one ends.
            nextPlea = speakingUntil + Random.Range(1.5f, 3);
            Tell(Time.unscaledTime);
        }

        private void Hear()
        {
            heard = state.Count;
            if (!voice || state.Line == 0 || state.Line > (byte)GuideLine.Clothes) return;
            var (clip, text) = GuideVoice.Pick((GuideLine)state.Line, state.Count);
            voice.Stop();
            voice.clip = clip;
            if (GameSound.Plays(spoken)) spoken.Stop();
            spoken = GameSound.Play(clip, voice.transform);
            spokenAt = Time.unscaledTime;
            voice.volume = GameSound.Volume(true);
            if (clip && spoken == null) voice.Play();
            said = text;
            // Nothing is written over his head, so a line without a recording is only a pause.
            speakingUntil = Time.unscaledTime + (clip ? clip.length : 1);
            if (state.Line is (byte)GuideLine.Hello or (byte)GuideLine.Goodbye) wavingUntil = Time.unscaledTime + 1.6f;
            pointingUntil = state.Line == (byte)GuideLine.Clothes ? Time.unscaledTime + Mathf.Max(PointSeconds, clip ? clip.length + .5f : 0) : 0;
            Debug.Log($"[Guide] Says: {text}{(clip ? "" : " (no recording yet)")}");
        }

        // Host: this player or a guest picked a sentence.
        internal void Answer(ulong who, Choice choice)
        {
            if (choice == Choice.Take) { Taken(who); return; }
            if (Busy) return;
            // He needs both hands, or nobody is there to take it any more.
            if (choice is Choice.Revive or Choice.Clothes || choice == Choice.Goodbye && who == state.For) KeepShirt(Time.unscaledTime);
            if (choice == Choice.Shirt) Compliment(who);
            else if (choice == Choice.Revive) { downUntil = -1; Say(GuideLine.ShowYou); }
            else Say(choice == Choice.God ? GuideLine.God : choice == Choice.Hello ? GuideLine.Hello : choice == Choice.ShirtFrom ? GuideLine.ShirtFrom : choice == Choice.Clothes ? GuideLine.Clothes : GuideLine.Goodbye);
        }

        // Guest: what the host's guide does.
        internal void Follow(GuideState next)
        {
            lastHostWord = Time.unscaledTime;
            bool first = !actor, news = next.Count != heard;
            state = next;
            if (first) heard = punched = next.Count;
            else if (news) Hear();
        }

        private void Show(Player player, float now)
        {
            // The game draws the meshes relative to where the skeleton stands.
            var origin = actor.body.skeleton.transform;
            figure.transform.SetPositionAndRotation(origin.position, origin.rotation);
            for (int i = 0; i < bones.Length; i++)
            {
                var link = actor.body.links[i].transform;
                bones[i].SetPositionAndRotation(link.position, link.rotation);
            }
            var head = bones[3].position;
            voice.transform.position = head;
            chatter.Move(bones[3], Loudness());
            MovePunch(now);
            MoveHands(now);
            MoveShirt(now);
            skeleton.ApplyToPropertyBlock(matrices);
            clothSkeleton.ApplyToPropertyBlock(clothMatrices);
            ShowWounds(now);
            var bounds = skeleton.GetBounds();
            bounds.Expand(.8f);
            foreach (var skin in skins)
            {
                if (!skin) continue;
                skin.bounds = bounds;
                skin.SetPropertyBlock(skin == shirt ? clothMatrices : matrices);
            }
            if (state.Down) stars.Show(new TrackedPose(head.x, head.y, head.z, 0, 0, 0, 1), Stars.For(state.Progress));
            else stars.Dispose();

        }

        private float Loudness()
        {
            if (!Speaking) return 0;
            var clip = voice.clip;
            if (!clip || !Sounds) return clip ? 0 : .04f;
            int from = Mathf.Clamp(spoken != null ? (int)((Time.unscaledTime - spokenAt) * clip.frequency) : voice.timeSamples, 0, Mathf.Max(0, clip.samples - window.Length));
            if (clip.samples < window.Length || !clip.GetData(window, from)) return .04f;
            float sum = 0;
            foreach (float sample in window) sum += sample * sample;
            return Mathf.Sqrt(sum / window.Length);
        }

        private bool Near(Player player, float within) => (player.transform.position - actor.body.links[0].transform.position).sqrMagnitude < within * within;

        private void Listen(Player player)
        {
            if (talking)
            {
                if (state.Down || state.Flight != Flight.None || !Near(player, LeaveBeyond)) { EndTalk(false); return; }
                if (!box) return;
                var hips = actor.transform.position;
                var toward = Vector3.ProjectOnPlane(player.transform.position - hips, Vector3.up).normalized;
                if (toward.sqrMagnitude > .5f) box.transform.SetPositionAndRotation(hips + Vector3.up + toward * .4f, Quaternion.LookRotation(toward));
                return;
            }
            if (Busy || Time.unscaledTime < quietUntil || !Near(player, TalkWithin)) return;
            var head = actor.body.HeadLink.transform.position;
            wave.Update(player.LeftHand.localPosition, player.RightHand.localPosition, head);
            if (!GestureRecognition.Facing(player.Head.position, player.Head.forward, head) ||
                !wave.WavingAt(player.LeftHand.position, player.LeftHand.right, player.RightHand.position, -player.RightHand.right, head) ||
                Singleton<AIManager>.I.EnvironmentLineCast(player.Head.position, head)) return;
            StartTalk();
        }

        private void StartTalk()
        {
            talking = true;
            box = Object.Instantiate(Singleton<AIManager>.I.npcDialogBoxPrefab).GetComponent<NPCDialogBox>();
            ShowChoices();
            box.Visible = true;
            Choose(Choice.Hello);
        }

        private void ShowChoices()
        {
            box.Clear();
            for (int i = 0; i < Options.Length; i++)
            {
                var choice = choices[i];
                if (choice == Choice.ShirtFrom && Shop == null) continue;
                box.AddDialogButton(Options[i], () => Pick(choice), false);
            }
        }

        private void ShowShop(bool opened)
        {
            box.Clear();
            box.AddDialogButton(opened ? ShopOpened : OpenShop, () =>
            {
                if (opened) return;
                OpenPage(Shop);
                ShowShop(true);
            }, false);
            box.AddDialogButton(Back, ShowChoices, false);
        }

        internal void Pick(Choice choice)
        {
            if (Busy) return;
            if (choice == Choice.ShirtFrom) ShowShop(false);
            if (choice is Choice.Goodbye or Choice.Revive) EndTalk(true);
            Choose(choice);
        }

        private void Choose(Choice choice)
        {
            if (!Follows) Answer(Me, choice);
            else Ask?.Invoke((byte)choice);
        }

        private void EndTalk(bool rest)
        {
            talking = false;
            if (rest) quietUntil = Time.unscaledTime + 2;
            if (box) Object.Destroy(box.gameObject);
            box = null;
        }

        // The shirt lies on his hand until this player takes it or he puts it back on.
        private void Give()
        {
            if (!GuideShirt.Item || gifts.Count > 0) return;
            var thing = Items.SpawnItem(GuideShirt.Item, bones[2].TransformPoint(.2f, 0, .5f), facing);
            var item = thing.GetComponent<Storable>();
            if (Body(thing) is { } body && body) body.isKinematic = true;
            gifts.Add((thing, item));
            Carry(thing.transform);
            Debug.Log("[Guide] Holds out his shirt.");
        }

        private static Rigidbody Body(GameObject thing) => thing.TryGetComponent<VirtualRigidbody>(out var part) && part.LocalRigidbody ? part.LocalRigidbody : thing.GetComponent<Rigidbody>();

        private static void Settle(Storable item)
        {
            if (item && Body(item.gameObject) is { } body && body) body.isKinematic = false;
        }

        private void Gifts_(float now)
        {
            for (int i = gifts.Count - 1; i >= 0; i--)
            {
                var (thing, item) = gifts[i];
                // Gone from here can only mean that it is stored or worn already.
                bool taken = !thing || (thing.GetComponent<Interactable>().IsBeingHeld || thing.transform.parent);
                if (thing && !taken && state.Shirt == ShirtOffered && state.For == Me) { Carry(thing.transform); continue; }
                gifts.RemoveAt(i);
                if (taken) { Settle(item); Choose(Choice.Take); }
                else if (thing) Object.Destroy(thing);
            }
        }

        // Wounds, dents and mustard. They stay for a minute after the last one, and then he is as good as new.
        private const float WoundSeconds = 60;
        private WoundPainter wounds;
        private float woundedAt = -1;
        internal static int Wounds;
        internal float Marks => wounds?.Marks ?? 0;
        internal static void Wounded() { if (Current != null) { Current.woundedAt = Time.unscaledTime; Wounds++; } }

        // Guest: the host's game says where.
        internal static void Wound(Gash gash)
        {
            if (Current == null || !Current.actor || Current.wounds == null) return;
            Wounded();
            var body = Current.actor.body;
            var links = new Transform[EnemySnapshot.LinkCount];
            for (int i = 0; i < links.Length; i++) links[i] = body.links[i].transform;
            if (gash.Kind == GashKind.Bleed) body.AddBleeding(gash.Damage, WoundPainter.At(links[gash.Link], gash.X, gash.Y, gash.Z), links[gash.Link].rotation * new Vector3(gash.EndX, gash.EndY, gash.EndZ), links[gash.Link]);
            else Current.wounds.Paint(gash, links, true);
        }

        private void ShowWounds(float now)
        {
            if (wounds == null) return;
            wounds.Show(skins.Where(s => s != shirt), matrices);
            wounds.Show(skins.Where(s => s == shirt), clothMatrices);
            if (woundedAt < 0 || now - woundedAt < WoundSeconds || state.Down) return;
            woundedAt = -1;
            actor.body.damageRenderer.ResetDamage();
        }

        // Where he is decided: a shot, a blade or a blow while he lies there.
        private void Hurt(GuideLine line)
        {
            if (Follows && Time.unscaledTime - lastHostWord <= 4) return;
            if (line == GuideLine.DontShoot) Shot++; else Cut++;
            // Those lines are about the lesson. At any other time he is only hurt.
            if (!state.Down) { Flee(GuideLine.Ow); return; }
            // He complains even in the middle of a plea, but does not cut himself off.
            if (Speaking && state.Line == (byte)line) return;
            Say(line);
        }

        private void Struck(BluntHitSummary hit)
        {
            float met = Mathf.Abs(Vector3.Dot(hit.normal, hit.relativeVelocity));
            bool fist = hit.soundClass == MeleeWeapon.BluntSoundClass.Punch;
            if (met < 1.5f || Time.unscaledTime - lastBlow < .12f) return;
            lastBlow = Time.unscaledTime;
            // The game makes the sound of a hard blow itself where it also makes the dent.
            if (Echoes || hit.strength <= 3) PresencePlugin.Thud(hit.position, hit.strength, (byte)(fist ? 3 : Mathf.Min((int)hit.soundClass, 2)));
            if (Follows && Time.unscaledTime - lastHostWord <= 4) return;
            if (!state.Down) { if (met < HardEnough) Complain(); else Flee(GuideLine.Ow); return; }
            // As much as the same blow does to a downed friend.
            float curve = Mathf.Sqrt(met + .5f) - 1;
            float damage = fist ? curve * 6 : Mathf.Clamp(hit.strength, 10 * Mathf.Min(1.5f, curve / 1.55f), 60);
            state.Progress = System.Math.Min((uint)Squad.WakeFull, state.Progress + (uint)(Mathf.Min(damage, Squad.HardestBlow) * 100));
            Blows++;
            downUntil = Mathf.Max(downUntil, Time.unscaledTime + LessonSeconds);
            Debug.Log($"[Guide] Hit for {damage:F1}, {state.Progress / 100f:F0} of {Squad.WakeFull / 100}.");
            Tell(Time.unscaledTime);
        }

        // A guest's blade, as the host hears about it.
        internal static bool Take(Sosig enemy, StrikeKind kind)
        {
            if (Current == null || !enemy || enemy != Current.actor || kind is StrikeKind.Blunt or StrikeKind.Shove or StrikeKind.Lean) return false;
            if (kind == StrikeKind.CutStart) Current.Hurt(GuideLine.DontCut);
            // It marks him like any blade, but nothing comes off.
            return kind == StrikeKind.Sever;
        }

        // Hits look as they do on everybody else, but nothing breaks, comes off or kills him, and he only says
        // his own lines. Pushing him still works.
        private void Protect()
        {
            void Hook(Type type, string prefix, params string[] names)
            {
                foreach (var method in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    // Bullets come in through the interface, and its method has a body of its own.
                    if (names.Contains(method.Name.Substring(method.Name.LastIndexOf('.') + 1))) patch.Patch(method, prefix: new HarmonyMethod(typeof(Guide), prefix));
            }
            Hook(typeof(SosigLink), nameof(OnShot), nameof(SosigLink.OnHit), nameof(SosigLink.OnWearableHit), nameof(SosigLink.ShockwaveHit));
            Hook(typeof(SosigLink), nameof(OnBlunt), nameof(SosigLink.BluntHit));
            Hook(typeof(SosigLink), nameof(OnCut), nameof(SosigLink.StartCut));
            Hook(typeof(SosigLink), nameof(OnCutting), nameof(SosigLink.UpdateCut));
            Hook(typeof(SosigLink), nameof(OnCutEnd), nameof(SosigLink.EndCut));
            Hook(typeof(SosigLink), nameof(LinkSafe), nameof(SosigLink.DamageIntegrity),
                nameof(SosigLink.SeverJoint), nameof(SosigLink.BreakJoint), nameof(SosigLink.PartiallySever));
            Hook(typeof(SosigBody), nameof(BodySafe), nameof(SosigBody.TookDamage), nameof(SosigBody.DepleteMustard), nameof(SosigBody.NeckBreak),
                nameof(SosigBody.Hobble), nameof(SosigBody.BreakBack), nameof(SosigBody.Concuss), nameof(SosigBody.Die), nameof(SosigBody.ExplodeLink), nameof(SosigBody.SeverLink),
                nameof(SosigBody.Stabbed), nameof(SosigBody.Sliced));
            foreach (var method in typeof(SosigBrain).GetMethods().Where(m => m.Name == nameof(SosigBrain.Speak) && m.ReturnType == typeof(bool)))
                patch.Patch(method, prefix: new HarmonyMethod(typeof(Guide), nameof(Hush)));
        }

        private static float lastShot;
        private static bool OnShot(SosigLink __instance)
        {
            if (!Is(__instance.body)) return true;
            if (Time.unscaledTime - lastShot > .25f) Debug.Log("[Guide] Shot.");
            lastShot = Time.unscaledTime;
            Current.Hurt(GuideLine.DontShoot);
            return Marks_(__instance);
        }
        private static bool OnBlunt(SosigLink __instance, BluntHitSummary __0)
        {
            if (!Is(__instance.body)) return true;
            Current.Struck(__0);
            return Marks_(__instance);
        }
        // With a host, only his game makes the marks and tells the others.
        private bool Echoes => Follows && Time.unscaledTime - lastHostWord <= 4;
        private static bool Marks_(SosigLink link)
        {
            if (Current.Echoes) return false;
            link.body.PainShudder(.5f, link.linkIndex);
            return true;
        }

        // A blade that the game did not see go in must not go on or come out either.
        private readonly HashSet<(SosigLink, MeleeBlade.Cut)> cuts = new HashSet<(SosigLink, MeleeBlade.Cut)>();
        private static bool OnCut(SosigLink __instance, MeleeBlade.Cut __0)
        {
            if (!Is(__instance.body)) return true;
            Current.Hurt(GuideLine.DontCut);
            if (__0 == null || !Marks_(__instance)) return false;
            Current.cuts.Add((__instance, __0));
            return true;
        }
        private static bool OnCutting(SosigLink __instance, MeleeBlade.Cut __0) => !Is(__instance.body) || Current.cuts.Contains((__instance, __0));
        private static bool OnCutEnd(SosigLink __instance, MeleeBlade.Cut __0) => !Is(__instance.body) || Current.cuts.Remove((__instance, __0));
        private static bool LinkSafe(SosigLink __instance) => !Is(__instance.body);
        private static bool BodySafe(SosigBody __instance) => !Is(__instance);
        private static bool Hush(SosigBrain __instance, ref bool __result)
        {
            if (Current == null || !Current.actor || Current.actor.brain != __instance) return true;
            __result = false;
            return false;
        }
    }
}

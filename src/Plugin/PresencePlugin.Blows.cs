using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Damage;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Fists and melee weapons knock players back, whether another player or an enemy
    // swings them. The game itself only does that to its enemies.
    public sealed partial class PresencePlugin
    {
        private static ConfigEntry<bool> knockback, comfort, friendlyMelee;
        internal static int Dealt, Taken, Punches, Stabs, Wounded;
        internal static float TrialGained, TrialVignette;
        internal static void TrialOptions(PoseSession session, bool strike)
        {
            walker.Config.SaveOnConfigSet = false;
            comfort.Value = friendlyMelee.Value = true;
            if (strike) session.PublishKnock(Describe(walker.targets.Keys.First(), KnockKind.Player, Vector3.down * .3f, Vector3.forward * 5, 3, 5, 3));
        }
        internal static string TrialReach;

        private static ConfigEntry<bool> printGear, customClothes, nameTags, raidBots, ownFigure, friendlyFire;
        private static readonly ConfigEntry<Sharing.Who>[] sharing = new ConfigEntry<Sharing.Who>[Sharing.Uses];
        private static ConfigEntry<Networks> networkChoice;
        private static ConfigEntry<MicMode> microphone;
        private static ConfigEntry<string> microphoneDevice, playerName;

        internal static string TrialDevice => microphoneDevice.Value;
        internal static void TrialMicrophone()
        {
            walker.Config.SaveOnConfigSet = false;
            microphoneDevice.Value = "";
        }

        private void BindOptions()
        {
            BindServer();
            microphone = Config.Bind("Voice", "Microphone", MicMode.HoldLeftStick, "When the other players hear you. AlwaysOn sends only while you speak. The Co-op page of the wrist menu changes this too.");
            ProximityVoice.Cleaning = Config.Bind("Voice", "Remove echo and noise", true, "Takes the sound of your headset's speakers and steady noise out of your microphone, so that the other players do not hear themselves or your fan.");
            microphoneDevice = Config.Bind("Voice", "Microphone device", "", "The microphone to use, by its Windows name. Empty uses the Windows default. The Co-op page of the wrist menu changes this too.");
            playerName = Config.Bind("Player", "Name", "", "What the other players call you. Up to 16 letters, numbers, spaces and - _ . '. Empty shows a player number. The multiplayer screen in the Hub changes this too.");
            roomAbout = Config.Bind("Player", "Room description", "", "What the room list says about the rooms you host. Up to 160 characters. The multiplayer screen in the Hub asks for it when you host.");
            playerName.SettingChanged += (sender, change) => session?.SetName(OwnRoomName);
            knockback = Config.Bind("Knockback", "Knockback", false, "Punches and melee weapons knock you back, from the other player and from enemies.");
            comfort = Config.Bind("Knockback", "Comfort vignette", false, "Darkens the edges of your view while you are knocked back or pushed. For motion sickness.");
            HeavyHands.On = Config.Bind("Knockback", "Heavy punches on enemies", false, "Your hands and blunt weapons push enemies back and hurt them more the harder you hit. A hard blow knocks them down. In a room the host's setting counts.");
            HeavyHands.Start(new HarmonyLib.Harmony("lionmanofgod.coop.heavyhands"));
            printGear = Config.Bind("Looks", "Use outfit on rigs and backpacks", true, "Prints the pictures of a player's outfit on their chest rig, backpack, helmet and mask too. Only you see the difference. The Co-op page of the wrist menu changes this too.");
            customClothes = Config.Bind("Looks", "Show custom clothes", true, "Auto approve: outfits with pictures that other players made are approved as soon as you see them. Off keeps new ones hidden until you approve them. The Co-op page of the wrist menu and the multiplayer screen in the Hub change this too.");
            raidBots = Config.Bind("Raid", "Bots", true, "When you host a raid, squads of bots start where no player does. The multiplayer screen in the Hub changes this too.");
            GunSound.Start(new HarmonyLib.Harmony("lionmanofgod.coop.gunsound"));
            RunSquads.Bind(Config);
            LevelExtras.Bind(Config);
            // The trials that look at these need them.
            if (raidTrial == "runs") RunSquads.On.Value = true;
            if (raidTrial == "exit" || raidTrial == "rescue") LevelExtras.Guns.Value = LevelExtras.Keepers.Value = true;
            BindMatchmaking();
            CampaignTravel.InPlaceEnabled = (CampaignTravel.InPlaceTrial || ForceFallback) && Footlong.PortCompat.RecompPaths.Redirected ||
                Config.Bind("Network", "Keep the map on LAN host change", false,
                    "Experimental. Everyone must enable this before joining. Rebuilds enemies and loose items from the guest view. Use disposable saves.").Value;
            bestHost = Config.Bind("Network", "Best PC runs the levels", true, "When you start a level with friends, the room first moves to the PC with the best connection and speed. Whoever opened it keeps leading it. Off: rooms you open stay on your PC, and other players' rooms never move to it. Never for public rooms.");
            nameTags = Config.Bind("Looks", "Name tags", true, "Shows the other players' names in green on their foreheads. The Co-op page of the wrist menu changes this too.");
            ownFigure = Config.Bind("Looks", "See your own body", false, "Shows your own body and clothes when you look down, without the head. The Co-op page of the wrist menu changes this too.");
            networkChoice = Config.Bind("Network", "Play over", Networks.Automatic, "Automatic tries the internet, then Tailscale, then LAN. The Network button on the multiplayer screen changes this too.");
            foreach (var (use, name, what) in new[]
            {
                (Sharing.Stash, "Open my stash", "look in your stash, take things out and put things in"),
                (Sharing.Items, "Use what I put down", "use and keep what you put down in the Hub"),
                (Sharing.Upgrades, "Buy my upgrades", "buy upgrades at your vendo, with your resources"),
                (Sharing.Spawner, "Use my spawner", "spawn your unlocked items at your vendo, with your resources"),
                (Sharing.Gear, "Take from my holsters", "take things from your holsters, backpack and body in the Hub, and put things in")
            })
            {
                sharing[use] = Config.Bind("Sharing", name, Sharing.Who.Friends, "Who may " + what + ". Friends are the players on your friends list. This is for the Hub. In a run everybody shares what is there. The panel beside your vendo in the Hub changes this too.");
                int index = use;
                void Set() => Sharing.Allowed[index] = smoke ? Sharing.Who.Anyone : sharing[index].Value;
                sharing[use].SettingChanged += (sender, change) => Set();
                Set();
            }
            friendlyFire = Config.Bind("Sharing", "Friendly fire", true, "When you host: whether players can hurt each other. In a raid the other squads always can. The co-op settings in the Hub change this too.");
            friendlyFire.SettingChanged += (sender, change) => session?.SetFriendlyFire(friendlyFire.Value, clock.ElapsedMilliseconds, smoke);
            OwnFigure.Shown = ownFigure.Value;
            ownFigure.SettingChanged += (sender, change) => OwnFigure.Shown = ownFigure.Value;
            OwnFigure.Repaint = view => { if (session != null) Repaint(session.LocalId, view); };
            OwnFigure.Start();
            // The old name was saved as off in everybody's settings.
            friendlyMelee = Config.Bind("Knockback", "Players hurt each other in melee", true, "The other players' punches, blades and blows with a gun hurt you.");
            OptionsPage.Open(microphone, ("Remove echo and noise", ProximityVoice.Cleaning), ("Best PC runs levels", bestHost), ("Melee hurts you", friendlyMelee), ("Knockback", knockback), ("Heavy punches on enemies", HeavyHands.On), ("Comfort vignette", comfort), ("Use outfit on gear", printGear), ("Auto approve custom outfits", customClothes), ("Name tags", nameTags), ("See your own body", ownFigure), ("Better guns at the exits", LevelExtras.Guns), ("Shopkeepers always in their levels", LevelExtras.Keepers), ("Doors can be shot down", LevelExtras.Doors));
            PlayerView.Tags = nameTags.Value;
            nameTags.SettingChanged += (sender, change) => PlayerView.Tags = nameTags.Value;
            Clothes.Auto = customClothes.Value;
            customClothes.SettingChanged += (sender, change) => Clothes.Auto = customClothes.Value;
            PlayerView.PrintGear = printGear.Value;
            printGear.SettingChanged += (sender, change) => PlayerView.PrintGear = printGear.Value;
        }

        // What each part of an enemy weighs. A player takes off as fast as that part would.
        internal const float LimbMass = 10;
        // The hand behind a held weapon keeps pushing. The game gives a fist this weight.
        private const float HandMass = 5;
        private const float FistCarries = 3.4f, FistMost = 5, ShoveMost = 3.5f;
        private float shoveNoted;
        private readonly Dictionary<ulong, float> shoveAgain = new Dictionary<ulong, float>();
        internal static int Shoved;

        // A hand that rests on somebody's body and goes on pushing moves them along. A light touch does not.
        private void PressOn(ulong victim, InteractionHand hand, Contact contact, float depth, Vector3 head)
        {
            if (shoveAgain.TryGetValue(victim, out float again) && Time.fixedTime < again && again - Time.fixedTime < 1) return;
            var way = new Vector3(-contact.Way.x, 0, -contact.Way.z);
            if (way.sqrMagnitude < .1f) return;
            way.Normalize();
            float speed = Mathf.Min(ShoveMost, Mathf.Max(0, Vector3.Dot(HandSpeed(hand, contact.At), way)) + Mathf.Max(0, depth - .06f) * 6);
            if (speed < .3f) return;
            shoveAgain[victim] = Time.fixedTime + .1f;
            if (session.PublishKnock(Describe(victim, KnockKind.Shove, contact.At - head, way * (speed * LimbMass), 0, 0, 0))) Shoved++;
        }

        private Vector3 thrown;
        private float shoved;

        private Vector3 TakeKnock()
        {
            var push = thrown;
            thrown = Vector3.zero;
            if (push != Vector3.zero) { TrialGained = push.magnitude; Moved(TrialGained); }
            return push;
        }

        // How fast something other than the player's own stick moves the view.
        private void Moved(float speed) => shoved = Mathf.Max(shoved, speed);

        private static void AfterVignette(Player __instance, TunnelingVignette ____vignette, float ____vignetteStrength)
        {
            if (!walker || walker.session == null || walker.shoved <= 0) return;
            if (comfort.Value && ____vignette && !Singleton<Settings>.I.settings["vignette"].boolValue)
                TrialVignette = Mathf.Max(TrialVignette, ____vignette.strength = Mathf.Min(walker.shoved, __instance.CharacterController.Velocity.magnitude) * ____vignetteStrength);
            // The game brakes a standing player this fast. In the air nothing does.
            if (__instance.CharacterController.Motor.GroundingStatus.IsStableOnGround) walker.shoved = Mathf.Max(0, walker.shoved - 5 * Time.deltaTime);
        }

        private void PatchBlows()
        {
            RaidBots.Beat = Beaten;
            bumping.Patch(AccessTools.Method(typeof(DamageCalculator), nameof(DamageCalculator.CalculateBallisticPlayerDamage)), postfix: new HarmonyMethod(typeof(RaidBots), nameof(RaidBots.Sniped)));
            HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(PresencePlugin), name);
            bumping.Patch(AccessTools.Method(typeof(Player), "Update_Vignette"), postfix: Hook(nameof(AfterVignette)));
            bumping.Patch(AccessTools.Method(typeof(PlayerHitbox), nameof(PlayerHitbox.MeleeHit)), postfix: Hook(nameof(AfterMelee)));
            bumping.Patch(AccessTools.Method(typeof(SosigHoldable), nameof(SosigHoldable.PlayPlayerHitSFX)), postfix: Hook(nameof(AfterEnemySwing)));
        }

        // The game tells the hit first and the weapon that made it right after.
        private static (PlayerHitbox Box, DamageSummary Hit, int Frame) struck;
        private static void AfterMelee(PlayerHitbox __instance, DamageSummary __0)
        {
            struck = default;
            if (!walker || walker.session == null) return;
            // A Meathack has no such weapon to ask.
            if (__0.source.name == "Meathack") walker.EnemyBlow(__instance, __0, LimbMass);
            else struck = (__instance, __0, Time.frameCount);
        }

        private static void AfterEnemySwing(SosigHoldable __instance)
        {
            var (box, hit, frame) = struck;
            struck = default;
            if (!box || frame != Time.frameCount || !walker || walker.session == null || !__instance.Rigidbody || hit.direction.sqrMagnitude < .01f) return;
            walker.EnemyBlow(box, hit, HandMass + 1 / Impact.Give(__instance.Rigidbody, hit.position, hit.direction.normalized));
        }

        private void EnemyBlow(PlayerHitbox box, DamageSummary hit, float mass)
        {
            var push = hit.direction / (1 / mass + 1 / LimbMass);
            ulong victim = box is RemoteHitbox remote ? targets.FirstOrDefault(t => t.Value == remote.Owner).Key : session.LocalId;
            if (victim == 0) return;
            Shove(victim, hit.position, push);
            var head = victim == session.LocalId ? player.Head.position : targets[victim].HeadPosition;
            var knock = Describe(victim, KnockKind.Enemy, hit.position - head, push, 0, 0, 0);
            if (victim == session.LocalId) Apply(knock, true); else session.PublishKnock(knock);
        }

        private static Knock Describe(ulong victim, KnockKind kind, Vector3 at, Vector3 push, float strength, float damage, byte sound)
        {
            at = Vector3.ClampMagnitude(at, 3.9f);
            push = Vector3.ClampMagnitude(push, 490);
            return new Knock { Victim = victim, Kind = kind, X = at.x, Y = at.y, Z = at.z, Ix = push.x, Iy = push.y, Iz = push.z,
                Strength = Mathf.Clamp(strength, 0, 1900), Damage = Mathf.Clamp(damage, 0, 900), Sound = sound };
        }

        private long wokeAt = long.MinValue / 2;
        internal static int WakingBlows;

        // The host counts blunt blows on a downed player until they wake up.
        private void WakeBlow(ulong attacker, Knock knock)
        {
            var body = BodyFor(knock.Victim);
            if (body == null) return;
            var at = At(body[3]) + new Vector3(knock.X, knock.Y, knock.Z);
            if (attacker != session.LocalId) Thud(at, knock.Strength, knock.Sound);
            if (guest || !fallen.TryGetValue(knock.Victim, out var simulated)) return;
            var striker = attacker == session.LocalId ? local : targets.TryGetValue(attacker, out var other) ? other.Member : null;
            if (striker == null || (At(striker.Pose.Head) - at).sqrMagnitude > 3 * 3) return;
            // The host's own weapon already met the body itself.
            if (attacker != session.LocalId) simulated.Push(at, Vector3.ClampMagnitude(new Vector3(knock.Ix, knock.Iy, knock.Iz), 90));
            WakingBlows++;
            bool woke = squad.Wake(knock.Victim, attacker, knock.Damage);
            Debug.Log($"[Wake] Player {attacker} hit {knock.Victim} for {knock.Damage:F1}{(woke ? " and woke them" : "")}.");
        }

        // Host: what kind of blow the damage right now comes from, and where it goes.
        private byte? markStyle;
        private Vector3 markWay;
        internal static int BlowMarks;

        // The game's marks on a player are made for bullets: ten points leave a dot. A blade leaves a long cut, a stab a
        // deep hole and a fist or a club a wide bruise. These are the points a mark is drawn for, not what the blow took.
        private void MarkBlow(ulong id, Transform head, Vector3 at, float amount)
        {
            var side = Vector3.Cross(markWay.sqrMagnitude > .001f ? markWay.normalized : head.forward, Vector3.up);
            if (side.sqrMagnitude < .01f) side = head.right;
            void Mark(Vector3 spot, float size)
            {
                var local = Vector3.ClampMagnitude(head.InverseTransformPoint(spot), 3.5f);
                session.PublishWound(id, local.x, local.y, local.z, size);
            }
            BlowMarks++;
            if (markStyle == Knock.Slash)
            {
                var line = (side.normalized + Vector3.up * .5f).normalized;
                for (int i = -2; i <= 2; i++) Mark(at + line * (i * .055f), 9 + Mathf.Min(8, amount * .4f));
            }
            else Mark(at, markStyle == Knock.Stab ? 16 + Mathf.Min(14, amount * .5f) : 14 + Mathf.Min(18, amount * .6f));
        }

        private void OnKnock(ulong attacker, Knock knock)
        {
            if (knock.Kind == KnockKind.Wake) { WakeBlow(attacker, knock); return; }
            if (knock.Kind == KnockKind.Hurt)
            {
                // Host: this guest wants to be hurt by the other player's blows.
                if (guest || !targets.TryGetValue(attacker, out var target)) return;
                var by = knock.Victim != session.LocalId && targets.TryGetValue(knock.Victim, out var other) ? other.Id : player.AIEntity;
                var part = knock.Y > -.15f && target.HeadBox ? target.HeadBox : target.TorsoBox;
                // Their armor counts, as it does against an enemy.
                var blow = player.GetDamageSource();
                blow.entity = by;
                markStyle = knock.Sound;
                markWay = new Vector3(knock.Ix, knock.Iy, knock.Iz);
                try { if (part) part.ReceiveMelee(new DamageSummary { amount = knock.Damage, collider = part.Collider, position = target.HeadPosition + new Vector3(knock.X, knock.Y, knock.Z), source = blow }); }
                finally { markStyle = null; }
                return;
            }
            if (appliedPhase != Life.Standing || !player || !player.Head || BeingGround(session.LocalId)) return;
            if (knock.Kind == KnockKind.Throw)
            {
                Throw(player, new Vector3(knock.Ix, knock.Iy, knock.Iz) / LimbMass);
                var there = player.Head.position + new Vector3(knock.X, knock.Y, knock.Z);
                if (knock.Sound < Knock.Stab) HeavySteps.Thwack(there); else Thud(there, knock.Strength, knock.Sound);
                return;
            }
            // The blow after the one that woke them does not put them down again.
            if (knock.Kind == KnockKind.Player && clock.ElapsedMilliseconds - wokeAt < 1500) return;
            if (knock.Kind == KnockKind.Shove)
            {
                // The hand leads. Nobody is pushed faster than it.
                var way = Vector3.ClampMagnitude(new Vector3(knock.Ix, 0, knock.Iz), ShoveMost * LimbMass);
                knock.Ix = way.x; knock.Iy = 0; knock.Iz = way.z;
                Apply(knock, false);
                return;
            }
            Apply(knock, knock.Kind == KnockKind.Enemy);
            if (knock.Kind == KnockKind.Enemy) return;
            var at = player.Head.position + new Vector3(knock.X, knock.Y, knock.Z);
            Thud(at, knock.Strength, knock.Sound);
            if (!friendlyMelee.Value || knock.Damage <= 0) return;
            Wounded++;
            if (guest) { session.PublishKnock(Describe(attacker, KnockKind.Hurt, at - player.Head.position, new Vector3(knock.Ix, knock.Iy, knock.Iz), 0, knock.Damage, knock.Sound)); return; }
            var box = (PlayerHitbox)AccessTools.Field(typeof(Player), knock.Y > -.15f ? "_hitboxHead" : "_hitboxTorso").GetValue(player);
            var source = player.GetDamageSource();
            if (targets.TryGetValue(attacker, out var striker)) source.entity = striker.Id;
            markStyle = knock.Sound;
            markWay = new Vector3(knock.Ix, knock.Iy, knock.Iz);
            try { box.MeleeHit(new DamageSummary { amount = knock.Damage, collider = box.Collider, position = at, source = source }); }
            finally { markStyle = null; }
        }

        // Off their feet and away. As hard as it comes, on top of how fast they already go.
        internal static int Thrown;
        private void Throw(Player one, Vector3 push)
        {
            thrown += push;
            one.CharacterController.Motor.ForceUnground(.1f);
            Thrown++;
            Debug.Log($"[Knock] The Berserker throws this player at {push.magnitude:F1} m/s.");
        }

        // Host or alone: the Berserker's fist landed on this player. The game's difficulty does not change it.
        private static void Beaten(ulong id, Sosig by, Vector3 at, Vector3 push, float damage)
        {
            var one = Singleton<Player>.I;
            if (!walker || !one || !one.Head || walker.session != null && walker.BeingGround(id)) return;
            var source = by.GetDamageSource();
            source.weaponName = RaidBots.WeaponOf(by);
            byte sound = RaidBots.SoundOf(by);
            walker.Launch(id == 0 && walker.session != null ? walker.session.LocalId : id, push);
            var hit = new DamageSummary { amount = damage / Mathf.Max(.01f, RemoteTarget.NativeScale), position = at, direction = push, source = source };
            if (walker.session == null || id == walker.session.LocalId)
            {
                var box = (PlayerHitbox)AccessTools.Field(typeof(Player), "_hitboxTorso").GetValue(one);
                hit.collider = box.Collider;
                if (damage > 0) box.MeleeHit(hit);
                walker.Throw(one, push);
                if (sound >= Knock.Stab) Thud(at, damage * 2.4f, sound);
                return;
            }
            if (!walker.targets.TryGetValue(id, out var target) || !target.TorsoBox) return;
            hit.collider = target.TorsoBox.Collider;
            if (damage > 0) target.TorsoBox.ReceiveMelee(hit);
            walker.session.PublishKnock(Describe(id, KnockKind.Throw, at - target.HeadPosition, push * LimbMass, damage * 2.4f, 0, sound));
            if (sound >= Knock.Stab) Thud(at, damage * 2.4f, sound);
        }

        private void Apply(Knock knock, bool enemy)
        {
            if (!knockback.Value) return;
            var push = new Vector3(knock.Ix, knock.Iy, knock.Iz) / LimbMass;
            // Somebody who already flies that way is hit less hard, so blows do not pile up.
            float already = Vector3.Dot(player.CharacterController.Velocity + thrown, push.normalized);
            push = push.normalized * Mathf.Max(0, push.magnitude - Mathf.Max(0, already));
            thrown += push;
            Taken++;
            if (knock.Kind != KnockKind.Shove || Time.time - shoveNoted > 1)
                Debug.Log($"[Knock] {(knock.Kind == KnockKind.Shove ? "A hand" : enemy ? "An enemy" : "Another player")} knocked this player back at {push.magnitude:F2} m/s.");
            if (knock.Kind == KnockKind.Shove) shoveNoted = Time.time;
        }

        private static readonly Dictionary<byte, FMODUnity.EventReference> thuds = new Dictionary<byte, FMODUnity.EventReference>();
        internal static void Thud(Vector3 at, float strength, byte kind)
        {
            if (thuds.Count == 0)
            {
                var body = Resources.FindObjectsOfTypeAll<SosigBody>().FirstOrDefault();
                if (!body) return;
                foreach (var (i, name) in new[] { "bluntHitSoundSmall", "bluntHitSoundMed", "bluntHitSoundLarge", "bluntHitSoundPunch" }.Select((n, i) => ((byte)i, n)))
                    thuds[i] = (FMODUnity.EventReference)AccessTools.Field(typeof(SosigBody), name).GetValue(body);
            }
            if (kind >= Knock.Stab && !thuds.ContainsKey(kind))
            {
                var edge = Resources.FindObjectsOfTypeAll<AudioProfileMeleeBlade>().FirstOrDefault();
                if (!edge) kind = 0;
                else { thuds[Knock.Stab] = edge.Stab; thuds[Knock.Slash] = edge.Slash; }
            }
            if (Singleton<global::Audio>.I && thuds.TryGetValue(kind, out var sound))
                Singleton<global::Audio>.I.PlaySound(sound, new SoundParams { WorldPos = at, ExtraParameters = new[] { ("Intensity", strength / 20) } });
        }

        private sealed class Swing
        {
            internal Interactable Held;
            internal Rigidbody Body;
            internal Collider[] Shapes;
            internal readonly Dictionary<ulong, float> Touching = new Dictionary<ulong, float>(), Landed = new Dictionary<ulong, float>();
        }
        private readonly Swing leftSwing = new Swing(), rightSwing = new Swing();

        private void FixedUpdate()
        {
            LagLog.Fixed();
            if (session != null) foreach (var pair in this.fallen) pair.Value.FixedUpdate(guest ? BodyFor(pair.Key) : null);
            if (session == null || !player || !player.Head || appliedPhase != Life.Standing || Pause.IsPaused) return;
            foreach (var pair in avatars)
            {
                if (session.Parked(pair.Key) || !pair.Value[0]) continue;
                var fallen = BodyFor(pair.Key);
                if (fallen != null && !CanRescue(pair.Key)) continue;
                var head = fallen != null ? At(fallen[3]) : pair.Value[0].position;
                // The hand that carries them does not hit them.
                if (fallen == null || helping != pair.Key || !PoseFrame.Covers(helpingHand, Side.Left)) Reach(player.LeftInteractionHand, leftSwing, pair.Key, head, fallen);
                if (fallen == null || helping != pair.Key || !PoseFrame.Covers(helpingHand, Side.Right)) Reach(player.RightInteractionHand, rightSwing, pair.Key, head, fallen);
            }
        }

        private static readonly AccessTools.FieldRef<HandCollider, Collider[]> handShapes = AccessTools.FieldRefAccess<HandCollider, Collider[]>("colliders");

        private void Reach(InteractionHand hand, Swing swing, ulong victim, Vector3 head, TrackedPose[] fallen)
        {
            if (!hand || (hand.HoverPosition - (fallen != null ? At(fallen[1]) : head)).sqrMagnitude > 2.5f * 2.5f) { swing.Touching.Remove(victim); return; }
            var held = hand.HoldingInteractable ? hand.HoldingInteractable.Root : null;
            if (!swing.Body || swing.Held != held)
            {
                swing.Held = held;
                swing.Body = held ? held.Rigidbody : hand.collider ? hand.collider.GetComponent<Rigidbody>() : null;
                swing.Shapes = held ? held.GetComponentsInChildren<Collider>() : hand.collider ? handShapes(hand.collider) : null;
                swing.Touching.Clear();
            }
            if (!swing.Body || swing.Shapes == null) return;
            float height = session.Looks.TryGetValue(victim, out var look) && look.Height > .3f ? look.Height : 1.65f;
            float near = float.MaxValue;
            Vector3 at = default, middle = default;
            Collider part = null;
            foreach (var shape in swing.Shapes)
            {
                if (!shape || !shape.enabled || shape.isTrigger || !shape.gameObject.activeInHierarchy || shape is MeshCollider mesh && !mesh.convex) continue;
                if ((shape.bounds.ClosestPoint(head) - head).sqrMagnitude > height * height + 1) continue;
                var inside = Inside(fallen, head, height, shape.bounds.center);
                var surface = shape.ClosestPoint(inside);
                inside = Inside(fallen, head, height, surface);
                surface = shape.ClosestPoint(inside);
                // The head is a ball at the top of the body.
                float gap = (surface - inside).magnitude - (fallen == null && inside.y > head.y - .1f ? .13f : .18f);
                if (gap >= near) continue;
                near = gap;
                at = surface;
                middle = inside;
                part = shape;
            }
            // A fist that is stopped at the body has met it.
            if (!held && fallen == null && Touched(victim, hand == player.LeftInteractionHand ? 0 : 1, out var touch))
            {
                near = -.001f;
                at = touch.At;
                middle = at - touch.Way * .1f;
            }
            if (Handovers.Scripted && held) TrialReach = $"near={near:F2} at={at} head={head} speed={swing.Body.GetPointVelocity(at)} body={swing.Body.position} shapes={swing.Shapes.Length} touching={swing.Touching.ContainsKey(victim)}";
            if (near > .04f) { swing.Touching.Remove(victim); return; }
            if (near > 0 || swing.Touching.ContainsKey(victim)) return;
            swing.Touching[victim] = Time.fixedTime;
            var speed = held ? swing.Body.GetPointVelocity(at) : FistSpeed(hand, swing.Body);
            var swung = held ? HandSpeed(hand, at) : speed;
            var along = middle - at;
            if (along.sqrMagnitude < .0004f) along = speed;
            along.Normalize();
            // The game drags a held item after the hand, and for a moment that is far faster
            // than the hand itself. Only the swing counts.
            float met = Mathf.Min(20, Mathf.Min(Vector3.Dot(speed, along), Vector3.Dot(swung, along) * 1.1f));
            if (Handovers.Scripted) Debug.Log($"[Knock] Touch speed={speed} swung={swung} along={along} met={met:F2} near={near:F2}");
            // The game takes anything slower than this for a touch.
            if (met < .5f) return;
            // One swing is one blow. The item bounces off and is dragged back at once.
            if (swing.Landed.TryGetValue(victim, out float last) && Time.fixedTime - last < .35f) return;
            swing.Landed[victim] = Time.fixedTime;
            Hit(hand, swing, victim, head, at, along, met, part, fallen != null);
        }

        // How fast the player really moves this point, with the turn of the wrist.
        private static Vector3 HandSpeed(InteractionHand hand, Vector3 at)
        {
            var estimate = hand.velocityEstimator;
            if (!estimate) return Vector3.zero;
            var moved = estimate.GetVelocityEstimate();
            var turned = estimate.GetAngularVelocityEstimate();
            if (estimate.localSpace) { moved = estimate.localSpace.TransformVector(moved); turned = estimate.localSpace.TransformDirection(turned); }
            if (moved.magnitude < .6f && turned.magnitude < 3) return Vector3.zero;
            return moved + Vector3.Cross(turned, at - estimate.transform.position);
        }

        // The game moves an empty hand by placing it while nothing solid is near, and then
        // its body has no speed at all. The hand's own motion still tells.
        private Vector3 FistSpeed(InteractionHand hand, Rigidbody body)
        {
            var own = body.linearVelocity;
            if (!hand.velocityEstimator) return own;
            var moved = hand.velocityEstimator.GetVelocityEstimate();
            if (hand.velocityEstimator.localSpace) moved = hand.velocityEstimator.localSpace.TransformVector(moved);
            // Walking into somebody is not a punch.
            if (moved.sqrMagnitude < .6f * .6f) return Vector3.zero;
            return moved.sqrMagnitude > own.sqrMagnitude ? moved : own;
        }

        private static Vector3 Inside(TrackedPose[] fallen, Vector3 head, float height, Vector3 near)
        {
            if (fallen == null) return Spine(head, height, near);
            var best = At(fallen[0]);
            for (int i = 0; i < fallen.Length - 1; i++)
            {
                Vector3 a = At(fallen[i]), way = At(fallen[i + 1]) - a;
                var point = a + way * Mathf.Clamp01(Vector3.Dot(near - a, way) / Mathf.Max(.0001f, way.sqrMagnitude));
                if ((point - near).sqrMagnitude < (best - near).sqrMagnitude) best = point;
            }
            return best;
        }

        private static Vector3 Spine(Vector3 head, float height, Vector3 near) => new Vector3(head.x, Mathf.Clamp(near.y, head.y - height + .18f, head.y), head.z);

        private delegate void Multiplier(MeleeWeapon weapon, Collider shape, out float damage, out float extra);
        private static readonly Multiplier multiplier = (Multiplier)System.Delegate.CreateDelegate(typeof(Multiplier), AccessTools.Method(typeof(MeleeWeapon), "GetBluntDamageMultiplier"));

        private void Hit(InteractionHand hand, Swing swing, ulong victim, Vector3 head, Vector3 at, Vector3 along, float met, Collider part, bool down)
        {
            // The game steers how an empty hand is turned, so it cannot twist away from a blow.
            float mass = swing.Held ? 1 / Impact.Give(swing.Body, at, along) + HandMass : swing.Body.mass;
            float impulse = met / (1 / mass + 1 / LimbMass);
            var weapon = swing.Held ? part.GetComponentInParent<MeleeWeapon>() : null;
            float scale = 1, damage = 0;
            if (weapon) multiplier(weapon, part, out scale, out _);
            float strength = (Mathf.Sqrt(met + .5f) - 1) * 1.5f * scale;
            float muscle = Impact.OwnStrength();
            if (muscle > 0 && (!swing.Held || weapon)) impulse += LimbMass * Impact.Extra(impulse, muscle, LimbMass, swing.Body.mass);
            var blade = weapon ? weapon.blades.FirstOrDefault(b => b && b.IsBladeCollider(part)) : null;
            // Point first it goes in, edge first it cuts. The flat only hits.
            bool stab = blade && Vector3.Dot(blade.transform.forward, along) > .7f;
            bool slash = blade && !stab && blade.edges != MeleeBlade.Edges.None &&
                (blade.edges == MeleeBlade.Edges.Double ? Mathf.Abs(Vector3.Dot(blade.transform.right, along)) : Vector3.Dot(blade.transform.right, along)) > .5f;
            bool fist = !swing.Held && Singleton<Footlong.Input>.I.GetButton(Footlong.Input.XRKeyCode.Grip, hand.collider.hand);
            if (met > 1.5f)
            {
                // Twice as fast hurts nearly three times as much. And what makes this player stronger.
                float hard = Mathf.Pow(met / 6, 1.5f), own = Mathf.Max(1, muscle) * player.CurrentWeightClass.MeleeDamageScale;
                if (!swing.Held) damage = Mathf.Min(60, hard * (fist ? 25 : 8) * own);
                else
                {
                    // What an enemy does to a player with the same item, at a good swing of 6 m/s.
                    float usual = 10;
                    var root = part.GetComponentInParent<SerializableObjectRoot>();
                    var item = weapon && weapon.itemDef ? weapon.itemDef : root ? root.ItemDef.GetAsset() : null;
                    if (item && item.TryGetProperty<ItemSosigHoldableDef>(out var def) && def.playerMeleeDamage > 0) usual = def.playerMeleeDamage;
                    damage = usual * own * Mathf.Min(3, hard * 1.4f);
                    if (stab || slash) damage *= (stab ? 2 : 1.5f) * Mathf.Clamp(blade.bleedingMultiplier, .5f, 2);
                    // What the game reckons for this weapon's weight and shape.
                    else damage = Mathf.Max(damage, Mathf.Min(strength, 60));
                    damage = Mathf.Min(damage, 90);
                }
            }
            // Waking somebody takes as many blows as before.
            if (!down) damage *= HeavyHands.Share;
            // Only blunt blows wake somebody.
            if (down && (stab || slash)) damage = 0;
            // A blade that goes in does not shove as hard.
            if (stab) impulse *= .4f;
            byte sound = (byte)(swing.Held ? weapon ? Mathf.Min((int)weapon.bluntSoundClass, 2) : 1 : 3);
            if (met > 1.5f && (stab || slash)) sound = stab ? Knock.Stab : Knock.Slash;
            if (swing.Held) swing.Body.AddForceAtPosition(-along * impulse, at, ForceMode.Impulse);
            else swing.Body.AddForce(-along * impulse, ForceMode.Impulse);
            var push = along * impulse;
            // A fist weighs little, and a standing player brakes at once: a good punch moved them by a hand's width.
            if (!swing.Held && !down)
            {
                push = new Vector3(push.x * FistCarries, push.y, push.z * FistCarries);
                push = Vector3.ClampMagnitude(push, FistMost * LimbMass);
            }
            if (!down) push *= HeavyHands.Share;
            var blow = Describe(victim, down ? KnockKind.Wake : KnockKind.Player, at - head, push, Mathf.Max(0, strength), damage, sound);
            if (!session.PublishKnock(blow)) return;
            if (down && !guest) OnKnock(session.LocalId, blow);
            Dealt++;
            if (!swing.Held) Punches++;
            if (sound == Knock.Stab) Stabs++;
            Thud(at, strength, sound);
            hand.PlayHapticBuzz(Mathf.Clamp01(met / 4), .12f);
            Debug.Log($"[Knock] Hit player={victim} with {(swing.Held ? swing.Held.name : "a fist")} at {met:F1} m/s, mass={mass:F2} impulse={impulse:F1} damage={damage:F1} {(stab ? "stab" : slash ? "slash" : "blunt")}.");
            if (swing.Held) Debug.Log($"[Knock] item={(part.GetComponentInParent<SerializableObjectRoot>() is { } what && what.ItemDef.GetAsset() is { } known ? known.name : "?")} weapon={(bool)weapon}");
            if (weapon) Debug.Log($"[Knock] part={part.name} blade={(bool)blade} points={string.Join(" ", weapon.blades.Where(b => b).Select(b => Vector3.Dot(b.transform.forward, along).ToString("F2")))} hand={Vector3.Dot(hand.ControllerRefTransform().forward, along):F2}");
        }
    }
}

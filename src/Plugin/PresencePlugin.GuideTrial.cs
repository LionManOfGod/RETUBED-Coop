using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two games in the real Hub. The guest waves at the guide, asks about God, takes a shirt
        // and has the lesson. The host shoots and cuts him, and the guest beats him awake.
        private static readonly bool GuideTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") == "guide";
        private long guideAt, guideLimit;
        private int guideOffer, guideStep, guideStars = 7;
        private float guideLean;
        private bool guideWaving;
        private string guideHeard = "";

        // The guide reads the hands right after this.
        private void WaveInTrial()
        {
            if (!guideWaving || !Guide.Actor) return;
            var head = Guide.Actor.body.HeadLink.transform.position;
            var toward = (head - player.Head.position).normalized;
            var side = Vector3.Cross(Vector3.up, toward);
            player.RightHand.position = player.Head.position + toward * .3f + side * (.2f + .12f * Mathf.Sin(Time.unscaledTime * 16));
            player.RightHand.rotation = Quaternion.LookRotation(Vector3.up, side) * Quaternion.identity;
            player.RightHand.rotation = Quaternion.FromToRotation(-player.RightHand.right, toward) * player.RightHand.rotation;
        }

        // A tone instead of a voice: one line as 16 bits mono, one as 24 bits stereo.
        private string guidePlayed = "";
        private void RecordInTrial()
        {
            string folder = System.IO.Path.Combine(VoiceBank.Folder, "guide");
            System.IO.Directory.CreateDirectory(folder);
            foreach (var (name, bits, channels) in new[] { ("god", 16, 1), ("shirt", 24, 2) })
            {
                int rate = 44100, count = rate * 2, frame = bits / 8 * channels;
                using var file = new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(folder, name + ".wav")));
                file.Write(0x46464952); file.Write(36 + count * frame); file.Write(0x45564157);
                file.Write(0x20746d66); file.Write(16); file.Write((short)1); file.Write((short)channels); file.Write(rate); file.Write(rate * frame); file.Write((short)frame); file.Write((short)bits);
                file.Write(0x61746164); file.Write(count * frame);
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < channels; c++)
                    {
                        int value = (int)(.3f * Mathf.Sin(i * .03f) * (bits == 16 ? 32767 : 8388607));
                        file.Write((byte)value); file.Write((byte)(value >> 8));
                        if (bits == 24) file.Write((byte)(value >> 16));
                    }
            }
        }

        private int guideShown, guideShop;
        private string guidePage;
        private static void Portrait(string name, PlayerView view)
        {
            var chest = view.Chest;
            var forward = Vector3.ProjectOnPlane(chest.forward, Vector3.up).normalized;
            StashPanel.Capture(chest.position + forward * 1.2f, chest, name + "-front.png");
            StashPanel.Capture(chest.position - forward * 1.2f, chest, name + "-back.png");
        }

        // For trials: every backpack with a picture on it.
        private bool packsSeen;
        private System.Collections.IEnumerator PacksInTrial()
        {
            Paint("back", new Color(.6f, 0, .5f), Color.green);
            Paint("front", Color.blue, Color.yellow);
            for (float end = Time.time + 40; !viewsByPlayer.Values.Any(v => v.Tailored) && Time.time < end;) yield return new WaitForSeconds(.5f);
            var view = viewsByPlayer.Values.First();
            var log = new System.Text.StringBuilder();
            foreach (var pack in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d.HasProperty<ItemWearableDef>() && d.GetProperty<ItemWearableDef>().slot == ItemWearableDef.Slot.Backpack).OrderBy(d => d.name))
            {
                if (!view.TrialItem(pack, out uint id)) { Debug.Log("[Packs] no id for " + pack.name); continue; }
                GearPrint.TrialSeen = null;
                view.TrialPack = id;
                yield return new WaitForSeconds(.5f);
                var chest = view.Chest;
                var away = -Vector3.ProjectOnPlane(chest.forward, Vector3.up).normalized;
                StashPanel.Capture(chest.position + away * .95f - Vector3.Cross(Vector3.up, away) * .45f, chest, "pack-" + pack.name + "-1.png");
                StashPanel.Capture(chest.position + away * .95f + Vector3.Cross(Vector3.up, away) * .45f, chest, "pack-" + pack.name + "-2.png");
                if (GearPrint.TrialSeen is { } seen) log.AppendLine(pack.name + "\t" + seen.Span.x + "\t" + seen.Span.y + "\t" + string.Join(",", seen.Out.Select(z => float.IsInfinity(z) ? "x" : z.ToString("F3"))));
                else log.AppendLine(pack.name + "\tnothing printed");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(Footlong.PortCompat.RecompPaths.PersistentDataPath, "packs.txt"), log.ToString());
            Debug.Log("[OwnTrial] PASS saw every backpack");
            Application.Quit();
        }

        // For trials: pictures on everything for the head and face, and on trousers.
        private System.Collections.IEnumerator HeadsInTrial()
        {
            string from = Environment.GetEnvironmentVariable("RETUBED_LAB_ART"), folder = Footlong.PortCompat.RecompPaths.PersistentDataPath;
            for (float end = Time.time + 40; !viewsByPlayer.Values.Any(v => v.Tailored) && Time.time < end;) yield return new WaitForSeconds(.5f);
            var view = viewsByPlayer.Values.First();
            for (float end = Time.time + 40; Clothes.For(viewsByPlayer.Keys.First())?.Face == null && Time.time < end;) yield return new WaitForSeconds(.5f);
            var look = Clothes.For(viewsByPlayer.Keys.First());
            if ((bool)look.Shirt != System.IO.File.Exists(System.IO.Path.Combine(from, "top-front.png")) || !look.Legs || !look.Helmet || !look.Face) throw new InvalidOperationException("Not every piece arrived.");
            Debug.Log($"[OwnTrial] PASS host got trousers, helmet and face, {look.Data.Length / 1024} KB");
            var log = new System.Text.StringBuilder();
            ItemDef[] All(ItemWearableDef.Slot slot) => ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d.HasProperty<ItemWearableDef>() && d.GetProperty<ItemWearableDef>().slot == slot).OrderBy(d => d.name).ToArray();
            uint Id(string name) => view.TrialItem(ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d.name == name), out uint id) ? id : 0;
            void Body(string name, float side)
            {
                var chest = view.Chest;
                var forward = Vector3.ProjectOnPlane(chest.forward, Vector3.up).normalized;
                var middle = new GameObject("Trial middle").transform;
                middle.position = chest.position + Vector3.down * .2f;
                StashPanel.Capture(middle.position + forward * side * 1.05f + Vector3.up * .1f, middle, name, 0, 2, 100);
                Destroy(middle.gameObject);
            }
            GearPrint.TrialWanted = true;
            foreach (int number in new[] { 0, 1 })
                foreach (var thing in All(number == 0 ? ItemWearableDef.Slot.Head : ItemWearableDef.Slot.Face))
                {
                    if (!view.TrialItem(thing, out uint id)) continue;
                    view.TrialWear.Clear();
                    view.TrialWear[number] = id;
                    GearPrint.TrialSeen = null;
                    view.TrialAgain(number);
                    yield return new WaitForSeconds(.35f);
                    var head = view.TrialHead;
                    var forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
                    StashPanel.Capture(head.position + forward * .66f + Vector3.Cross(Vector3.up, forward) * .06f, head, $"head-{number}-{thing.name}.png");
                    if (GearPrint.TrialSeen is { } seen) log.AppendLine("SHAPE\t" + number + "\t" + thing.name + "\t" + GearPrint.TrialLow.x + "\t" + GearPrint.TrialLow.y + "\t" + seen.Span.x + "\t" + seen.Span.y + "\t" + string.Join(",", seen.Out.Select(z => float.IsInfinity(z) ? "x" : z.ToString("F3"))));
                }
            uint firstRig = view.TrialItem(All(ItemWearableDef.Slot.Chest).First(d => d.name.Contains("Rig")), out uint rig) ? rig : 0;
            foreach (string side in new[] { "front", "back" })
            {
                view.TrialPack = view.TrialRig = 0;
                view.TrialWear.Clear();
                view.TrialWear[0] = Id("SosigHeadwear_LightHelmet");
                view.TrialWear[1] = Id(Environment.GetEnvironmentVariable("RETUBED_LAB_FACE") ?? "SosigHeadwear_MediumEyepro");
                yield return new WaitForSeconds(1);
                Body("body-" + side + ".png", side == "front" ? 1 : -1);
                view.TrialRig = firstRig;
                view.TrialPack = Id("SosigBackpack_FoodBag");
                yield return new WaitForSeconds(1);
                Body("gear-" + side + ".png", side == "front" ? 1 : -1);
                if (side == "back") break;
                // There is a wall behind the guest.
                Tell("turn");
                yield return new WaitForSeconds(4);
            }
            log.AppendLine("RIGS\t" + string.Join(",", All(ItemWearableDef.Slot.Chest).Select(d => d.name)));
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "heads.txt"), log.ToString());
            Debug.Log("[OwnTrial] PASS saw everything for the head");
            Application.Quit();
        }

        private System.Collections.IEnumerator TurnInTrial()
        {
            yield return Await("host", "turn", 200);
            player.Teleport(player.transform.position, -Vector3.ProjectOnPlane(player.Head.forward, Vector3.up).normalized);
        }

        private bool stashTried;
        private System.Collections.IEnumerator StashInTrial(string outfit)
        {
            void Need(bool good, string what) { if (!good) throw new InvalidOperationException("Outfit stash: " + what); }
            var stash = clothesStation.Stash;
            Need(stash != null, "there is none");
            Clothes.TrialMany(outfit, 30);
            yield return SlotsInTrial(outfit, clothesStation.Panel.forward);
            stash = clothesStation.Stash;
            stash.TrialOpen = true;
            System.Collections.IEnumerator Filled() { for (float end = Time.time + 12; !stash.Ready && Time.time < end;) yield return null; Need(stash.Ready, "it does not fill"); yield return new WaitForSeconds(.7f); }
            yield return Filled();
            var front = clothesStation.Panel.forward;
            var middle = stash.Grid.transform;
            StashPanel.Capture(middle.position - front * 1.3f + Vector3.up * .1f, middle, "outfit-stash.png");
            StashPanel.Capture(middle.position - front * 3.8f - clothesStation.Panel.right * 1.2f + Vector3.up * .2f, middle, "outfit-stash-far.png");
            var before = stash.Shown;
            Need(stash.Pages > 1 && before.Contains(outfit), $"pages={stash.Pages}");
            stash.Turn(1);
            yield return Filled();
            Need(!stash.Shown.Intersect(before).Any(), "the second page shows the same outfits");
            stash.Turn(-1);
            yield return Filled();
            Storable last = null, oldest = null;
            for (int i = 0; i < OutfitStash.MostOut + 2; i++)
            {
                last = stash.Grid.GetStored().First(s => s.GetComponent<OutfitShirt>().Id == outfit);
                stash.Grid.Remove(last);
                stash.Grid.onPlayerStoreOrRemove();
                last.transform.SetParent(null, true);
                last.transform.position = middle.position - front * (.75f + i % 4 * .3f) + clothesStation.Panel.right * (i / 4 * .35f - .5f);
                if (i == 0) oldest = last;
                yield return Filled();
                Need(OutfitStash.Out <= OutfitStash.MostOut, OutfitStash.Out + " are out");
            }
            Need(OutfitStash.Out == OutfitStash.MostOut && !oldest && last && stash.Shown.Contains(outfit), $"out={OutfitStash.Out} oldest={(bool)oldest}");
            StashPanel.Capture(middle.position - front * 3.2f + Vector3.up * .5f, middle, "outfit-stash-out.png");
            var slot = player.GetSlotForWearable(GuideShirt.OwnItem);
            if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
            yield return null;
            slot.Store(last, easeIn: false, ignoreTransform: true);
            yield return new WaitForSeconds(3);
            Need(Clothes.Wearing == outfit && OutfitStash.Out == OutfitStash.MostOut - 1, $"wearing={Clothes.Wearing} out={OutfitStash.Out}");
            Debug.Log($"[OwnTrial] PASS host took outfits out of the stash, twelve at the most, and put one on. pages={stash.Pages}");
            stashTried = true;
        }

        private static bool trialGrips;
        private static void TrialGrips(ref bool __result) => __result |= trialGrips;

        // The slots left of the mirror: pieces of two outfits together.
        private System.Collections.IEnumerator SlotsInTrial(string outfit, Vector3 front)
        {
            void Need(bool good, string what) { if (!good) throw new InvalidOperationException("Outfit slots: " + what); }
            Need(clothesStation.Slots != null, "there are none");
            var middle = clothesStation.Slots.Middle;
            void Photo(string name, float away = 1.2f, float side = 0)
            {
                var at = new GameObject("Look").transform;
                at.position = middle;
                StashPanel.Capture(middle - front * away + clothesStation.Panel.right * side, at, name);
                Destroy(at.gameObject);
            }
            Storable Shirt(string id) => OutfitStash.PutOut(id, middle - front * .5f, Quaternion.identity).GetComponent<Storable>();
            Photo("slots-empty.png");
            // The trial's copies have a shirt and nothing else.
            string plain = Clothes.Saved.First(id => id != outfit && !Clothes.HasPiece(id, 4));
            Clothes.Wear(plain);
            var only = Shirt(plain);
            var full = Shirt(outfit);
            yield return new WaitForSeconds(3);
            Need(Clothes.OwnId == plain && Clothes.Own.Legs == null, "the plain outfit has pants");
            WearableMenuSlot Slot(int i) => clothesStation.Slots.Slot(i);
            Storable In(int i) => clothesStation.Slots.Trial(i);
            Need(!Slot(4).IsCompatible(only) && Slot(2).IsCompatible(only) && Slot(3).IsCompatible(only) && Slot(0).IsCompatible(full), "a slot takes the wrong thing");
            // The way a player does it, with a hand.
            AvatarSource.PrepareDesktopHands(player);
            var hand = player.RightInteractionHand;
            var cursor = (Transform)HarmonyLib.AccessTools.Field(typeof(InteractionHand), "volumetricCursorPos").GetValue(hand);
            var rest = cursor.localPosition;
            var grip = new HarmonyLib.Harmony("lionmanofgod.coop.trialgrip");
            grip.Patch(HarmonyLib.AccessTools.PropertyGetter(typeof(InteractionHand), nameof(InteractionHand.GripInput)), postfix: new HarmonyLib.HarmonyMethod(typeof(PresencePlugin), nameof(TrialGrips)));
            System.Collections.IEnumerator Hand(Vector3 at, float seconds) { for (float end = Time.time + seconds; Time.time < end;) { cursor.position = at; yield return null; } }
            void Grab(Storable what)
            {
                trialGrips = true;
                var item = what.GetComponent<Interactable>();
                item.disableHandlingAudio.Set(20);
                hand.ForceGrab(item);
            }
            // Without a headset the hand has no body to put back.
            void Drop() { try { hand.ForceDrop(); } catch (NullReferenceException) { } }
            var pants = Slot(4);
            Grab(full);
            yield return Hand(pants.transform.position, 1);
            Need(!In(4), "it went in before the hand let go");
            Photo("slots-hand.png");
            trialGrips = false;
            Drop();
            yield return Hand(pants.transform.position, .5f);
            Need(In(4) == full, "a hand cannot put it in");
            trialGrips = true;
            pants.vuiElement.Click(hand);
            yield return Hand(pants.transform.position, .5f);
            yield return Hand(middle - front, 1);
            Need(!In(4) && !full.IsInStorage && full.gameObject.activeInHierarchy, "a hand cannot take it out");
            Debug.Log($"[OwnTrial] PASS a hand put an outfit in a slot at the mirror and took it out. holding={hand.IsHoldingSomething}");
            yield return Hand(pants.transform.position, 1);
            trialGrips = false;
            Drop();
            yield return Hand(pants.transform.position, .5f);
            Need(In(4) == full, "a hand cannot put it in again");
            cursor.localPosition = rest;
            grip.UnpatchSelf();
            Slot(0).Insert(Shirt(outfit));
            Slot(3).Insert(Shirt(outfit));
            // The helmet and the face are the player's own slots.
            foreach (var (thing, slot) in new[] { ("SosigHeadwear_LightHelmet", clothesStation.Slots.Head), ("SosigHeadwear_MediumEyepro", clothesStation.Slots.Face) })
            {
                var item = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d.name == thing);
                var worn = player.GetSlotForWearable(item);
                if (worn.Occupied) Destroy(worn.RemoveFromSlot(null).gameObject);
                var gear = Instantiate(item.Prefab.GetHandle().Object, middle - front * .5f, Quaternion.identity).GetComponent<Storable>();
                Need(slot.IsCompatible(gear) && !slot.IsCompatible(full), thing + " does not fit");
                slot.Insert(gear);
                Need(worn.Occupied && worn.Worn.storable == gear, thing + " is not worn");
            }
            yield return new WaitForSeconds(5);
            string mixed = Clothes.OwnId;
            Need(Clothes.MixOf(4) == outfit && mixed != plain && mixed != outfit && Clothes.Own.Shirt && Clothes.Own.Legs && Clothes.Own.Helmet && !Clothes.Own.Face && !Clothes.Own.Mask, $"mixed={mixed}");
            Debug.Log("[Clothes] Mixed outfit " + OutfitList.Code(mixed));
            Photo("slots.png");
            Photo("slots-far.png", 2.6f, .2f);
            int outBefore = OutfitStash.Out;
            pants.Insert(Shirt(outfit));
            yield return null;
            yield return null;
            Need(full && !full.IsInStorage && full.gameObject.activeInHierarchy && OutfitStash.IsOut(full.GetComponent<Interactable>()), "the old one did not come out");
            clothesStation.Dispose();
            clothesStation = null;
            yield return new WaitForSeconds(4);
            Need(clothesStation?.Slots != null && Clothes.OwnId == mixed && In(0) && !In(1) && !In(2) && In(3) && In(4) && !In(5), "the slots are not filled again");
            Photo("slots-again.png");
            // Only the helmet, the back of the shirt with the pack, and the front of the pants.
            Clothes.Wear(null);
            yield return new WaitForSeconds(4);
            Need(Clothes.TrialFilled() == "01101001", "the pieces are mixed up: " + Clothes.TrialFilled());
            foreach (int i in new[] { 0, 3, 4 }) Need(Slot(i).Remove(), "nothing comes out of slot " + i);
            Clothes.Wear(null);
            yield return new WaitForSeconds(4);
            Need(Clothes.OwnId == null && Enumerable.Range(0, 6).All(i => Clothes.MixOf(i) == null), "the slots are not empty again");
            Debug.Log($"[OwnTrial] PASS host mixed two outfits with the slots at the mirror. out={OutfitStash.Out}/{outBefore}");
        }

        // The template's color where it is see-through would be black, so this fills all of it.
        private static void Paint(string name, Color low, Color high)
        {
            var art = new Texture2D(1024, 912, TextureFormat.RGBA32, false);
            var colors = new Color[1024 * 912];
            for (int y = 0; y < 912; y++)
                for (int x = 0; x < 1024; x++)
                    colors[y * 1024 + x] = (x / 64 + y / 64) % 2 == 0 ? Color.Lerp(low, high, y / 912f) : x < 512 ? Color.white : Color.red;
            art.SetPixels(colors);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(Clothes.Folder, name + ".png"), art.EncodeToPNG());
            Destroy(art);
        }

        private readonly System.Collections.Generic.HashSet<string> handsSeen = new System.Collections.Generic.HashSet<string>();
        private float handsSince;
        private string handsNow = "";
        private void HandsInTrial()
        {
            if (guide.Punch is >= 0 and < 1.3f || guide.Pulled is > 0 and < 1)
            {
                string moment = guide.Punch >= 0 ? $"punch-{(guide.Punch < .9f ? (int)(guide.Punch / .15f) : (int)(guide.Punch / .04f)):D2}" : $"pull-{guide.State.Shirt}-{(int)(guide.Pulled * 8)}";
                if (!handsSeen.Add(moment)) return;
                var middle = guide.Middle;
                StashPanel.Capture(middle.position + Vector3.ProjectOnPlane(middle.forward, Vector3.up).normalized * 2.1f + Vector3.up * .3f, middle, "act-" + moment + ".png");
                return;
            }
            string now = guide.State.Down && !guide.Speaking ? "Down" : guide.Speaking ? ((GuideLine)guide.State.Line).ToString() : "Rest";
            if (now != handsNow) { handsNow = now; handsSince = Time.unscaledTime; }
            if (Time.unscaledTime - handsSince < .6f || !handsSeen.Add(now)) return;
            var chest = guide.Middle;
            StashPanel.Capture(chest.position + Vector3.ProjectOnPlane(chest.forward, Vector3.up).normalized * 1.5f + Vector3.up * (guide.State.Down ? 1.2f : .25f), chest, "hands-" + now + ".png", 0, 2);
            Debug.Log($"[Guide] Hands={guide.HandsShown} while {now}.");
            if (guide.HandsShown != 2) throw new InvalidOperationException("The guide has no hands.");
        }

        // Looks down at this player's own body, and at it from outside.
        private void OwnBodyInTrial(string name)
        {
            if (OwnFigure.View == null || !OwnFigure.View.Alive) throw new InvalidOperationException("This player does not see their own body.");
            var eye = player.Head.position;
            var turn = Quaternion.Euler(0, player.Torso.eulerAngles.y, 0);
            var focus = new GameObject("Trial focus").transform;
            foreach (int down in new[] { 25, 50, 75 })
            {
                focus.position = eye + turn * Quaternion.Euler(down, 0, 0) * Vector3.forward;
                StashPanel.Capture(eye, focus, $"own-{name}-{down}.png", 0, 1, 90);
            }
            Debug.Log($"[Body] eye={eye:F3} {OwnFigure.View.TrialSkins()}");
            focus.position = eye + Vector3.down * .7f;
            StashPanel.Capture(focus.position + turn * new Vector3(1.3f, .3f, 1.5f), focus, $"own-{name}-outside.png");
            Destroy(focus.gameObject);
        }

        private int guideFled;
        private long flightShot;
        private float flightHigh, flightLow;
        private Vector3 guideStood;
        private readonly System.Collections.Generic.List<string> flightParts = new System.Collections.Generic.List<string>();
        private void FlightInTrial(long now)
        {
            if (!Guide.Actor) return;
            if (guide.State.Flight == GuideFlight.None)
            {
                // Each game may see the start of it before its own step.
                if (flightParts.Count > 0 || guide.State.Down) return;
                guideStood = Guide.Actor.body.links[0].transform.position;
                flightHigh = flightLow = guideStood.y;
                return;
            }
            string part = guide.State.Flight.ToString();
            var at = Guide.Actor.body.links[1].transform;
            if (!flightParts.Contains(part)) { flightParts.Add(part); flightShot = 0; Debug.Log($"[Guide] {ownTrial} sees {part} at {at.position:F1}"); }
            flightHigh = Mathf.Max(flightHigh, Guide.Actor.body.links[0].transform.position.y);
            flightLow = Mathf.Min(flightLow, Guide.Actor.body.links[0].transform.position.y);
            if (ownTrial != "host" || now < flightShot || flightParts.Count > 4) return;
            flightShot = now + (part == "Jump" ? 350 : 900);
            StashPanel.Capture(at.position + (part == "Hidden" ? new Vector3(1.8f, 1.6f, -1.8f) : new Vector3(2.2f, 1.6f, -3.2f)), at, $"flee-{part}-{guide.FlightTime * 10:00}.png");
        }

        private void PressInTrial(string label)
        {
            var button = guide.Box.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TMP_Text>().text == label);
            button.onClick.Invoke();
        }

        private void UpdateGuideTrial(long now)
        {
            Guide.LessonSeconds = 60;
            if (guideAt == 0) { guideAt = now + 4000; guideLimit = now + 150000; }
            if (now > guideLimit) throw new TimeoutException($"Guide trial stalled {ownTrial} step={guideStep} guide={guide != null} words='{guide?.Words}' line={guide?.State.Line} down={guide?.State.Down} progress={guide?.State.Progress} following={HubActors.Following}");
            if (guide != null)
            {
                if (guide.Speaking && !guideHeard.Contains(guide.Words)) guideHeard += guide.Words + "|";
                if (guide.Speaking && !guideHeard.Contains($"<{(GuideLine)guide.State.Line}>")) guideHeard += $"<{(GuideLine)guide.State.Line}>";
                FlightInTrial(now);
                if (guide.Recording != null && !guidePlayed.Contains(guide.Recording)) { guidePlayed += guide.Recording + "|"; Debug.Log("[Guide] Plays " + guide.Recording); }
                guideLean = Mathf.Max(guideLean, guide.Leaning);
                if (ownTrial == "host" && Guide.Actor && now > guideAt) HandsInTrial();
            }
            if (now < guideAt || guide == null || !Guide.Actor) return;
            bool host = ownTrial == "host";
            var body = Guide.Actor.body;
            var chest = body.links[2].transform;
            if (Environment.GetEnvironmentVariable("RETUBED_LAB_PACKS") == "1")
            {
                if (!packsSeen) { packsSeen = true; if (host) StartCoroutine(Environment.GetEnvironmentVariable("RETUBED_LAB_ART") == null ? PacksInTrial() : HeadsInTrial()); else if (Environment.GetEnvironmentVariable("RETUBED_LAB_ART") is { } art) { foreach (string file in System.IO.Directory.GetFiles(art, "*.png")) System.IO.File.Copy(file, System.IO.Path.Combine(Clothes.Folder, System.IO.Path.GetFileName(file)), true); StartCoroutine(TurnInTrial()); }
                    else { Paint("back", new Color(.6f, 0, .5f), Color.green); Paint("front", Color.blue, Color.yellow); } }
                guideLimit = now + 120000;
                if (!host && session.Tracks.Count == 0) Application.Quit();
                return;
            }
            void Step(string what)
            {
                Debug.Log($"[OwnTrial] PASS {ownTrial} {what}");
                guideStep++;
                guideAt = now + 1500;
                guideLimit = now + 120000;
            }
            bool Heard(string text) => guideHeard.Contains(text);
            bool Said(GuideLine line) => guideHeard.Contains($"<{line}>");
            switch (guideStep)
            {
                case 0:
                    if (!GuideShirt.Item || body.wearing.Count != 1 || body.wearing[0].Def.Item != GuideShirt.Item) throw new InvalidOperationException("The guide has no shirt.");
                    var out_ = Vector3.ProjectOnPlane(station.Panel.forward, Vector3.up).normalized;
                    var foot = body.links[0].transform.position - out_ * 1.7f + Vector3.Cross(Vector3.up, out_) * (host ? .5f : -.4f);
                    if (Physics.Raycast(foot + Vector3.up, Vector3.down, out var floor, 5, player.CharacterController.Motor.StableGroundLayers)) foot = floor.point;
                    player.Teleport(foot, out_);
                    Debug.Log($"[Guide] at={chest.position} player={foot} facing={chest.forward} screen={station.Panel.position}");
                    Step("sees the guide in his shirt");
                    break;
                case 1:
                    if (host)
                    {
                        if (OwnFigure.View == null) return;
                        StashPanel.Capture(chest.position + chest.forward * 1.15f + Vector3.up * .1f, chest, "guide-front.png");
                        StashPanel.Capture(chest.position - chest.forward * 1.15f + Vector3.up * .1f, chest, "guide-back.png");
                        StashPanel.Capture(chest.position + chest.forward * 3.2f + chest.right * 1.4f + Vector3.up * .5f, chest, "guide-place.png");
                        var legs = body.links[1].transform;
                        StashPanel.Capture(legs.position + legs.forward * 1.3f, legs, "guide-legs.png");
                        guide.TouchTrial();
                        OwnBodyInTrial("stand");
                        Step("took pictures of the guide and of their own body");
                        break;
                    }
                    guideWaving = true;
                    if (!guide.Talking) return;
                    guideWaving = false;
                    int choices = guide.Box.GetComponentsInChildren<Button>().Length;
                    if (choices != (Guide.Options.Length - (Guide.Shop == null ? 1 : 0))) throw new InvalidOperationException($"Saw {choices} choices.");
                    Step("waved and got the choices");
                    break;
                case 2:
                    if (!host)
                    {
                        var box = guide.Box.transform;
                        StashPanel.Capture(box.position + box.forward * .8f, box, "guide-choices.png");
                        PressInTrial("God");
                    }
                    Step("asked");
                    break;
                case 3:
                    if (!Said(GuideLine.God)) return;
                    if (guideLean < 5 || !guidePlayed.Contains("guide/god")) return;
                    if (Guide.Shop != null && !host && guideShop == 0)
                    {
                        // Nothing opens for real here.
                        Guide.OpenPage = page => guidePage = page;
                        PressInTrial("Where did you get that shirt?");
                        guideShop = 1;
                        guideAt = now + 700;
                        return;
                    }
                    if (Guide.Shop != null && !Heard(Guide.ShopAnswer)) return;
                    if (!host && guideShop == 1)
                    {
                        var shop = guide.Box.transform;
                        StashPanel.Capture(shop.position + shop.forward * .8f, shop, "guide-shop.png");
                        if (guidePage != null) throw new InvalidOperationException("The page opened by itself.");
                        PressInTrial(Guide.OpenShop);
                        guideShop = 2;
                        guideAt = now + 700;
                        return;
                    }
                    if (!host && guideShop == 2)
                    {
                        if (guidePage != Guide.Shop) throw new InvalidOperationException("Opened " + guidePage);
                        PressInTrial(Guide.ShopOpened);
                        PressInTrial(Guide.Back);
                        guideAt = now + 300;
                        guideShop = 3;
                        return;
                    }
                    if (!host) PressInTrial("Nice shirt");
                    Step($"heard about God, with his head moving {guideLean:F0} degrees");
                    guideAt += 2000;
                    break;
                case 4:
                    if (guideOffer == 0)
                    {
                        // Nobody takes it the first time.
                        Guide.OfferSeconds = 2;
                        if (guide.State.Shirt != Guide.ShirtOffered || guide.Pulled < 1 || guide.ShirtShown || !Said(GuideLine.Shirt)) return;
                        if (!host && guide.Gifts.Count() != 1 || host && guide.Gifts.Any()) throw new InvalidOperationException("The wrong player gets the shirt.");
                        guideOffer = 1;
                        return;
                    }
                    if (guideOffer == 1)
                    {
                        if (guide.Pulled > 0) return;
                        if (guide.Gifts.Any() || !guide.ShirtShown || guide.State.Shirt != Guide.ShirtOn) throw new InvalidOperationException("He did not put his shirt back on.");
                        Guide.OfferSeconds = 15;
                        if (!host) PressInTrial("Nice shirt");
                        Debug.Log($"[OwnTrial] PASS {ownTrial} saw him put his shirt back on");
                        guideOffer = 2;
                        return;
                    }
                    if (host && guideOffer == 2)
                    {
                        if (guide.State.Shirt != Guide.ShirtGone) return;
                        guideOffer = 3;
                        guideAt = now + 700;
                        return;
                    }
                    if (guideOffer == 2 && (guide.State.Shirt != Guide.ShirtOffered || !guide.Gifts.Any())) return;
                    if (!host && guideOffer == 3)
                    {
                        if (guide.State.Shirt != Guide.ShirtGone) return;
                        PressInTrial("Nice shirt");
                        guideOffer = 4;
                    }
                    if (guideOffer >= 3)
                    {
                        if (!Said(GuideLine.Huh)) return;
                        if (guide.ShirtShown || guide.Gifts.Any() || !guidePlayed.Contains("guide/shirt")) throw new InvalidOperationException("He still has a shirt.");
                        if (body.wearing.Count != 1) throw new InvalidOperationException("His trousers are gone.");
                        Step("saw him without his shirt, and heard him wonder");
                        guideAt += 2500;
                        break;
                    }
                    if (!host)
                    {
                        var gift = guide.Gifts.Single();
                        StashPanel.Capture(gift.transform.position + (player.Head.position - gift.transform.position).normalized * .7f + Vector3.up * .3f, gift.transform, "guide-gift.png");
                        var slot = player.GetSlotForWearable(GuideShirt.Item);
                        if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
                        slot.Store(gift.GetComponent<Storable>(), easeIn: false, ignoreTransform: true);
                        var rig = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d.HasProperty<ItemWearableDef>() && d.GetProperty<ItemWearableDef>().slot == ItemWearableDef.Slot.Chest && d.GetProperty<ItemWearableDef>().sosigWornPrefab != null);
                        var chestSlot = player.wearableSlots.chest;
                        if (chestSlot.Occupied) Destroy(chestSlot.RemoveFromSlot(null).gameObject);
                        var pack = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d.HasProperty<ItemWearableDef>() && d.GetProperty<ItemWearableDef>().slot == ItemWearableDef.Slot.Backpack);
                        Debug.Log($"[Guide] rig={rig.name} pack={pack.name}");
                        var packSlot = player.wearableSlots.backpack;
                        if (packSlot.Occupied) Destroy(packSlot.RemoveFromSlot(null).gameObject);
                        packSlot.Store(Items.SpawnItem(pack, player.Head.position, Quaternion.identity).GetComponent<Storable>(), easeIn: false, ignoreTransform: true);
                        chestSlot.Store(Items.SpawnItem(rig, player.Head.position, Quaternion.identity).GetComponent<Storable>(), easeIn: false, ignoreTransform: true);
                        player.SaveCosmetics();
                        player.LoadCosmetics();
                        if (!slot.Worn || slot.Worn.Def.Item != GuideShirt.Item) throw new InvalidOperationException("The shirt did not come back from the save.");
                    }
                    Debug.Log("[OwnTrial] PASS guest wears the shirt, also after loading the save");
                    guideOffer = 3;
                    guideAt = now + 1000;
                    break;
                case 5:
                    if (host)
                    {
                        var view = viewsByPlayer.Values.First();
                        if (view.GearPrinted < 2 || view.OutfitName != "Outfit_Guide") return;
                        Portrait("friend", view);
                        Step("sees the guest in the shirt, with its pictures on rig and pack");
                        break;
                    }
                    else PressInTrial("How do I revive my friends?");
                    Step("went on to the lesson");
                    break;
                case 6:
                    if (!guide.State.Down || guide.StarsShown != Stars.Most || !Said(GuideLine.ShowYou)) return;
                    if (body.links[3].transform.position.y - body.links[0].transform.position.y > .6f) return;
                    Step("saw him go down under six stars");
                    guideAt += 1500;
                    break;
                case 7:
                    if (!Said(GuideLine.BeatMe)) return;
                    if (host)
                    {
                        StashPanel.Capture(chest.position + Vector3.up * 1.1f - Vector3.ProjectOnPlane(station.Panel.forward, Vector3.up).normalized * 1.9f, chest, "guide-down.png");
                        ShootInTrial(body.links[2], chest.position - player.Head.position);
                    }
                    Step("was told to beat him up");
                    break;
                case 8:
                    if (!Said(GuideLine.DontShoot)) return;
                    // A guest's blade, as the host hears about it.
                    if (host)
                        foreach (var kind in new[] { StrikeKind.CutStart, StrikeKind.Cut, StrikeKind.CutEnd })
                            StrikeHost.Apply(Guide.Actor, new Strike { Link = 1, Kind = kind, X = body.links[1].transform.position.x, Y = body.links[1].transform.position.y + .15f, Z = body.links[1].transform.position.z, Ny = 1, Vx = 1, Amount = .5f }, targets.Values.First(), items);
                    Step("heard him when he was shot");
                    guideAt += 1000;
                    break;
                case 9:
                    if (!Said(GuideLine.DontCut)) return;
                    Step("heard him when he was cut");
                    guideAt += host ? 0 : 1500;
                    break;
                case 10:
                    if (guide.State.Down)
                    {
                        if (guide.StarsShown < guideStars) { guideStars = guide.StarsShown; Debug.Log($"[Guide] {ownTrial} sees {guideStars} stars"); }
                        if (host) return;
                        body.links[2].BluntHit(new BluntHitSummary
                        {
                            source = player.GetDamageSource(), rigidbody = player.GetComponentInChildren<Rigidbody>(true), collider = player.GetComponentInChildren<Collider>(true), hitCollider = body.links[2].collider,
                            position = chest.position, normal = Vector3.up, relativeVelocity = Vector3.down * 5, strength = 12, soundClass = MeleeWeapon.BluntSoundClass.Punch
                        });
                        guideAt = now + 700;
                        return;
                    }
                    if (!Said(GuideLine.Awake) || guideStars > 3) return;
                    if (body.links[3].transform.position.y - body.links[0].transform.position.y < .9f) return;
                    if (guide.StarsShown != 0 || body.Dead) throw new InvalidOperationException("He did not recover.");
                    Step($"saw him get up again, after {guideStars} stars");
                    break;
                case 11:
                    if (guideFled == 0)
                    {
                        if (host && (guide.Speaking || guide.State.Flight != GuideFlight.None)) return;
                        Guide.HideSeconds = 6;
                        guideHeard = "";
                        guideFled = 1;
                        if (host) foreach (int part in new[] { 2, 3, 1 }) ShootInTrial(body.links[part], body.links[part].transform.position - player.Head.position);
                        guideAt = now + 500;
                        return;
                    }
                    if (guide.State.Flight != GuideFlight.None || flightParts.Count < 4) return;
                    Debug.Log($"[Guide] Flight {string.Join(" ", flightParts)} top={guide.TopSpeed:F1} m/s high={flightHigh:F1} low={flightLow:F1}");
                    if (Said(GuideLine.DontShoot) || !Said(GuideLine.Ow) || !Said(GuideLine.Scream) || flightHigh < .9f || flightLow > -3 || guide.TopSpeed < 5) throw new InvalidOperationException("He did not flee as he should.");
                    if (Vector3.Distance(body.links[0].transform.position, guideStood) > 3) throw new InvalidOperationException("He is not back.");
                    Debug.Log($"[Guide] Mustard={body.Mustard:F0}");
                    float marks = guide.Marks;
                    Debug.Log($"[Guide] Wounds={Guide.Wounds} marks={marks:F0} bleeding={(float)HarmonyLib.AccessTools.Field(typeof(Footlong.AI.SosigBody), "bleedRate").GetValue(body):F1}");
                    StashPanel.Capture(chest.position + chest.forward * 1.15f + Vector3.up * .1f, chest, "guide-hurt-front.png");
                    StashPanel.Capture(chest.position - chest.forward * 1.15f + Vector3.up * .1f, chest, "guide-hurt-back.png");
                    if (Guide.Wounds < 4 || marks <= 0) throw new InvalidOperationException("His wounds do not show.");
                    if (body.links.Any(l => l.IsExploded || l.IsJointSevered)) throw new InvalidOperationException("He came apart.");
                    if (body.Mustard < 99999 || body.Dead) throw new InvalidOperationException("He was hurt.");
                    Step("saw him run, jump over the railing, hide and come back");
                    break;
                case 12:
                    if (!host)
                    {
                        if (guideShown == 0) { Paint("front", Color.blue, Color.yellow); Paint("back", new Color(.6f, 0, .5f), Color.green); foreach (string more in new[] { "bottom-front", "bottom-back", "helmet", "face" }) Paint(more, Color.yellow, Color.cyan); guideShown = 1; }
                        if (Clothes.Own == null) return;
                        guideAt += 14000;
                        StartCoroutine(ClothesInTrial());
                        Step("wears clothes from the folder");
                        guideAt = now + 14000;
                        break;
                    }
                    var other = viewsByPlayer.First();
                    if (!other.Value.Tailored) return;
                    if (guideShown == 0) { guideShown = 1; guideAt = now + 500; return; }
                    Portrait("custom", other.Value);
                    if (Clothes.For(other.Key) is not { } got || !got.Shirt || !got.Legs || !got.Helmet || !got.Face) throw new InvalidOperationException("Not every piece of the outfit arrived.");
                    Clothes.Toggle(other.Key);
                    guideShown = 0;
                    Step("sees the guest's own clothes");
                    break;
                case 13:
                    if (host)
                    {
                        var plain = viewsByPlayer.First();
                        if (guideShown == 0)
                        {
                            if (plain.Value.Tailored || plain.Value.OutfitName != "Outfit_Guide") throw new InvalidOperationException("The guest's pictures are hidden, but the guide's shirt does not show: " + plain.Value.OutfitName);
                            Debug.Log("[OwnTrial] PASS host sees the guide's shirt on the guest without approving it");
                            Portrait("default", plain.Value);
                            Config.SaveOnConfigSet = false;
                            customClothes.Value = false;
                            Clothes.Toggle(plain.Key);
                            guideShown = 1;
                            guideAt = now + 1000;
                            return;
                        }
                        string outfit = Clothes.IdOf(plain.Key);
                        switch (guideShown)
                        {
                            case 1:
                                if (!plain.Value.Tailored) throw new InvalidOperationException("An approved outfit does not stay with auto approve off.");
                                Clothes.ForgetApproved();
                                break;
                            case 2:
                                if (plain.Value.Tailored || !Clothes.IsHidden(plain.Key)) throw new InvalidOperationException("A new outfit shows with auto approve off.");
                                Debug.Log("[OwnTrial] PASS host keeps approved outfits and hides new ones with auto approve off");
                                clothesStation.TrialPress(ClothesStation.ShowOutfits);
                                break;
                            case 3:
                                StashPanel.Capture(clothesStation.Panel.position - clothesStation.Panel.forward * 1.5f, clothesStation.Panel, "outfits-new.png");
                                clothesStation.TrialPress(ClothesStation.FirstRow);
                                break;
                            case 4:
                                if (!plain.Value.Tailored) throw new InvalidOperationException("Approve does nothing.");
                                clothesStation.TrialPress(ClothesStation.FirstRow + 1);
                                break;
                            case 5:
                                if (!Clothes.IsSaved(outfit)) throw new InvalidOperationException("Get does nothing.");
                                StashPanel.Capture(clothesStation.Panel.position - clothesStation.Panel.forward * 1.5f, clothesStation.Panel, "outfits-got.png");
                                StartCoroutine(StashInTrial(outfit));
                                break;
                            case 6:
                                if (!stashTried) { guideAt = now + 500; return; }
                                break;
                            case 7:
                                if (Clothes.OwnId != outfit || Clothes.Own == null) throw new InvalidOperationException("The host does not wear the guest's outfit.");
                                StashPanel.Capture(clothesStation.Panel.position - clothesStation.Panel.forward * 1.5f, clothesStation.Panel, "outfits-worn.png");
                                Debug.Log($"[OwnTrial] PASS host got and wears the guest's outfit {OutfitList.Code(outfit)}");
                                break;
                        }
                        if (++guideShown < 8) { guideAt = now + 1000; return; }
                        var cloth = Clothes.TrialCloth();
                        Debug.Log($"[Clothes] cloth={cloth} here={Clothes.ClothColor}");
                        if (System.Math.Abs(cloth.r - Clothes.ClothColor.r) > 1 || System.Math.Abs(cloth.b - Clothes.ClothColor.b) > 1) throw new InvalidOperationException("The cloth has another color: " + cloth);
                    }
                    Step("can approve and hide outfits");
                    break;
                case 14:
                    // The guest leaves first.
                    if (host ? session.Tracks.Count != 0 : !clothesTried || Clothes.OwnId == null || !viewsByPlayer.Values.First().Tailored || Clothes.IdOf(viewsByPlayer.Keys.First()) != Clothes.OwnId) return;
                    if (!host && guideShown == 0) Debug.Log("[OwnTrial] PASS guest sees the host in the same outfit with the same ID");
                    if (!host && guideShown < 3)
                    {
                        if (guideShown == 1)
                        {
                            var mirror = FindObjectsByType<PlayerMirrorBody>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
                            Debug.Log($"[Clothes] mirrors dressed={MirrorClothes.Dressed} found={(bool)mirror} active={mirror && mirror.isActiveAndEnabled}");
                            if (mirror)
                            {
                                foreach (string thing in new[] { "SosigHeadwear_LightHelmet", "SosigHeadwear_MediumEyepro" })
                                {
                                    var item = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d.name == thing);
                                    var slot = player.GetSlotForWearable(item);
                                    if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
                                    slot.Store(Instantiate(item.Prefab.GetHandle().Object, player.Head.position + Vector3.up, Quaternion.identity).GetComponent<Storable>(), easeIn: false, ignoreTransform: true);
                                }
                                for (var part = mirror.transform; part; part = part.parent) part.gameObject.SetActive(true);
                                guideShown = 2;
                                guideAt = now + 2500;
                                return;
                            }
                        }
                        foreach (var mirror in FindObjectsByType<PlayerMirrorBody>(FindObjectsSortMode.None).Take(1))
                        {
                            var bone = mirror.skeleton.Bone2;
                            int layer = 1 << mirror.GetComponentInChildren<Renderer>().gameObject.layer;
                            StashPanel.Capture(bone.position + bone.forward * 1.6f, bone, "mirror-front.png", layer);
                            StashPanel.Capture(bone.position - bone.forward * 1.6f, bone, "mirror-back.png", layer);
                            Debug.Log($"[Clothes] mirrors dressed={MirrorClothes.Dressed}");
                        }
                        foreach (var slot in new[] { player.wearableSlots.backpack, player.wearableSlots.chest })
                            if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
                        Debug.Log($"[Clothes] Took the gear off. Forgotten clothes={MirrorClothes.Forgotten}");
                        guideShown = 3;
                        guideAt = now + 1500;
                        return;
                    }
                    Application.Quit();
                    guideStep++;
                    break;
            }
        }
    }
}

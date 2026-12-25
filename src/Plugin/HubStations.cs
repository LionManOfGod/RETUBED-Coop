using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    // The stations along the Facility landing: a stash and a vendo for each player, with the name above.
    // Places without a player stand there dark.
    internal sealed class HubStations
    {
        private sealed class Spot
        {
            internal GameObject Dark, Lit;
            internal ulong Owner;
            internal FriendStash Stash;
            internal FriendVendo Vendo;
            internal TextMeshProUGUI Name, Note;
        }

        private readonly HubLanding landing;
        private readonly Transform root = new GameObject("RETUBED Multiplayer stations").transform;
        private readonly Dictionary<Material, Material> dark = new Dictionary<Material, Material>();
        private readonly Spot[] spots = new Spot[HubLanding.Stations];
        private readonly List<(Mesh Mesh, Material[] Materials, Matrix4x4 At)> vendo, stash;
        private readonly GameObject template;
        private readonly Vendo machine;
        private readonly TextMeshProUGUI ownName;
        private readonly GameObject ownSign;
        private int own = -1;

        internal Vendo Machine => machine;
        internal FriendStash StashOf(ulong id) => spots.FirstOrDefault(s => s.Owner == id && s.Stash != null)?.Stash;
        internal FriendVendo VendoOf(ulong id) => spots.FirstOrDefault(s => s.Owner == id && s.Vendo != null)?.Vendo;

        internal HubStations(HubLanding landing)
        {
            this.landing = landing;
            HubStyle.Find();
            machine = landing.Vendo.GetComponent<Vendo>();
            vendo = Shape(landing.Vendo);
            stash = Shape(landing.Stash);
            var hidden = new GameObject("Stash template");
            hidden.SetActive(false);
            hidden.transform.SetParent(root, false);
            template = FriendStash.Template(landing.Stash.GetComponent<InVentO>(), hidden.transform);
            for (int i = 0; i < spots.Length; i++) spots[i] = new Spot();
            ownSign = Sign(0, out ownName, out _);
            Sit(0);
        }

        // What can be seen of a machine, without anything that works.
        private static List<(Mesh, Material[], Matrix4x4)> Shape(Transform machine)
        {
            var found = new List<(Mesh, Material[], Matrix4x4)>();
            foreach (var part in machine.GetComponentsInChildren<MeshRenderer>())
                if (part.enabled && part.bounds.size.magnitude > .12f && part.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh && !part.GetComponentInParent<Canvas>() &&
                    !part.GetComponent<TMP_Text>() && !part.GetComponentInParent<GridStorage>())
                    found.Add((filter.sharedMesh, part.sharedMaterials, machine.worldToLocalMatrix * part.transform.localToWorldMatrix));
            return found;
        }

        private Material Dark(Material source)
        {
            if (!source) return source;
            if (dark.TryGetValue(source, out var made)) return made;
            made = new Material(source);
            foreach (string name in new[] { "_BaseColor", "_Color", "_Tint" })
                if (made.HasProperty(name)) { var c = made.GetColor(name); made.SetColor(name, new Color(c.r * .3f, c.g * .3f, c.b * .3f, c.a)); }
            foreach (string name in new[] { "_EmissionColor", "_EmissiveColor", "_Emission" }) if (made.HasProperty(name) && made.shader.GetPropertyType(made.shader.FindPropertyIndex(name)) == UnityEngine.Rendering.ShaderPropertyType.Color) made.SetColor(name, Color.black);
            made.DisableKeyword("_EMISSION");
            return dark[source] = made;
        }

        private GameObject Copy(List<(Mesh Mesh, Material[] Materials, Matrix4x4 At)> shape, int station, bool stashSide, bool lit, Transform parent)
        {
            HubLanding.Place(station, stashSide, out var at, out var turn);
            var copy = new GameObject(stashSide ? "Stash" : "Vendo").transform;
            copy.SetParent(parent, false);
            copy.SetPositionAndRotation(at, turn);
            foreach (var (mesh, materials, place) in shape)
            {
                var part = new GameObject("Part", typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(copy, false);
                part.transform.localPosition = place.GetColumn(3);
                part.transform.localRotation = place.rotation;
                part.transform.localScale = place.lossyScale;
                part.GetComponent<MeshFilter>().sharedMesh = mesh;
                part.GetComponent<MeshRenderer>().sharedMaterials = lit ? materials : materials.Select(Dark).ToArray();
            }
            var solid = copy.gameObject.AddComponent<BoxCollider>();
            solid.center = new Vector3(0, 1.05f, 0);
            solid.size = stashSide ? new Vector3(2, 1.9f, .4f) : new Vector3(2, 1.9f, .6f);
            return copy.gameObject;
        }

        private GameObject Sign(int station, out TextMeshProUGUI name, out TextMeshProUGUI note)
        {
            var sign = HubStyle.Screen("Station name");
            sign.sizeDelta = new Vector2(1600, 190);
            sign.SetParent(root, false);
            name = HubStyle.Label(sign, 0, 32, 1540, 110, "", 96, Color.white, true);
            name.enableAutoSizing = true;
            name.fontSizeMax = 96;
            name.fontSizeMin = 40;
            note = HubStyle.Label(sign, 0, -62, 1540, 48, "", 36, HubStyle.Soft);
            Put(sign, station);
            return sign.gameObject;
        }

        private static void Put(Transform sign, int station)
        {
            HubLanding.Place(station, false, out var one, out var turn);
            HubLanding.Place(station, true, out var two, out _);
            sign.SetPositionAndRotation((one + two) / 2 + Vector3.up * 2.24f + turn * Vector3.forward * .1f, turn * Quaternion.Euler(0, 180, 0));
        }

        private void Sit(int station)
        {
            if (own == station) return;
            own = station;
            landing.Sit(station);
            Put(ownSign.transform, station);
            for (int i = 0; i < spots.Length; i++) Free(i);
        }

        // Dark, or nothing where this player's own machines are.
        private void Free(int station)
        {
            var spot = spots[station];
            spot.Stash?.Dispose();
            spot.Vendo?.Dispose();
            if (spot.Lit) UnityEngine.Object.Destroy(spot.Lit);
            spot.Stash = null;
            spot.Vendo = null;
            spot.Lit = null;
            spot.Name = spot.Note = null;
            spot.Owner = 0;
            if (station == own) { if (spot.Dark) UnityEngine.Object.Destroy(spot.Dark); spot.Dark = null; return; }
            if (spot.Dark) { spot.Dark.SetActive(true); return; }
            spot.Dark = new GameObject("Free station " + (station + 1));
            spot.Dark.transform.SetParent(root, false);
            Copy(vendo, station, false, false, spot.Dark.transform);
            Copy(stash, station, true, false, spot.Dark.transform);
        }

        private void Light(int station, ulong owner, PoseSession session, CombatItems catalog, Func<Interactable, bool> borrowed)
        {
            Free(station);
            var spot = spots[station];
            spot.Owner = owner;
            spot.Dark.SetActive(false);
            spot.Lit = new GameObject("Station " + (station + 1));
            spot.Lit.transform.SetParent(root, false);
            var body = Copy(vendo, station, false, true, spot.Lit.transform).transform;
            // The shelf slides out for what somebody spawns.
            var shelf = body.gameObject.AddComponent<BoxCollider>();
            shelf.center = new Vector3(0, .93f, .45f);
            shelf.size = new Vector3(1.8f, .04f, .4f);
            foreach (var part in body.GetComponentsInChildren<MeshFilter>())
                if (part.sharedMesh.name.StartsWith("Vendo_SpawnPlate")) part.transform.position += body.forward * .36f;
            HubLanding.Place(station, true, out var at, out var turn);
            spot.Stash = new FriendStash(template, session, owner, at, turn, spot.Lit.transform, borrowed);
            spot.Vendo = new FriendVendo(session, catalog, owner, StationDesk.Upgrades(machine), body, item => Arrive(item, body));
            spot.Vendo.Panel.localPosition = new Vector3(0, 1.45f, .335f);
            spot.Vendo.Panel.localRotation = Quaternion.Euler(0, 180, 0);
            var sign = Sign(station, out spot.Name, out spot.Note);
            sign.transform.SetParent(spot.Lit.transform, true);
            Debug.Log($"[Station] Station {station + 1} belongs to player={owner}.");
        }

        internal static GameObject LastSpawned { get; private set; }
        private static async void Arrive(ItemDef item, Transform body)
        {
            try
            {
                var turn = body.rotation * item.SpawnUpAxis.AsRotation();
                LastSpawned = await Items.SpawnItemAsync(item, body.TransformPoint(new Vector3(UnityEngine.Random.Range(-.5f, .5f), 1.06f, .45f)) - turn * item.Bounds.center, turn);
            }
            catch (Exception error) { Debug.LogWarning("[Station] Could not spawn an item. " + error.Message); }
        }

        internal bool TrialOpen;

        internal void Update(PoseSession session, CombatItems catalog, Player player, long now, Func<Interactable, bool> borrowed)
        {
            bool alone = session == null || session.Tracks.Count == 0;
            Sit(alone || session.Station < 0 || session.Station >= spots.Length ? 0 : session.Station);
            ownSign.SetActive(!alone);
            if (!alone) ownName.text = session.NameOf(session.LocalId) ?? "Your station";
            var here = new Dictionary<int, ulong>();
            if (!alone && catalog != null)
                foreach (ulong id in session.Tracks.Keys)
                    if (session.StationOf(id) is >= 0 and var at && at < spots.Length && at != own && session.CardOf(id)?.InHub == true) here[at] = id;
            for (int i = 0; i < spots.Length; i++)
            {
                var spot = spots[i];
                ulong owner = here.TryGetValue(i, out ulong id) ? id : 0;
                if (owner != spot.Owner) { if (owner == 0) Free(i); else Light(i, owner, session, catalog, borrowed); }
                if (spot.Owner == 0) continue;
                spot.Name.text = session.NameOf(owner) ?? "Player " + (i + 1);
                spot.Stash.Update(player, now, TrialOpen);
                spot.Note.text = spot.Stash.Note;
                spot.Vendo.Update(player, now, TrialOpen || (player.Head.position - spot.Vendo.Panel.position).sqrMagnitude < 2.5f * 2.5f);
            }
        }

        internal void Dispose()
        {
            foreach (var spot in spots) { spot.Stash?.Dispose(); spot.Vendo?.Dispose(); }
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            foreach (var material in dark.Values) if (material) UnityEngine.Object.Destroy(material);
        }
    }
}

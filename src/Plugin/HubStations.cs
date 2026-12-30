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
    // Places without a player stay empty.
    internal sealed class HubStations
    {
        private sealed class Spot
        {
            internal GameObject Lit;
            internal ulong Owner;
            internal FriendStash Stash;
            internal FriendVendo Vendo;
            internal TextMeshProUGUI Name, Note, StashName, StashNote;
            internal SharePanel Sharing;
        }

        private readonly HubLanding landing;
        private readonly Transform root = new GameObject("RETUBED Multiplayer stations").transform;
        private readonly Spot[] spots = new Spot[HubLanding.Stations];
        private readonly GameObject template;
        private readonly Vendo machine;
        private readonly TextMeshProUGUI ownName, ownStashName;
        private readonly GameObject ownSign, ownStashSign;
        private readonly SharePanel ownSharing;
        // This player's own choice of who may use what.
        internal Action<int, Sharing.Who> Choose;
        internal int TrialPress = -1;
        private int own = -1;

        internal SharePanel SharingOf(ulong id) => id == 0 ? ownSharing : spots.FirstOrDefault(s => s.Owner == id && s.Vendo != null)?.Sharing;
        internal Vendo Machine => machine;
        internal FriendStash StashOf(ulong id) => spots.FirstOrDefault(s => s.Owner == id && s.Stash != null)?.Stash;
        internal FriendVendo VendoOf(ulong id) => spots.FirstOrDefault(s => s.Owner == id && s.Vendo != null)?.Vendo;

        // Goes up with each machine that is put here.
        internal static int Built { get; private set; }
        internal IEnumerable<(ulong Owner, Vendo Machine)> Machines(ulong self)
        {
            if (machine) yield return (self, machine);
            foreach (var spot in spots) if (spot.Vendo != null && spot.Vendo.Machine) yield return (spot.Owner, spot.Vendo.Machine);
        }

        internal HubStations(HubLanding landing)
        {
            this.landing = landing;
            HubStyle.Find();
            machine = landing.Vendo.GetComponent<Vendo>();
            var hidden = new GameObject("Stash template");
            hidden.SetActive(false);
            hidden.transform.SetParent(root, false);
            template = FriendStash.Template(landing.Stash.GetComponent<InVentO>(), hidden.transform);
            for (int i = 0; i < spots.Length; i++) spots[i] = new Spot();
            ownSign = Sign(0, false, out ownName, out _);
            ownStashSign = Sign(0, true, out ownStashName, out _);
            if (OwnSaves.Active) ownSharing = new SharePanel(root, true);
            Sit(0);
        }

        private GameObject Sign(int station, bool stashSide, out TextMeshProUGUI name, out TextMeshProUGUI note)
        {
            var sign = HubStyle.Screen("Station name");
            sign.sizeDelta = new Vector2(1600, 190);
            sign.SetParent(root, false);
            name = HubStyle.Label(sign, 0, 32, 1540, 110, "", 96, Color.white, true);
            name.enableAutoSizing = true;
            name.fontSizeMax = 96;
            name.fontSizeMin = 40;
            note = HubStyle.Label(sign, 0, -62, 1540, 48, "", 36, HubStyle.Soft);
            Put(sign, station, stashSide);
            return sign.gameObject;
        }

        // Above the machine it names, which stand across from each other.
        private static void Put(Transform sign, int station, bool stashSide)
        {
            HubLanding.Place(station, stashSide, out var at, out var turn);
            sign.SetPositionAndRotation(at + Vector3.up * 2.24f + turn * Vector3.forward * .1f, turn * Quaternion.Euler(0, 180, 0));
        }

        private void Sit(int station)
        {
            if (own == station) return;
            own = station;
            landing.Sit(station);
            Put(ownSign.transform, station, false);
            Put(ownStashSign.transform, station, true);
            ownSharing?.Put(station);
            for (int i = 0; i < spots.Length; i++) Free(i);
        }

        // Nothing stands at a free place.
        private void Free(int station)
        {
            var spot = spots[station];
            spot.Stash?.Dispose();
            spot.Vendo?.Dispose();
            if (spot.Lit) UnityEngine.Object.Destroy(spot.Lit);
            spot.Stash = null;
            spot.Vendo = null;
            spot.Lit = null;
            spot.Name = spot.Note = spot.StashName = spot.StashNote = null;
            spot.Sharing = null;
            spot.Owner = 0;
        }

        private void Light(int station, ulong owner, PoseSession session, CombatItems catalog, Func<Interactable, bool> borrowed)
        {
            Free(station);
            var spot = spots[station];
            spot.Owner = owner;
            Built++;
            spot.Lit = new GameObject("Station " + (station + 1));
            spot.Lit.transform.SetParent(root, false);
            HubLanding.Place(station, false, out var front, out var facing);
            spot.Vendo = new FriendVendo(session, catalog, owner, VendoTemplate.Make(spot.Lit.transform, front, facing));
            HubLanding.Place(station, true, out var at, out var turn);
            spot.Stash = new FriendStash(template, session, owner, at, turn, spot.Lit.transform, borrowed);
            Sign(station, false, out spot.Name, out spot.Note).transform.SetParent(spot.Lit.transform, true);
            Sign(station, true, out spot.StashName, out spot.StashNote).transform.SetParent(spot.Lit.transform, true);
            spot.Sharing = new SharePanel(spot.Lit.transform, false);
            spot.Sharing.Put(station);
            Debug.Log($"[Station] Station {station + 1} belongs to player={owner}.");
        }

        internal bool TrialOpen;

        internal void Update(PoseSession session, CombatItems catalog, Player player, long now, Func<Interactable, bool> borrowed)
        {
            bool alone = session == null || session.Tracks.Count == 0;
            Sit(alone || session.Station < 0 || session.Station >= spots.Length ? 0 : session.Station);
            ownSign.SetActive(!alone);
            ownStashSign.SetActive(!alone);
            if (!alone) ownName.text = ownStashName.text = session.NameOf(session.LocalId) ?? "Your station";
            if (ownSharing != null)
            {
                ownSharing.Show("", SharePanel.Pack());
                if (TrialPress >= 0 && !ownSharing.TrialClick(TrialPress)) throw new InvalidOperationException("The ray missed the sharing panel.");
                TrialPress = -1;
                int press = ownSharing.Input();
                if (press >= 0) Choose?.Invoke(press / 3, (Sharing.Who)(press % 3));
            }
            var here = new Dictionary<int, ulong>();
            if (!alone && catalog != null)
                foreach (ulong id in session.Tracks.Keys)
                    if (session.StationOf(id) is >= 0 and var at && at < spots.Length && at != own && session.CardOf(id)?.InHub == true && !session.IsServer(id)) here[at] = id;
            for (int i = 0; i < spots.Length; i++)
            {
                var spot = spots[i];
                ulong owner = here.TryGetValue(i, out ulong id) ? id : 0;
                if (owner != spot.Owner) { if (owner == 0) Free(i); else Light(i, owner, session, catalog, borrowed); }
                if (spot.Owner == 0) continue;
                spot.Name.text = spot.StashName.text = session.NameOf(owner) ?? "Player " + (i + 1);
                spot.Sharing.Show(spot.Name.text, session.CardOf(owner)?.Choices ?? 0);
                spot.Stash.Update(player, now, TrialOpen);
                spot.Note.text = spot.Vendo.Message;
                spot.StashNote.text = spot.Stash.Note;
                spot.Vendo.Update(now, TrialOpen || (player.Head.position - spot.Vendo.Machine.transform.position).sqrMagnitude < 3.5f * 3.5f);
            }
        }

        internal void Dispose()
        {
            foreach (var spot in spots) { spot.Stash?.Dispose(); spot.Vendo?.Dispose(); }
            if (root) UnityEngine.Object.Destroy(root.gameObject);
        }
    }
}

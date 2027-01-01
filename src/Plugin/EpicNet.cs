using System;
using System.Collections.Generic;
using System.Net;
using UnityEngine;
#if COOP_EPIC
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using Epic.OnlineServices.Lobby;
using Epic.OnlineServices.P2P;
using Epic.OnlineServices.Platform;
using Attribute = Epic.OnlineServices.Lobby.Attribute;
#endif

namespace RetubedCoop
{
    // Rooms over the internet through Epic Online Services. Epic lists the rooms and carries
    // packets between their players. The mod still checks the code and encrypts everything
    // itself. Used from the main thread only.
    internal static partial class EpicNet
    {
        internal enum Step { Idle, Working, Ready, Failed }

        // Guests look in Rooms. The code of a room that is not listed stays with its host.
        // Rooms that wait for players for a raid. Null while the search runs.
        internal static List<RoomBrowser.Room> Matches { get; private set; }
        internal static readonly List<RoomBrowser.Room> Rooms = new List<RoomBrowser.Room>();
        internal static Step SignIn { get; private set; }
        // Opening, finding or entering a room.
        internal static Step Entry { get; private set; }
        internal static bool Hosting { get; private set; }
        internal static bool Listed { get; private set; }
        internal static bool Searching { get; private set; }
        internal static bool Kicked { get; private set; }
        // Only players on the host's friend list may stay.
        internal static bool FriendsOnly { get; private set; }
        internal static void Mistrust() { Kicked = true; }
        internal static string Problem { get; private set; } = "";
        internal static uint Lookup { get; private set; }
        internal static uint Selector { get; private set; }

        // 7 digits find the room. The other 5 never reach Epic, except for a listed room.
        internal static string Code => (Lookup.ToString("D7") + Selector.ToString("D5"));
        // The code for the next room of this host, when its friends know it already.
        internal static (uint Lookup, uint Selector)? NextCode;
        internal static (uint Lookup, uint Selector) NewCode() =>
            (1000000 + BitConverter.ToUInt32(RoomExchange.Random(4), 0) % 9000000, 10000 + BitConverter.ToUInt32(RoomExchange.Random(4), 0) % 90000);
        internal static bool Read(string digits, out uint lookup, out uint selector)
        {
            lookup = selector = 0;
            return digits != null && digits.Length == 12 && uint.TryParse(digits.Substring(0, 7), out lookup) &&
                uint.TryParse(digits.Substring(7), out selector) && lookup >= 1000000 && selector >= 10000;
        }

        // Players have no address here, so each gets a made-up one from a range nobody uses.
        internal static bool Invented(IPAddress address) => address.GetAddressBytes() is { Length: 4 } b && b[0] == 240;

#if !COOP_EPIC
        internal static bool Included => false;
        internal static void Start(string name, bool again = false) { }
        internal static void Tick(long now) { }
        internal static void Host(string title, uint build, bool listed, string friends = null, bool strangers = false) { }
        internal static void Enter(uint lookup, uint selector, uint build) { }
        internal static void Enter(RoomBrowser.Room room) { }
        internal static void Search(uint build) { }
        internal static void Place(string where) { }
        internal static void FindMatches(uint build) { }
        internal static void OpenToStrangers(bool open) { }
        internal static void CloseMatch() { }
        internal static void Leave() { }
        internal static void Remove(IPEndPoint player) { }
        internal static void Close() { }
        internal static IPAddress Owner => null;
        internal static string LobbyId => null;
        internal static int OwnKind => HubStation.HostCode;
        internal static IDatagramLink Link(bool finding, bool host) => null;
#else
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibrary(string path);
        private const string Bucket = "rooms";
        private const int Members = PoseSession.MaxPeers + 1;
        private static readonly Dictionary<string, string> keys = ReadKeys();
        private static PlatformInterface platform;
        private static ConnectInterface connect;
        private static LobbyInterface lobbies;
        private static P2PInterface peers;
        private static ProductUserId me, owner;
        private static string name = "Player", lobby, place = "", sentPlace;
        private static SocketId socket;
        private static long nextSignIn, nextPlace, clock;
        private static int attempt; // Answers to something this player gave up on are ignored.
        private static readonly HashSet<ProductUserId> members = new HashSet<ProductUserId>(), removed = new HashSet<ProductUserId>(), asking = new HashSet<ProductUserId>();
        private static readonly Dictionary<ProductUserId, IPAddress> addresses = new Dictionary<ProductUserId, IPAddress>();
        private static readonly Dictionary<IPAddress, ProductUserId> players = new Dictionary<IPAddress, ProductUserId>();
        private static readonly Dictionary<string, string> sockets = new Dictionary<string, string>();
        private static readonly Dictionary<byte, int> readers = new Dictionary<byte, int>();
        private static readonly byte[] waste = new byte[P2PInterface.MAX_PACKET_SIZE];

        internal static bool Included => keys != null;
        internal static IPAddress Owner => owner == null ? null : AddressOf(owner);

        // Built into the plugin. Anybody can take them out of it, which Epic expects of a player's client.
        private static Dictionary<string, string> ReadKeys()
        {
            using var stream = typeof(EpicNet).Assembly.GetManifestResourceStream("epic/keys");
            if (stream == null) return null;
            var found = new Dictionary<string, string>();
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
                if (line.IndexOf('=') is var at && at > 0) found[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
            return found;
        }

        private static IPAddress AddressOf(ProductUserId id)
        {
            if (addresses.TryGetValue(id, out var address)) return address;
            int n = addresses.Count + 1;
            address = new IPAddress(new byte[] { 240, (byte)(n >> 16), (byte)(n >> 8), (byte)n });
            addresses.Add(id, address);
            players.Add(address, id);
            return address;
        }

        private static void Fail(string what, Result? result)
        {
            Problem = what;
            Debug.LogWarning($"[Epic] {what} {result}");
        }

        internal static void Start(string displayName, bool again = false)
        {
            if (again && nextSignIn != long.MaxValue) nextSignIn = 0;
            name = string.IsNullOrEmpty(displayName) ? "Player" : displayName;
            if (!Included || SignIn == Step.Working || SignIn == Step.Ready || clock < nextSignIn) return;
            nextSignIn = clock + 30000;
            SignIn = Step.Working;
            try
            {
                if (platform == null && !Open()) { SignIn = Step.Failed; return; }
                Identify();
            }
            catch (Exception error) when (error is DllNotFoundException || error is BadImageFormatException || error is EntryPointNotFoundException)
            {
                SignIn = Step.Failed;
                nextSignIn = long.MaxValue;
                Fail("Internet play is not installed correctly. Install the mod again. " + error.Message, null);
            }
        }

        private static bool Open()
        {
            var library = Path.Combine(Path.GetDirectoryName(typeof(EpicNet).Assembly.Location), "EOSSDK-Win64-Shipping.dll");
            if (LoadLibrary(library) == IntPtr.Zero) throw new DllNotFoundException("EOSSDK-Win64-Shipping.dll");
            var start = new InitializeOptions { ProductName = "LionMan Coop", ProductVersion = "1" };
            var result = PlatformInterface.Initialize(ref start);
            if (result != Result.Success && result != Result.AlreadyConfigured) { Fail("Internet play could not start.", result); return false; }
            var options = new WindowsOptions
            {
                ProductId = keys["ProductId"], SandboxId = keys["SandboxId"], DeploymentId = keys["DeploymentId"],
                ClientCredentials = new ClientCredentials { ClientId = keys["ClientId"], ClientSecret = keys["ClientSecret"] },
                IsServer = false, Flags = PlatformFlags.DisableOverlay | PlatformFlags.DisableSocialOverlay
            };
            platform = PlatformInterface.Create(ref options);
            if (platform == null) { Fail("Internet play could not start.", null); return false; }
            connect = platform.GetConnectInterface();
            lobbies = platform.GetLobbyInterface();
            peers = platform.GetP2PInterface();
            var expiry = new AddNotifyAuthExpirationOptions();
            connect.AddNotifyAuthExpiration(ref expiry, null, (ref AuthExpirationCallbackInfo _) => LogIn());
            var status = new AddNotifyLobbyMemberStatusReceivedOptions();
            lobbies.AddNotifyLobbyMemberStatusReceived(ref status, null, MemberChanged);
            return true;
        }

        // A random identity that Epic keeps for this PC. No account and no personal details.
        private static void Identify()
        {
            void Make()
            {
                var device = new CreateDeviceIdOptions { DeviceModel = "PC" };
                connect.CreateDeviceId(ref device, null, (ref CreateDeviceIdCallbackInfo info) =>
                {
                    if (info.ResultCode == Result.OperationWillRetry) return;
                    if (info.ResultCode == Result.Success || info.ResultCode == Result.DuplicateNotAllowed) LogIn();
                    else { SignIn = Step.Failed; Fail("Could not reach Epic.", info.ResultCode); }
                });
            }
            // Two copies of the game on one PC would be the same player.
            if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EPIC")?.EndsWith("guest") != true) { Make(); return; }
            var old = new DeleteDeviceIdOptions();
            connect.DeleteDeviceId(ref old, null, (ref DeleteDeviceIdCallbackInfo info) => { if (info.ResultCode != Result.OperationWillRetry) Make(); });
        }

        private static void LogIn()
        {
            var login = new LoginOptions
            {
                Credentials = new Credentials { Type = ExternalCredentialType.DeviceidAccessToken },
                UserLoginInfo = new UserLoginInfo { DisplayName = name }
            };
            connect.Login(ref login, null, (ref LoginCallbackInfo info) =>
            {
                if (info.ResultCode == Result.OperationWillRetry) return;
                if (info.ResultCode == Result.InvalidUser && info.ContinuanceToken != null)
                {
                    var create = new CreateUserOptions { ContinuanceToken = info.ContinuanceToken };
                    connect.CreateUser(ref create, null, (ref CreateUserCallbackInfo made) => SignedIn(made.ResultCode, made.LocalUserId));
                }
                else SignedIn(info.ResultCode, info.LocalUserId);
            });
        }

        private static void SignedIn(Result result, ProductUserId id)
        {
            if (result != Result.Success) { SignIn = Step.Failed; Fail("Could not sign in to Epic.", result); return; }
            bool first = me == null;
            me = id;
            SignIn = Step.Ready;
            Problem = "";
            if (!first) return;
            Debug.Log("[Epic] Signed in.");
            var request = new AddNotifyPeerConnectionRequestOptions { LocalUserId = me };
            peers.AddNotifyPeerConnectionRequest(ref request, null, (ref OnIncomingConnectionRequestInfo info) => { if (lobby != null) asking.Add(info.RemoteUserId); });
            var made = new AddNotifyPeerConnectionEstablishedOptions { LocalUserId = me };
            peers.AddNotifyPeerConnectionEstablished(ref made, null, (ref OnPeerConnectionEstablishedInfo info) => Debug.Log($"[Epic] Connected to a player. {info.NetworkType}"));
        }

        internal static void Tick(long now)
        {
            clock = now;
            if (platform == null) return;
            platform.Tick();
            if (asking.Count != 0) Admit();
            if (me == null) return;
            // Nobody reads these any more.
            for (byte channel = 0; channel < 2; channel++)
                for (int i = 0; i < 64 && (!readers.TryGetValue(channel, out int open) || open == 0); i++)
                    if (Receive(channel, waste, out _) == null) break;
            if (Hosting && Entry == Step.Ready && place != sentPlace && now >= nextPlace) Describe();
        }

        // Only players in the room may connect, and a guest only talks to the host.
        private static void Admit()
        {
            if (lobby == null) { asking.Clear(); return; }
            if (Hosting) ReadMembers();
            foreach (var id in asking.ToArray())
            {
                if (removed.Contains(id)) { asking.Remove(id); continue; }
                if (Hosting ? !members.Contains(id) : id != owner) continue;
                var accept = new AcceptConnectionOptions { LocalUserId = me, RemoteUserId = id, SocketId = socket };
                peers.AcceptConnection(ref accept);
                asking.Remove(id);
            }
        }

        private static void ReadMembers()
        {
            var copy = new CopyLobbyDetailsHandleOptions { LobbyId = lobby, LocalUserId = me };
            if (lobbies.CopyLobbyDetailsHandle(ref copy, out var details) != Result.Success || details == null) return;
            members.Clear();
            var count = new LobbyDetailsGetMemberCountOptions();
            uint total = details.GetMemberCount(ref count);
            for (uint i = 0; i < total; i++)
            {
                var at = new LobbyDetailsGetMemberByIndexOptions { MemberIndex = i };
                members.Add(details.GetMemberByIndex(ref at));
            }
            details.Release();
        }

        // How often a room that this player was in has closed.
        internal static int Shut { get; private set; }
        private static void MemberChanged(ref LobbyMemberStatusReceivedCallbackInfo info)
        {
            if (lobby == null || info.LobbyId != lobby || info.TargetUserId != me) return;
            if (info.CurrentStatus != LobbyMemberStatus.Kicked && info.CurrentStatus != LobbyMemberStatus.Closed && info.CurrentStatus != LobbyMemberStatus.Disconnected) return;
            Debug.LogWarning($"[Epic] Out of the room. {info.CurrentStatus}");
            // Players who are already connected can go on without the listing.
            if (info.CurrentStatus == LobbyMemberStatus.Kicked) Kicked = true;
            if (!Hosting) Shut++;
            if (Hosting) Problem = "Epic closed the listing. Host again to let others in.";
        }

        // Strangers do not learn each other's address: Epic passes everything on.
        private static void Hide(bool hide)
        {
            var relay = new SetRelayControlOptions { RelayControl = hide ? RelayControl.ForceRelays : RelayControl.AllowRelays };
            peers.SetRelayControl(ref relay);
        }

        internal static void Host(string title, uint build, bool listed, string friends = null, bool strangers = false)
        {
            Leave();
            var random = new System.Random(BitConverter.ToInt32(RoomExchange.Random(4), 0));
            (Lookup, Selector) = NextCode ?? NewCode();
            NextCode = null;
            Hosting = true;
            Listed = listed;
            FriendsOnly = friends != null;
            Entry = Step.Working;
            int mine = attempt;
            string wire = BitConverter.ToString(RoomExchange.Random(15)).Replace("-", "");
            var create = new CreateLobbyOptions
            {
                LocalUserId = me, MaxLobbyMembers = Members, PermissionLevel = LobbyPermissionLevel.Publicadvertised, BucketId = Bucket,
                PresenceEnabled = false, AllowInvites = false, DisableHostMigration = true, EnableJoinById = true
            };
            lobbies.CreateLobby(ref create, null, (ref CreateLobbyCallbackInfo info) =>
            {
                if (info.ResultCode == Result.OperationWillRetry) return;
                if (mine != attempt) { if (info.ResultCode == Result.Success) Destroy(info.LobbyId); return; }
                if (info.ResultCode != Result.Success) { Entry = Step.Failed; Fail("Epic could not open the room.", info.ResultCode); return; }
                lobby = info.LobbyId;
                owner = me;
                socket = new SocketId { SocketName = wire };
                Hide(listed);
                var values = new Dictionary<string, AttributeDataValue> { ["code"] = Lookup.ToString(), ["build"] = build.ToString(), ["version"] = RoomBrowser.OwnVersion, ["wire"] = wire, ["open"] = ownOpen = strangers ? MatchOpen : listed ? ListOpen : friends != null ? "2" : "0" };
                if (RoomAbout.Clean(RoomBrowser.OwnAbout) is var about && about != "") values["about"] = about;
                if (friends != null) values["friend"] = friends;
                if (listed || friends != null)
                {
                    values["title"] = title;
                    values["selector"] = Selector.ToString();
                    values["place"] = sentPlace = place;
                    values["mods"] = HostMods.Own().Count > 0 ? "1" : "0";
                }
                Change(values, result =>
                {
                    if (mine != attempt) return;
                    if (result == Result.Success) { Entry = Step.Ready; Debug.Log($"[Epic] Room open. listed={listed}"); return; }
                    Leave();
                    Entry = Step.Failed;
                    Fail("Epic could not open the room.", result);
                });
            });
        }

        private static void Change(Dictionary<string, AttributeDataValue> values, Action<Result> done)
        {
            var options = new UpdateLobbyModificationOptions { LobbyId = lobby, LocalUserId = me };
            var result = lobbies.UpdateLobbyModification(ref options, out var change);
            if (result != Result.Success) { done(result); return; }
            foreach (var value in values)
            {
                var add = new LobbyModificationAddAttributeOptions { Attribute = new AttributeData { Key = value.Key, Value = value.Value }, Visibility = LobbyAttributeVisibility.Public };
                result = change.AddAttribute(ref add);
                if (result != Result.Success) { change.Release(); done(result); return; }
            }
            var update = new UpdateLobbyOptions { LobbyModificationHandle = change };
            lobbies.UpdateLobby(ref update, null, (ref UpdateLobbyCallbackInfo info) => { if (info.ResultCode != Result.OperationWillRetry) done(info.ResultCode); });
            change.Release();
        }

        // Rooms that wait for a raid are found by their own word, so the room list never shows them.
        private static readonly string MatchOpen = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EPIC") == null ? "3" : "3trial";
        private static string ownOpen = "0";
        // Players do not see the rooms of a trial.
        private static readonly string ListOpen = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_EPIC") == null ? "1" : "1trial";
        private static bool looking;
        internal static string LobbyId => lobby;
        // The button that makes a room like this one.
        internal static int OwnKind => ownOpen == ListOpen ? HubStation.HostPublic : ownOpen == "2" ? HubStation.HostFriends : HubStation.HostCode;
        private static string OwnTitle => name;

        internal static void FindMatches(uint build)
        {
            if (looking || SignIn != Step.Ready) return;
            looking = true;
            Matches = null;
            Query("open", MatchOpen, build, 50, (found, result) =>
            {
                looking = false;
                Matches = new List<RoomBrowser.Room>();
                if (result != Result.Success) { Debug.LogWarning($"[Epic] Could not look for raids. {result}"); return; }
                foreach (var (room, wire) in found)
                {
                    if (players[room.Address].Equals(me)) continue;
                    Matches.Add(room);
                    sockets[room.Lobby] = wire;
                }
            });
        }

        // Host: a room of friends takes in strangers for one raid, then becomes what it was.
        internal static void OpenToStrangers(bool open)
        {
            if (!Hosting || lobby == null || Entry != Step.Ready) return;
            Hide(open || Listed);
            Change(new Dictionary<string, AttributeDataValue>
            {
                ["open"] = open ? MatchOpen : ownOpen, ["title"] = open || Listed || FriendsOnly ? OwnTitle : "",
                ["selector"] = open || Listed || FriendsOnly ? Selector.ToString() : "0"
            }, result => { if (result != Result.Success) Debug.LogWarning($"[Epic] Could not change the room. {result}"); });
        }

        // Nobody else comes in once the raid starts.
        internal static void CloseMatch()
        {
            if (!Hosting || lobby == null) return;
            Change(new Dictionary<string, AttributeDataValue> { ["open"] = "4" }, result => { if (result != Result.Success) Debug.LogWarning($"[Epic] Could not close the room. {result}"); });
        }

        // Where the host is, for the list.
        internal static void Place(string where) => place = where;
        private static void Describe()
        {
            nextPlace = clock + 5000;
            if (!Listed && !FriendsOnly) { sentPlace = place; return; }
            string told = place;
            Change(new Dictionary<string, AttributeDataValue> { ["place"] = told }, result => { if (result == Result.Success) sentPlace = told; });
        }

        private delegate void Found(List<(RoomBrowser.Room Room, string Wire)> rooms, Result result);
        private static void Query(string key, string value, uint build, uint most, Found done)
        {
            var make = new CreateLobbySearchOptions { MaxResults = most };
            var result = lobbies.CreateLobbySearch(ref make, out var search);
            if (result != Result.Success) { done(null, result); return; }
            foreach (var (name, wanted) in new[] { (LobbyInterface.SEARCH_BUCKET_ID.ToString(), Bucket), (key, value) })
            {
                var set = new LobbySearchSetParameterOptions { ComparisonOp = ComparisonOp.Equal, Parameter = new AttributeData { Key = name, Value = wanted } };
                search.SetParameter(ref set);
            }
            var find = new LobbySearchFindOptions { LocalUserId = me };
            search.Find(ref find, null, (ref LobbySearchFindCallbackInfo info) =>
            {
                if (info.ResultCode == Result.OperationWillRetry) return;
                var rooms = new List<(RoomBrowser.Room, string)>();
                if (info.ResultCode == Result.Success)
                {
                    var count = new LobbySearchGetSearchResultCountOptions();
                    uint total = search.GetSearchResultCount(ref count);
                    for (uint i = 0; i < total; i++)
                    {
                        var at = new LobbySearchCopySearchResultByIndexOptions { LobbyIndex = i };
                        if (search.CopySearchResultByIndex(ref at, out var details) != Result.Success || details == null) continue;
                        try { if (Room(details, build) is { } room) rooms.Add(room); }
                        finally { details.Release(); }
                    }
                }
                search.Release();
                done(rooms, info.ResultCode == Result.NotFound ? Result.Success : info.ResultCode);
            });
        }

        // Other people wrote these values.
        private static (RoomBrowser.Room, string)? Room(LobbyDetails details, uint build)
        {
            string Text(string key)
            {
                var copy = new LobbyDetailsCopyAttributeByKeyOptions { AttrKey = key };
                return details.CopyAttributeByKey(ref copy, out var found) == Result.Success ? found?.Data?.Value.AsUtf8?.ToString() ?? "" : "";
            }
            var ask = new LobbyDetailsCopyInfoOptions();
            if (details.CopyInfo(ref ask, out var info) != Result.Success || info == null || info.Value.LobbyOwnerUserId == null) return null;
            string wire = Text("wire");
            if (wire.Length != 30 || !wire.All(c => c >= '0' && c <= '9' || c >= 'A' && c <= 'F') || removed.Contains(info.Value.LobbyOwnerUserId)) return null;
            uint.TryParse(Text("selector"), out uint selector);
            uint.TryParse(Text("build"), out uint theirs);
            int here = (int)Math.Min(info.Value.MaxMembers, 64) - (int)Math.Min(info.Value.AvailableSlots, 64);
            string title = PlayerName.Clean(Text("title"));
            return (new RoomBrowser.Room
            {
                Address = AddressOf(info.Value.LobbyOwnerUserId), Lobby = info.Value.LobbyId, Name = title == "" ? "A player's room" : PlayerName.Clean(Text("place")).StartsWith("Server") ? title : title + "'s room",
                Place = PlayerName.Clean(Text("place")), Version = RoomBrowser.Clean(Text("version")), About = RoomAbout.Clean(Text("about")), Selector = selector, Open = Text("open") == ListOpen, Modded = Text("mods") == "1", Friend = Text("open") == "2" && Friendship.Hosts(Text("friend")), Players = Math.Max(1, Math.Min(Members, here)), Compatible = theirs == build, Theirs = theirs, Other = theirs == build ? null : RoomBrowser.Differs(build, theirs, false)
            }, wire);
        }

        internal static void Search(uint build)
        {
            if (Searching || SignIn != Step.Ready) return;
            Searching = true;
            Query("open", ListOpen, build, 100, (found, first) => Query("open", "2", build, 200, (private_, second) =>
            {
                Searching = false;
                var result = first != Result.Success ? first : second;
                if (result != Result.Success) { Fail(result == Result.TooManyRequests ? "Epic asks to wait a moment." : "Could not load the list.", result); return; }
                Problem = "";
                Rooms.Clear();
                sockets.Clear();
                foreach (var (room, wire) in found.Concat(private_.Where(r => r.Room.Friend)).Where(r => r.Room.Address != Owner && !players[r.Room.Address].Equals(me))
                    .OrderByDescending(r => r.Room.Friend).ThenBy(r => r.Room.Compatible && r.Room.Players < Members ? 0 : r.Room.Compatible ? 1 : 2).ThenByDescending(r => r.Room.Players))
                {
                    Rooms.Add(room);
                    sockets[room.Lobby] = wire;
                }
            }));
        }

        internal static void Enter(uint lookup, uint selector, uint build)
        {
            Leave();
            Entry = Step.Working;
            int mine = attempt;
            Query("code", lookup.ToString(), build, 5, (rooms, result) =>
            {
                if (mine != attempt) return;
                if (result != Result.Success || rooms.Count == 0)
                {
                    Entry = Step.Failed;
                    Fail(result == Result.Success ? "No room has that code." : "Could not reach Epic.", result);
                    return;
                }
                var (room, wire) = rooms[0];
                if (!room.Compatible) { Entry = Step.Failed; Fail(RoomBrowser.Differs(build, room.Theirs, true), null); return; }
                room.Selector = selector;
                Join(room, wire, false);
            });
        }

        internal static void Enter(RoomBrowser.Room room)
        {
            Leave();
            if (!sockets.TryGetValue(room.Lobby, out var wire)) { Entry = Step.Failed; Problem = "That room is gone."; return; }
            Entry = Step.Working;
            Join(room, wire, !room.Friend);
        }

        private static void Join(RoomBrowser.Room room, string wire, bool hidden)
        {
            int mine = attempt;
            Listed = hidden = hidden || room.Open;
            FriendsOnly = room.Friend;
            Selector = room.Selector;
            RoomBrowser.OwnAbout = room.About;
            Hide(hidden);
            var join = new JoinLobbyByIdOptions { LobbyId = room.Lobby, LocalUserId = me, PresenceEnabled = false };
            lobbies.JoinLobbyById(ref join, null, (ref JoinLobbyByIdCallbackInfo info) =>
            {
                if (info.ResultCode == Result.OperationWillRetry) return;
                if (mine != attempt) { if (info.ResultCode == Result.Success) Quit(info.LobbyId); return; }
                if (info.ResultCode != Result.Success)
                {
                    Entry = Step.Failed;
                    Fail(info.ResultCode == Result.LobbyTooManyPlayers ? "That room is full." : info.ResultCode == Result.NotFound ? "That room is gone." : "Could not join that room.", info.ResultCode);
                    return;
                }
                lobby = room.Lobby;
                owner = players[room.Address];
                socket = new SocketId { SocketName = wire };
                Entry = Step.Ready;
                Debug.Log("[Epic] In the room.");
            });
        }

        private static void Quit(string id)
        {
            var leave = new LeaveLobbyOptions { LobbyId = id, LocalUserId = me };
            lobbies.LeaveLobby(ref leave, null, (ref LeaveLobbyCallbackInfo _) => { });
        }

        private static void Destroy(string id)
        {
            var destroy = new DestroyLobbyOptions { LobbyId = id, LocalUserId = me };
            lobbies.DestroyLobby(ref destroy, null, (ref DestroyLobbyCallbackInfo _) => { });
        }

        internal static void Leave()
        {
            attempt++;
            if (lobby != null)
            {
                var close = new CloseConnectionsOptions { LocalUserId = me, SocketId = socket };
                peers.CloseConnections(ref close);
                if (Hosting) Destroy(lobby); else Quit(lobby);
                Debug.Log("[Epic] Left the room.");
            }
            lobby = null;
            owner = null;
            Hosting = Listed = Kicked = FriendsOnly = false;
            Entry = Step.Idle;
            sentPlace = null;
            asking.Clear();
            members.Clear();
        }

        // Host: out of this room and, unless it was only for friends, every later one until the game closes.
        internal static void Remove(IPEndPoint player, bool stay = true)
        {
            if (!Hosting || lobby == null || !players.TryGetValue(player.Address, out var id)) return;
            if (stay) removed.Add(id);
            var kick = new KickMemberOptions { LobbyId = lobby, LocalUserId = me, TargetUserId = id };
            lobbies.KickMember(ref kick, null, (ref KickMemberCallbackInfo info) => Debug.Log($"[Epic] Removed a player. {info.ResultCode}"));
            var close = new CloseConnectionOptions { LocalUserId = me, RemoteUserId = id, SocketId = socket };
            peers.CloseConnection(ref close);
        }

        internal static void Close()
        {
            if (platform == null) return;
            if (lobby != null) { Leave(); platform.Tick(); }
            platform.Release();
            platform = null;
            me = null;
            SignIn = Step.Idle;
            PlatformInterface.Shutdown();
        }

        private static ProductUserId Receive(byte channel, byte[] buffer, out int length)
        {
            var options = new ReceivePacketOptions { LocalUserId = me, MaxDataSizeBytes = (uint)buffer.Length, RequestedChannel = channel };
            ProductUserId from = null;
            var at = new SocketId();
            length = 0;
            if (peers.ReceivePacket(ref options, ref from, ref at, out _, new ArraySegment<byte>(buffer), out uint size) != Result.Success) return null;
            length = lobby != null && at.SocketName == socket.SocketName && !removed.Contains(from) && (Hosting || from == owner) ? (int)size : 0;
            return from;
        }

        // The two ports of a normal room are two channels here.
        internal static IDatagramLink Link(bool finding, bool host) =>
            new EpicLink((byte)(finding ? 1 : 0), host ? finding ? HubDiscovery.Port : 28761 : 0);

        private sealed class EpicLink : IDatagramLink
        {
            // Each packet starts with its link's own number, as a UDP packet does with its port.
            // The host then tells a guest's new link from the old one.
            private const int Head = 2;
            private readonly byte channel;
            private readonly int port;
            private readonly DatagramParts parts = new DatagramParts(P2PInterface.MAX_PACKET_SIZE - Head);
            private readonly byte[] packet = new byte[P2PInterface.MAX_PACKET_SIZE], inside = new byte[P2PInterface.MAX_PACKET_SIZE], wire = new byte[P2PInterface.MAX_PACKET_SIZE];
            private bool closed;

            internal EpicLink(byte channel, int port)
            {
                this.channel = channel;
                this.port = port != 0 ? port : 30000 + BitConverter.ToUInt16(RoomExchange.Random(2), 0) % 30000;
                readers[channel] = (readers.TryGetValue(channel, out int open) ? open : 0) + 1;
            }

            public IPEndPoint Local => new IPEndPoint(IPAddress.Loopback, port);

            public bool TrySend(byte[] data, int length, IPEndPoint target)
            {
                if (closed || lobby == null || !players.TryGetValue(target.Address, out var to) || removed.Contains(to)) return false;
                bool sent = true;
                foreach (var part in parts.Split(data, length))
                {
                    wire[0] = (byte)port;
                    wire[1] = (byte)(port >> 8);
                    Buffer.BlockCopy(part, 0, wire, Head, part.Length);
                    var send = new SendPacketOptions
                    {
                        LocalUserId = me, RemoteUserId = to, SocketId = socket, Channel = channel, Data = new ArraySegment<byte>(wire, 0, Head + part.Length),
                        // The first packets wait for the connection. The rest are out of date by then.
                        AllowDelayedDelivery = channel == 1, Reliability = PacketReliability.UnreliableUnordered, DisableAutoAcceptConnection = Hosting
                    };
                    sent &= peers.SendPacket(ref send) == Result.Success;
                }
                return sent;
            }

            public Arrival Take(byte[] buffer, out int length, out IPEndPoint source)
            {
                length = 0;
                source = null;
                if (closed || me == null) return Arrival.None;
                var from = Receive(channel, packet, out int size);
                if (from == null) return Arrival.None;
                if (size <= Head || packet[0] + packet[1] == 0) return Arrival.Dropped;
                source = new IPEndPoint(AddressOf(from), packet[0] | packet[1] << 8);
                Buffer.BlockCopy(packet, Head, inside, 0, size - Head);
                length = parts.Join(source, inside, size - Head, buffer);
                return length < 0 ? Arrival.Dropped : Arrival.Packet;
            }

            public IDatagramLink Reopen() => new EpicLink(channel, 0);

            public void Dispose()
            {
                if (closed) return;
                closed = true;
                readers[channel]--;
            }
        }
#endif
    }
}

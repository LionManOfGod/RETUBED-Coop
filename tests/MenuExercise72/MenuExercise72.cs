using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PortCompat;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

[BepInPlugin(Id,"MenuExercise72","0.1.0")]
[BepInDependency("org.retubed.coop",BepInDependency.DependencyFlags.HardDependency)]
public sealed class MenuExercise72 : BaseUnityPlugin
{
    const string Id = "org.retubed.coop.lab.menu72";
    static MenuExercise72 owner;
    static string Env(string key) => Environment.GetEnvironmentVariable(key);
    static string Setting(string key) => Env("RETUBED_COOP_"+key);
    static void Require(bool ok,string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }
    static void Folder(DirectoryInfo dir)
    {
        for (; dir!=null; dir=dir.Parent)
            Require(dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint)==0,"Unsafe menu lab directory");
    }
    static bool Same(string a,string b) => string.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
    static object Get(object value,string name)
    {
        var type = value.GetType();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var field = type.GetField(name,flags);
        if (field != null) return field.GetValue(value);
        var property = type.GetProperty(name,flags) ?? throw new MissingMemberException(type.Name,name);
        return property.GetValue(value);
    }
    object MainValue(string name) => Get(main,name);
    bool Runtime(string name, params object[] args) => args.Length == 0
        ? (bool)AccessTools.Property(runtime,name).GetValue(null)
        : (bool)AccessTools.Method(runtime,name).Invoke(null,args);
    BaseUnityPlugin main;
    Type runtime;
    Harmony patch;
    readonly Stopwatch clock = new Stopwatch();
    string token, role, folder, code;
    bool guest, running, codeSent, closing, connected, active, retired;
    int cycle=1, scene, lastActor;
    ulong local, peer;
    long observed;
    Store shop;
    SosigNPCSpawner merchant;
    StoreCheckOut[] tills;
    Sosig actor;
    Object[] parts;
    string Tag => $"role={role} cycle={cycle}";
    string Native => $"scene={scene} store={shop.GetInstanceID()} merchant={merchant.GetInstanceID()}";
    string Signal(string side,string kind) => Path.Combine(folder,$"{side}.{cycle}.{kind}");

    void Awake()
    {
        token=Env("RETUBED_MENU_EXERCISE");
        if (string.IsNullOrEmpty(token)) return;
        try
        {
            Require(Guid.TryParseExact(token,"D",out var guid) && guid!=Guid.Empty && token==guid.ToString("D") &&
                Setting("SESSION")==token && Setting("MENU_SHOPS")==token && RecompPaths.Redirected,"Invalid menu selection");
            var profile=new DirectoryInfo(Setting("DATA"));
            Folder(profile);
            var lab=profile.Parent.Parent;
            var side=lab.Parent.Parent;
            Require(profile.Name==token && profile.Parent.Name=="profiles" && lab.Name=="lab" &&
                lab.Parent.Name=="build" && (side.Name=="PairGuest" || side.Name=="PairHost") &&
                side.Parent.Name=="menu-"+token && side.Parent.Parent.Name=="lab" && side.Parent.Parent.Parent.Name=="build" &&
                Same(profile.FullName,RecompPaths.PersistentDataPath) && Same(lab.FullName,Env("RECOMPLAUNCHER_DATA")),"Wrong menu root");
            guest=side.Name=="PairGuest";
            role=guest?"Guest":"Host";
            folder=Path.Combine(side.Parent.FullName,"barriers");
            Folder(new DirectoryInfo(folder));
            main=Chainloader.PluginInfos["org.retubed.coop"].Instance;
            foreach (var plugin in new BaseUnityPlugin[]{this,main})
            {
                var file=new FileInfo(plugin.Info.Location);
                Folder(file.Directory);
                Require(file.Exists && (file.Attributes & FileAttributes.ReparsePoint)==0 &&
                    Same(file.DirectoryName,Path.Combine(lab.FullName,"BepInEx","plugins")),"Nonlocal plugin");
            }
            running=true;
            string scannerSelection=Env("RETUBED_MENU_HELD_SCANNER");
            Require(string.IsNullOrEmpty(scannerSelection) || scannerSelection==token,"Wrong scanner selection");
            exerciseScanner=scannerSelection==token;
            string swapSelection=Env("RETUBED_MENU_SWAP_ROLES");
            Require(string.IsNullOrEmpty(swapSelection) || swapSelection==token,"Wrong swap selection");
            swapRoles=swapSelection==token;
            clock.Start();
            Require(Setting("MENU")=="1" && Setting("SMOKE")=="0" && Setting("PAIR")=="0" &&
                Setting("SLOT")=="1" && Setting("CAMPAIGN")=="1" && Setting("VOICE")=="Off" &&
                Setting("BIND")=="127.0.0.1" && Setting("TAILSCALE")=="0" && string.IsNullOrEmpty(Setting("HOST")) &&
                !Environment.GetEnvironmentVariables().Keys.Cast<string>().Any(k=>k.StartsWith("RETUBED_COOP_TRIAL_",StringComparison.OrdinalIgnoreCase)),
                "Unexpected menu settings");
            Require((bool)MainValue("shopObserver") && (bool)MainValue("menuShops") && (bool)MainValue("menu") &&
                !(bool)MainValue("smoke") && !(bool)MainValue("pair") && !(bool)MainValue("shopTrial") &&
                MainValue("session")==null && MainValue("privateRoom")==null && MainValue("station")==null,"Expected idle menu");
            var assembly=main.GetType().Assembly;
            runtime=assembly.GetType("RetubedCoop.HubShopRuntime",true);
            var room=AccessTools.Method(assembly.GetType("RetubedCoop.PrivateRoom",true),"LoopbackTrial").Invoke(null,null);
            Require(IPAddress.Loopback.Equals(Get(room,"Bind")),"Expected loopback");
            AccessTools.Field(main.GetType(),"privateRoom").SetValue(main,room);
            Application.runInBackground=true;
            Application.targetFrameRate=45;
            patch=new Harmony(Id);
            owner=this;
            patch.Patch(AccessTools.Method(assembly.GetType("RetubedCoop.HubStation",true),"Input"),
                new HarmonyMethod(typeof(MenuExercise72),nameof(Before)),new HarmonyMethod(typeof(MenuExercise72),nameof(After)));
        }
        catch(Exception e) { Fail(e); }
    }

    void Fail(Exception e)
    {
        RestoreTimers();
        Logger.LogError(e);
        if (!running) return;
        running=false;
        Application.Quit(1);
    }

    void OnDestroy()
    {
        if (owner!=this) return;
        RestoreTimers();
        owner=null;
        patch?.UnpatchSelf();
    }

    void Send(string kind,string value)
    {
        Folder(new DirectoryInfo(folder));
        var path=Signal(role,kind);
        using(var output=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            var bytes=Encoding.ASCII.GetBytes(value);
            output.Write(bytes,0,bytes.Length);
            output.Flush(true);
        }
        File.Move(path+".tmp",path);
    }

    string Receive(string side,string kind)
    {
        Folder(new DirectoryInfo(folder));
        var file=new FileInfo(Signal(side,kind));
        if (!file.Exists) return null;
        Require((file.Attributes & FileAttributes.ReparsePoint)==0 && file.Length==(kind=="code"?12:36),"Unsafe menu barrier");
        string value=Encoding.ASCII.GetString(File.ReadAllBytes(file.FullName));
        Require(kind=="code" ? value.StartsWith("0000001",StringComparison.Ordinal) && value.All(c=>c>='0'&&c<='9') :
            value==token,"Wrong menu barrier");
        return value;
    }

    static void Before(object __instance,bool online,ref int simulate)
    {
        if (!owner || !owner.running) return;
        try
        {
            Require(simulate<0 && ReferenceEquals(__instance,owner.MainValue("station")),"Unexpected station");
            simulate=owner.Button(__instance,online);
        }
        catch(Exception e) { owner.Fail(e); }
    }

    int Button(object station,bool online)
    {
        Require(!closing || !scannerHand,"Station accepted input while waiting for scanner");
        if (!shop || closing || retired || ((SosigExtruder)Get(station,"Machine")).Extruding) return -1;
        Require(IPAddress.Loopback.Equals(Get(MainValue("privateRoom"),"Bind")),"Nonlocal station");
        if (online)
        {
            if (!active || clock.ElapsedMilliseconds-observed<700) return -1;
            if (guest ? Receive("Host","active")==null :
                Receive("Guest","retired")==null || Tracks(MainValue("session")).Count!=0) return -1;
            if (exerciseScanner && cycle==1)
            {
                if (!scannerHand) TakeScanner();
                else CheckHeld();
            }
            return 14;
        }
        Require(!connected,"Lost session before Disconnect");
        if (!guest) return 12;
        code ??= Receive("Host","code");
        if (code==null) return -1;
        if (!(bool)Get(station,"keypad")) return 13;
        string digits=(string)Get(station,"digits");
        Require(code.StartsWith(digits,StringComparison.Ordinal),"Wrong keypad digit");
        if (digits.Length==code.Length) return 11;
        return code[digits.Length]=='0'?10:code[digits.Length]-'1';
    }

    static void After(int __result)
    {
        if (!owner || !owner.running || __result<0) return;
        try
        {
            if (__result==14)
            {
                Require(owner.active && !owner.closing,"Disconnect before observation");
                if (owner.exerciseScanner && owner.cycle==1) owner.CheckHeld();
                owner.closing=true;
                Debug.Log($"[MenuShop] disconnect {owner.Tag}");
            }
            else
            {
                Require(!owner.connected && __result==(owner.guest?13:12),"Unexpected station action");
                owner.connected=true;
            }
        }
        catch(Exception e) { owner.Fail(e); }
    }

    static IDictionary Tracks(object session) => (IDictionary)Get(session,"Tracks");

    bool Baseline()
    {
        if (MainValue("station")==null) return false;
        var current=SceneManager.GetActiveScene();
        var found=Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .SingleOrDefault(s=>s && s.gameObject.scene==current && s.storeDef.RefId=="extref://footlong.base/Store/Store_Starter");
        if (!found || !Runtime("Ready",found)) return false;
        var npc=(SosigNPCSpawner)Get(found,"merchant");
        var pair=found.GetComponentsInChildren<StoreCheckOut>(true);
        Require(!found.gameObject.activeSelf && npc && !npc.Sosig && pair.Length==2 &&
            pair.All(t=>t && t.store==found && !t.isActiveAndEnabled && Runtime("Idle",t)),"Expected locked native Starter");
        scene=current.handle;
        shop=found;
        merchant=npc;
        tills=pair;
        registered=SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,npc));
        return true;
    }

    void Current()
    {
        Require(shop && merchant && scene==SceneManager.GetActiveScene().handle && shop.gameObject.scene.handle==scene &&
            ReferenceEquals(merchant,Get(shop,"merchant")) && Runtime("Ready",shop) &&
            tills.SequenceEqual(shop.GetComponentsInChildren<StoreCheckOut>(true)) &&
            tills.All(t=>t && t.store==shop && Runtime("Idle",t)),"Shop or transit state changed");
    }

    // Role labels on the wire and barriers follow the current connection.
    // The physical plugin directory, player identity and native Hub never change.
    bool swapRoles;
    bool Swapped => swapRoles && cycle==2;
    Guid firstProfile, firstRoom, firstCampaign;
    int registered;

    void CheckLocked()
    {
        Current();
        Require(!shop.gameObject.activeSelf && !merchant.Sosig && !actor && !parts.Any(p=>p) &&
            tills.All(t=>!t.isActiveAndEnabled) &&
            SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,merchant))==registered,
            "Old Starter projection leaked into the opposite role");
    }

    void CheckIdentity(object session,ulong here,ulong there)
    {
        var profiles=(IDictionary)Get(session,"profiles");
        var profile=(Guid)profiles[here];
        var room=new Guid((byte[])Get(session,"session"));
        var scope=(Guid)Get(session,"UploadScope");
        Require(profile!=Guid.Empty && room!=Guid.Empty && scope!=Guid.Empty &&
            profiles.Count==(guest?1:2) && (guest || profiles.Contains(there) && (Guid)profiles[there]!=profile) &&
            (MainValue("storage")==null)==guest && (MainValue("hostFlags")==null)==guest &&
            (MainValue("guestProjection")!=null)==guest && (bool)Get(session,"WatchingMenuBoard")==guest &&
            (int)Get(session,"StashCount")==0 && (int)Get(session,"LocalBalance")==0,
            "Unexpected owner, board or nonempty menu account");
        if (!Swapped)
        {
            firstProfile=profile;
            firstRoom=room;
            firstCampaign=scope;
            return;
        }
        Require(profile==firstProfile && firstRoom!=room && firstCampaign!=scope &&
            local!=there && peer!=here,"Changed player or reused room, campaign or stream");
    }

    void Observe(object session)
    {
        Require(connected && (bool)MainValue("guest")==guest &&
            IPAddress.Loopback.Equals(((IPEndPoint)Get(session,"LocalEndpoint")).Address),"Unexpected menu transport");
        var host=(IPEndPoint)Get(session,"HostEndpoint");
        Require(guest ? host!=null && IPAddress.Loopback.Equals(host.Address) : host==null,"Unexpected connection");
        if (Swapped) CheckLocked();
        if (!guest && !codeSent)
        {
            var room=MainValue("privateRoom");
            var next=(string)AccessTools.Method(room.GetType(),"Code").Invoke(room,new[]{MainValue("roomCode")});
            Require(next.Length==12 && next.StartsWith("0000001",StringComparison.Ordinal),"Nonlocal room");
            Send("code",next);
            codeSent=true;
        }
        if (active)
        {
            if (Swapped)
                Require(Equals(Get(MainValue("wrist"),"ShopMask"),0u) &&
                    (!guest || Equals(Get(session,"appliedMenu"),0u)),"Changed locked menu decision");
            else Require(actor && merchant.Sosig==actor && merchant.Alive && shop.isActiveAndEnabled,"Lost projected merchant");
            return;
        }
        var tracks=Tracks(session);
        uint mask=Swapped?0u:2u;
        if (swapRoles && ((Guid)Get(session,"UploadScope")==Guid.Empty ||
            (guest ? !(bool)Get(session,"hasBalance") : (uint)Get(session,"walletSequence")==0))) return;
        if (tracks.Count!=1 || !(bool)Get(session,"HasPage") || !(bool)Get(session,"ProfilesReady") ||
            (guest && !(bool)MainValue("arrived")) || !Runtime("Projecting",session,!guest) ||
            Runtime("ReadyForSales")==guest || MainValue("wrist")==null ||
            (guest && !Equals(Get(session,"appliedMenu"),mask)) ||
            !Equals(Get(MainValue("wrist"),"ShopMask"),mask)) return;
        if (!Swapped && (!shop.isActiveAndEnabled ||
            !merchant.isActiveAndEnabled || !merchant.Sosig || !merchant.Sosig.isActiveAndEnabled ||
            !merchant.Sosig.body || !merchant.Alive || shop.DisallowCheckout() ||
            tills.Any(t=>!t.isActiveAndEnabled || !t.didStart))) return;
        Current();
        var here=(ulong)Get(session,"LocalId");
        var there=tracks.Keys.Cast<ulong>().Single();
        Require(here!=0 && there!=0 && here!=there && here!=local && there!=peer && Runtime("Installed",!guest) &&
            !Runtime("Installed",guest) && (Swapped || SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,merchant))==1),
            "Reused menu role");
        if (swapRoles) CheckIdentity(session,here,there);
        local=here;
        peer=there;
        if (!Swapped)
        {
            actor=merchant.Sosig;
            Require(actor.GetInstanceID()!=lastActor,"Reused retired merchant");
            lastActor=actor.GetInstanceID();
            parts=actor.body.links.Cast<Object>().Concat(actor.body.wearing.Cast<Object>()).Append(actor.body).ToArray();
        }
        observed=clock.ElapsedMilliseconds;
        active=true;
        Debug.Log($"[MenuShop] active {Tag} {Native} actor={(Swapped?0:lastActor)} tills=2");
        if (Swapped) Debug.Log($"[MenuShop] PASS swapped {Tag} profile=True fresh=True mask=0 stash=0 balance=0");
        Send("active",token);
    }

    // Only the first disconnect in the opt-in disposable desktop pair.
    // The second join proves normal station input works after the wait clears.
    bool exerciseScanner;
    InteractionHand scannerHand;
    StoreCheckOut scanner;
    Interactable scannerBody;
    GrabPoint scannerGrip;
    BoolTimer oldDrop, oldAudio;
    int waitingFrames;
    long waitingSince;

    void CheckHeld()
    {
        Require(shop && shop.isActiveAndEnabled && actor && merchant.Sosig==actor && merchant.Alive &&
            scanner && scanner.isActiveAndEnabled && scanner.store==shop && scannerBody && scannerGrip &&
            scannerHand && scannerHand.IsHoldingSomething && scannerHand.HoldingInteractable==scannerBody &&
            scannerBody.MainHoldingHand==scannerHand && scannerGrip.MainHoldingHand==scannerHand &&
            !Runtime("Idle",scanner),"Scanner or seller changed before release");
    }

    void TakeScanner()
    {
        Current();
        var player=Singleton<Player>.I;
        var hand=player.LeftInteractionHand;
        scanner=tills.Single(t=>t.type==StoreCheckOut.Type.Handheld);
        scannerBody=scanner.GetComponent<Interactable>();
        scannerGrip=(GrabPoint)Get(scanner,"mainGrip");
        Require(hand && !hand.IsHoldingSomething && !hand.HoldingInteractable && !hand.GripInput &&
            !hand.TriggerInputRaw && !hand.doNotDrop.Value && scannerBody && scannerBody.grabAllowed &&
            !scannerBody.IsBeingHeld && !scannerBody.IsCompoundBody && scannerGrip && !scannerGrip.IsBeingHeld &&
            ReferenceEquals(Get(scanner,"interactable"),scannerBody),"Expected an idle scanner and empty left hand");
        var avatar=main.GetType().Assembly.GetType("RetubedCoop.AvatarSource",true);
        AccessTools.Method(avatar,"PrepareDesktopHands").Invoke(null,new object[]{player});
        oldDrop=hand.doNotDrop;
        oldAudio=scannerBody.disableHandlingAudio;
        scannerHand=hand;
        scannerBody.disableHandlingAudio.Set(12);
        hand.ForceGrab(scannerBody,scannerGrip,InteractionHand.GrabInput.Grip);
        hand.doNotDrop.Set(12);
        CheckHeld();
        Debug.Log($"[Scanner] held {Tag} hand=Left");
    }

    void RestoreTimers()
    {
        if (ReferenceEquals(scannerHand,null)) return;
        if (scannerHand) scannerHand.doNotDrop=oldDrop;
        if (scannerBody) scannerBody.disableHandlingAudio=oldAudio;
        scannerHand=null;
        scannerBody=null;
    }

    void WaitForScanner()
    {
        CheckHeld();
        Require(MainValue("session")==null && MainValue("discovery")==null &&
            Runtime("Pending") && Runtime("Installed",!guest) && !Runtime("Installed",guest) &&
            !Runtime("IsBound",(object)null) && !Runtime("ReadyForSales"),"Expected pending shop without a session");
        // First Update after the button precedes the first disconnected LateUpdate.
        if (waitingSince==0) { waitingSince=clock.ElapsedMilliseconds; return; }
        var station=MainValue("station");
        long elapsed=clock.ElapsedMilliseconds-waitingSince;
        Require(elapsed<10000 && station!=null && (bool)Get(station,"Visible") &&
            ((Component[])Get(station,"buttons")).All(b=>b && !b.gameObject.activeSelf) &&
            Equals(Get(Get(station,"status"),"text"),"Release the scanner and close any shop dialogue."),
            "Station enabled while holding the scanner");
        waitingFrames++;
        if (waitingFrames<2 || elapsed<500) return;
        Debug.Log($"[Scanner] pending {Tag} frames={waitingFrames} ms={elapsed}");

        // Desktop hands may not run Update. Evaluate the native empty-input
        // branch with the same collider guard as other desktop interactions.
        var hand=scannerHand;
        Require(!hand.GripInput && !hand.TriggerInputRaw && !hand.HoldingStorable,"Unexpected input or storable");
        int drops=0;
        void Dropped(InteractionHand sender,Interactable item,InteractionHand.InteractSource source)
        {
            Require(sender==hand && item==scannerBody && source==InteractionHand.InteractSource.Player,
                "Scanner did not use player release");
            drops++;
        }
        hand.OnDropped+=Dropped;
        try
        {
            hand.doNotDrop=oldDrop;
            var gate=main.GetType().Assembly.GetType("RetubedCoop.DownedFireGate",true);
            Action check=()=>AccessTools.Method(typeof(InteractionHand),"CheckIfShouldDrop").Invoke(hand,null);
            AccessTools.Method(gate,"WithHandCollider").Invoke(null,new object[]{hand,check});
            Require(drops==1 && !hand.IsHoldingSomething && !scannerBody.IsBeingHeld && Runtime("Idle",scanner) &&
                Runtime("Pending") && actor && merchant.Sosig==actor && shop.isActiveAndEnabled,
                "Missing release or premature teardown");
        }
        finally
        {
            hand.OnDropped-=Dropped;
            RestoreTimers();
        }
        Debug.Log($"[Scanner] released {Tag} source=Player");
    }

    void Retire()
    {
        if (scannerHand) { WaitForScanner(); return; }
        if (MainValue("session")!=null || Runtime("Pending") || actor || parts.Any(p=>p)) return;
        Current();
        Require(MainValue("discovery")==null && MainValue("stores")==null && MainValue("wrist")==null &&
            MainValue("guestProjection")==null && !Runtime("Installed",true) && !Runtime("Installed",false) &&
            !Runtime("ReadyForSales") && Runtime("IsBound",(object)null) && !merchant.Sosig &&
            !shop.gameObject.activeSelf && tills.All(t=>!t.isActiveAndEnabled),"Failed to restore menu");
        if (swapRoles)
        {
            CheckLocked();
            Require(MainValue("storage")==null && MainValue("hostFlags")==null && MainValue("orders")==null,
                "Session-specific host state survived disconnect");
        }
        if (!retired)
        {
            Debug.Log($"[MenuShop] PASS retired {Tag} {Native} neutral=True actorGone=True tills=2");
            Send("retired",token);
            retired=true;
        }
        if (Receive(guest?"Host":"Guest","retired")==null) return;
        if (cycle==2)
        {
            running=false;
            Application.Quit();
            return;
        }
        cycle++;
        if (swapRoles)
        {
            guest=!guest;
            role=guest?"Guest":"Host";
        }
        code=null;
        connected=active=retired=closing=codeSent=false;
    }

    void Update()
    {
        if (!running) return;
        try
        {
            Require(clock.ElapsedMilliseconds<165000 && !File.Exists(Path.Combine(folder,"abort")),"Timed out or cancelled: "+Tag);
            Require(!Runtime("Faulted"),"Merchant fault");
            if (ReferenceEquals(shop,null) && !Baseline()) return;
            if (closing) Retire();
            else if (MainValue("session") is object session) Observe(session);
            else Require(!active,"Session disappeared");
        }
        catch(Exception e) { Fail(e); }
    }
}

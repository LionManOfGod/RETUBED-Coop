using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using Footlong.Save;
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
                Setting("SESSION")==token && RecompPaths.Redirected,"Invalid menu selection");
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
            string travelSelection=Env("RETUBED_MENU_TRAVEL");
            Require(string.IsNullOrEmpty(travelSelection) ||
                (travelSelection==token && !swapRoles && !exerciseScanner),"Wrong campaign travel selection");
            travel=travelSelection==token;
            string nativeSelection=Env("RETUBED_MENU_NATIVE_STARTER");
            Require(string.IsNullOrEmpty(nativeSelection) ||
                (nativeSelection==token && swapRoles && !exerciseScanner && !travel),"Wrong original Starter selection");
            nativeStarter=nativeSelection==token;
            string quitSelection=Env("RETUBED_MENU_ACTIVE_QUIT");
            Require(string.IsNullOrEmpty(quitSelection) ||
                (quitSelection==token && !nativeStarter && !travel && !swapRoles && !exerciseScanner),"Wrong active quit selection");
            activeQuit=quitSelection==token;
            string selection=Env("RETUBED_MENU_MERCHANT");
            if (!string.IsNullOrEmpty(selection))
            {
                target=Array.IndexOf(Merchants,selection);
                Require(target>0 && swapRoles && !exerciseScanner && !nativeStarter && !travel && !activeQuit,
                    "Wrong merchant selection");
            }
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
            if (activeQuit && !guest) WatchQuit(lab.FullName);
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
        // Unity can destroy the companion first. Leave the observers installed
        // through the host plugin's OnDestroy in this terminal process only.
        if (quitRequested && !guest && !quitFinished) return;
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
        if ((travel || activeQuit) && cycle==1 && active) return -1;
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

    // An unlocked *native* shop has its own merchant and inventory. It must
    // survive both roles, unlike the seller created only by a projection.
    bool nativeStarter;
    int restoredFrame=-1;
    SosigBody originalBody;
    List<StoreBox> inventory;
    StoreBox[] originals;
    int[] quantities;
    (string Item,string Section,int Price)[] listed,saved;

    static (string Item,string Section,int Price)[] CopyStock(Store.SavedState state) =>
        state.boxes.Select(b=>(b.item.RefId,b.sectionID,b.price)).ToArray();

    (string Item,string Section,int Price)[] SavedStock()
    {
        var location=Singleton<StoreManager>.I.SaveDataLocation;
        if (!SaveManager.CurrentProfile.TryGetComponent<StoreManager.StoreSaveData>(
            location.Namespace,location.Name,out var data))
            throw new InvalidOperationException("No native store save component");
        return data.storeStates.TryGetValue(shop.storeDef,out var state) ? CopyStock(state) : null;
    }

    void RememberOriginal()
    {
        actor=merchant.Sosig;
        originalBody=actor.body;
        lastActor=actor.GetInstanceID();
        inventory=(List<StoreBox>)Get(shop,"boxesForSale");
        originals=inventory.ToArray();
        Require(registered==1 && originals.Length>0 && originals.Distinct().Count()==originals.Length &&
            originals.All(b=>b && b.Contents && b.ContentsQuantity>0),"Expected populated native Starter store");
        quantities=originals.Select(b=>b.ContentsQuantity).ToArray();
        listed=CopyStock(shop.SaveState());
        saved=SavedStock();
        CheckOriginal(true,true);
        Debug.Log($"[NativeStarter] original {Tag} raw=2 visible=True boxes={originals.Length} actor={lastActor}");
    }

    void CheckOriginal(bool visible,bool localStock)
    {
        Current();
        // The routed getter may intentionally see a different co-op decision.
        var location=Singleton<FlagManager>.I.SaveDataLocation;
        const string key="extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat";
        Require(SaveManager.CurrentProfile.TryGetComponent<FlagManager.FlagsSaveData>(
            location.Namespace,location.Name,out var flags) &&
            flags.Flags.Where(p=>p.Key.RefId==key).Select(p=>p.Value).SequenceEqual(new[]{2}),
            "Native Starter progress changed");
        var hubNpc=main.GetType().Assembly.GetType("RetubedCoop.HubNpc",true);
        bool suppressed=(bool)AccessTools.Method(hubNpc,"SuppressedActor").Invoke(null,new object[]{actor});
        Require(actor && !actor.Dead && !actor.inGrinder && originalBody && originalBody.sosig==actor &&
            merchant.Sosig==actor && actor.body==originalBody && actor.enabled==visible && suppressed!=visible &&
            SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,merchant))==registered &&
            shop.gameObject.activeSelf==visible && shop.isActiveAndEnabled==visible && merchant.isActiveAndEnabled==visible &&
            (!visible || (merchant.Alive && actor.isActiveAndEnabled && !shop.DisallowCheckout())) &&
            tills.All(t=>t.didStart && t.isActiveAndEnabled==visible),"Expected original native seller and tills");
        Require(ReferenceEquals(Get(shop,"boxesForSale"),inventory) && inventory.SequenceEqual(originals) &&
            originals.All(b=>b && b.store==shop && b.Contents && !b.Purchased && b.Purchasable &&
                b.gameObject.activeSelf==localStock && b.isActiveAndEnabled==localStock) &&
            originals.Select(b=>b.ContentsQuantity).SequenceEqual(quantities) &&
            listed.Length==originals.Length && listed.SequenceEqual(CopyStock(shop.SaveState())),
            "Original native boxes changed");
        var current=SavedStock();
        Require(saved==null ? current==null : current!=null && saved.SequenceEqual(current),
            "Original saved inventory changed");
    }

    // The swap uses one archived host rescue. Both native profiles start locked.
    static readonly string[] Merchants={"Starter","Pocket","Fashion","Hoarding"};
    int target;
    string Target => Merchants[target];
    uint TargetBit => 2u<<target;
    static string Suffix(int i) => $"{i}_{Merchants[i]}Meat";
    static string StoreKey(int i) => "extref://footlong.base/Store/"+(i==0?"Store_Starter":"StoreHub_"+Suffix(i));
    (Store Shop,SosigNPCSpawner Npc,int Count)[] gated;

    bool CaptureGated(Scene current)
    {
        var stores=Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Where(s=>s && s.gameObject.scene==current).ToArray();
        gated=new (Store,SosigNPCSpawner,int)[Merchants.Length];
        for (int i=0;i<gated.Length;i++)
        {
            var root=stores.SingleOrDefault(s=>s.storeDef.RefId==StoreKey(i));
            if (!root || !Runtime("Ready",root)) return false;
            var npc=(SosigNPCSpawner)Get(root,"merchant");
            int count=SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,npc));
            Require(npc && count<=1,"Missing or duplicate native merchant");
            gated[i]=(root,npc,count);
        }
        return true;
    }

    void CheckGated(uint mask)
    {
        var location=Singleton<FlagManager>.I.SaveDataLocation;
        Require(SaveManager.CurrentProfile.TryGetComponent<FlagManager.FlagsSaveData>(
            location.Namespace,location.Name,out var flags),"Missing native merchant data");
        for (int i=0;i<gated.Length;i++)
        {
            var (root,npc,count)=gated[i];
            bool visible=(mask & (2u<<i))!=0;
            string key="extref://footlong.base/FacilityFlag/FoundMerchant_"+Suffix(i);
            string identity="extref://footlong.base/"+(i==0?"":"NPCIdentity/")+"ID_"+Merchants[i]+"Meat";
            Require(root && root.gameObject.scene.handle==scene && root.storeDef.RefId==StoreKey(i) &&
                root.storeDef.TryGetAsset(out var def) && def.facilityFlag.RefId==key &&
                !flags.Flags.Keys.Any(k=>k.RefId==key) && Runtime("Ready",root) &&
                root.gameObject.activeSelf==visible && root.isActiveAndEnabled==visible &&
                npc && ReferenceEquals(npc,Get(root,"merchant")) && npc.identity.RefId==identity &&
                npc.GetComponentInParent<Store>(true)==root && npc.isActiveAndEnabled==visible &&
                SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,npc))==(visible?1:count) &&
                (visible ? npc.Sosig && npc.Alive && npc.Sosig.isActiveAndEnabled : !npc.Sosig),
                "Unexpected native merchant state: "+Merchants[i]);
            var checkouts=root.GetComponentsInChildren<StoreCheckOut>(true);
            Require(checkouts.Length==2 && checkouts.Count(t=>t.type==StoreCheckOut.Type.Static)==1 &&
                checkouts.Count(t=>t.type==StoreCheckOut.Type.Handheld)==1 &&
                checkouts.All(t=>t && t.store==root && t.isActiveAndEnabled==visible && Runtime("Idle",t)),
                "Unexpected checkout state: "+Merchants[i]);
        }
        Require(gated[target].Shop==shop && gated[target].Npc==merchant && gated[target].Count==registered,
            "Changed selected merchant");
    }

    bool Baseline()
    {
        if (MainValue("station")==null) return false;
        var current=SceneManager.GetActiveScene();
        if (target!=0 && !CaptureGated(current)) return false;
        var found=Object.FindObjectsByType<Store>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .SingleOrDefault(s=>s && s.gameObject.scene==current && s.storeDef.RefId==StoreKey(target));
        if (!found || !Runtime("Ready",found)) return false;
        var npc=(SosigNPCSpawner)Get(found,"merchant");
        var pair=found.GetComponentsInChildren<StoreCheckOut>(true);
        if (nativeStarter)
        {
            if (!npc || !npc.Sosig || !npc.Sosig.body || !npc.Alive || !npc.Sosig.isActiveAndEnabled ||
                !SosigNPCSpawner.All.Contains(npc) || pair.Any(t=>!t || !t.didStart || !Runtime("Idle",t))) return false;
            Require(pair.Length==2 && pair.Count(t=>t.type==StoreCheckOut.Type.Static)==1 &&
                pair.Count(t=>t.type==StoreCheckOut.Type.Handheld)==1,"Wrong original Starter checkouts");
        }
        else Require(!found.gameObject.activeSelf && npc && !npc.Sosig && pair.Length==2 &&
            pair.All(t=>t && t.store==found && !t.isActiveAndEnabled && Runtime("Idle",t)),"Expected locked native "+Target);
        scene=current.handle;
        shop=found;
        merchant=npc;
        tills=pair;
        registered=SosigNPCSpawner.All.Count(n=>ReferenceEquals(n,npc));
        if (target!=0) CheckGated(0);
        if (nativeStarter) RememberOriginal();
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
            "Old "+Target+" projection leaked into the opposite role");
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

    // This option replaces the first Disconnect and second manual join with
    // normal campaign departure, extraction and the automatic Hub reconnect.
    const int TravelSeed=-2000510018;
    bool travel, launched, inFacility, pulled;
    int firstStore, firstMerchant;
    float enteredAt;
    Guid returnRoom;
    FacilityPanel panel;
    long opened, approached;
    Footlong.Volume panelArea;

    int StarterValue()
    {
        const string key="extref://footlong.base/FacilityFlag/FoundMerchant_0_StarterMeat";
        var flag=ContentLoadManager.GetAssetsOfType<FacilityFlagDef>().Single(f=>f && f.RefId.RefId==key);
        int value=FlagManager.GetFlagValue(flag);
        Require(value==(guest?1:2),"Changed Starter flag during menu travel");
        return value;
    }

    void LaunchCampaign()
    {
        if (guest || launched || clock.ElapsedMilliseconds-observed<1000 || Receive("Guest","active")==null) return;
        if (!panel)
        {
            panel=Object.FindFirstObjectByType<FacilityPanel>(FindObjectsInactive.Include);
            Require(panel && panel.gameObject.scene.handle==scene,"Missing campaign panel");
            // The panel canvas is controlled by the native proximity volume.
            // Move only the isolated desktop host and let Awake/Start run.
            var ui=Object.FindObjectsByType<UIVolume>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                .Single(v=>Get(v,"canvas") is Canvas c && c && panel.transform.IsChildOf(c.transform));
            panelArea=ui.GetComponent<Footlong.Volume>();
            var player=Singleton<Player>.I;
            var center=panelArea.transform.TransformPoint(panelArea.shape==Footlong.Volume.Shape.Box ?
                panelArea.boxBounds.center : panelArea.shapeCenter);
            Require(ui.isActiveAndEnabled && panelArea.ContainsPoint(center),"Missing active panel volume");
            var target=new Vector3(center.x,player.Head.position.y,center.z);
            if (!panelArea.ContainsPoint(target)) target=center;
            player.Teleport(player.transform.position+target-player.Head.position,player.transform.forward);
            approached=clock.ElapsedMilliseconds;
            return;
        }
        if (opened==0)
        {
            Require(clock.ElapsedMilliseconds-approached<8000,
                $"Panel approach failed: inside={panelArea.ContainsPoint(Singleton<Player>.I.Head.position)} active={panel.isActiveAndEnabled} started={panel.didStart}");
            if (!panelArea.ContainsPoint(Singleton<Player>.I.Head.position) || !panel.isActiveAndEnabled ||
                !panel.didStart || panel.SaveData==null) return;
            panel.GoToCampaignScreen();
            opened=clock.ElapsedMilliseconds;
            return;
        }
        var screen=Get(panel,"_currentScreen") as FacilityCampaignScreen;
        long elapsed=clock.ElapsedMilliseconds-opened;
        if (elapsed>=15000)
            throw new TimeoutException($"Campaign screen not ready: panel={panel.isActiveAndEnabled} screen={screen} active={screen && screen.isActiveAndEnabled} started={screen && screen.didStart} campaign={(screen ? Get(screen,"_campaign") : null)} loadout={(screen ? Get(screen,"_loadout") : null)}");
        if (!screen || !screen.didStart || elapsed<500) return;
        // A new profile may have no saved choice and the campaign list
        // need not have been opened. Select via its normal change event.
        if (Get(screen,"_campaign")==null)
        {
            var mainCampaign=ContentLoadManager.GetAssetsOfType<FacilityCampaign>()
                .Single(c=>c && c.RefId.ToString()=="extref://footlong.base/FCampaign_Main");
            ((CampaignList)Get(screen,"_campaignList")).SetCampaign(mainCampaign);
            return;
        }
        var chosen=(FacilityLoadout)Get(screen,"_loadout");
        if (!chosen || chosen.paid || !chosen.IsUnlocked())
        {
            var campaignMode=ContentLoadManager.GetAssetsOfType<FacilityGameMode>()
                .Single(m=>m && m.RefId.ToString()=="extref://footlong.base/FacilityGameMode/FGM_Campaign");
            var free=campaignMode.GetLoadouts().Select(item=>item.GetAsset())
                .First(item=>item && !item.paid && item.IsUnlocked() && item.source==FacilityLoadout.Source.Procedural);
            ((LoadoutList)Get(screen,"_loadoutList")).SetValue(free);
            return;
        }
        if (!screen.ReadyToGrind()) return;
        var config=screen.GetConfig();
        var loadout=config.GetLoadout();
        var mode=config.GetMode();
        Require(config.isMultiLevelRun && config.campaign.RefId=="extref://footlong.base/FCampaign_Main" &&
            config.mode.RefId=="extref://footlong.base/FacilityGameMode/FGM_Campaign" &&
            mode && loadout && !loadout.paid && loadout.IsUnlocked(),"Expected free unlocked campaign loadout");
        config.randomizeSeed=false;
        config.seed=TravelSeed;
        launched=true;
        Debug.Log($"[MenuTravel] launch role=Host seed={TravelSeed} free=True");
        panel.GoToFacility(config,mode);
    }

    void CheckFacility(object session)
    {
        var level=Singleton<Facility>.I;
        if (!level || !level.levelGen.DoneGenerating || level.State!=Facility.GameState.Playing ||
            !(bool)Get(session,"Playing") || Tracks(session).Count!=1 || MainValue("player")==null) return;
        var run=Facility.Run;
        Require(run!=null && run.seed==TravelSeed && run.GetCurrentLevel().level.RefId==
            "extref://footlong.base/FLevel_Bunker1_UpperReach" && level.gameObject.scene.handle!=scene &&
            !(bool)Get(session,"StarterRoomEligible") && (int)Get(session,"StageNumber")==0 &&
            !shop && !merchant && !actor && !parts.Any(p=>p) && !tills.Any(t=>t) &&
            Runtime("IsBound",(object)null) && !Runtime("ReadyForSales") && !Runtime("Pending"),
            "Unexpected campaign stage or leaked Hub projection");
        if (!inFacility)
        {
            int count=level.levelGen.level.layout.rooms.Count(r=>r.profile &&
                r.profile.RefId.RefId=="extref://footlong.base/Room_Bunker_NPC_StarterMeat");
            Require(count==0,"Unexpected rescue room for saved merchant");
            int starter=StarterValue();
            inFacility=true;
            enteredAt=Time.time;
            Debug.Log($"[MenuTravel] facility role={role} stage=0 starter={starter} eligible=False rooms=0");
        }
        // The native starter kit runs on the game clock on both machines.
        if (Time.time-enteredAt<12f) return;
        if (!facilityReady)
        {
            Send("facility",token);
            facilityReady=true;
        }
        if (guest || pulled || Receive("Guest","facility")==null) return;
        var exits=(IEnumerable)Get(MainValue("campaign"),"exits");
        var exit=exits.Cast<object>().FirstOrDefault(e=>Get(e,"Level")==null && (bool)Get(e,"Available"));
        Require(exit!=null,"No unlocked return grinder on this stage");
        var grinder=(SosigGrinder)Get(exit,"Grinder");
        uint id=(uint)Get(exit,"Id");
        Require(id!=0 && grinder && grinder.isActiveAndEnabled && !grinder.Locked &&
            grinder.gameObject.scene==level.gameObject.scene,"Invalid native Hub handle");
        pulled=true;
        Debug.Log($"[MenuTravel] pull role=Host exit={id} available=True");
        grinder.GrindPlayer();
        Require((bool)Get(session,"Returning") && (bool)Get(session,"Extracted"),"Host extraction was not accepted");
    }

    bool facilityReady;
    bool InTransit()
    {
        var session=MainValue("session");
        if (session==null)
        {
            Require(returnRoom!=Guid.Empty && MainValue("pendingShopReturn")!=null,"Lost campaign during return");
            return true;
        }
        Require(!(bool)Get(session,"Sandbox") && !(bool)Get(session,"TravelFailed"),"Campaign travel failed");
        var key=new Guid((byte[])Get(session,"session"));
        if (key==firstRoom)
        {
            if (Get(session,"CampaignSeed")==null)
            {
                Require(!inFacility && returnRoom==Guid.Empty,"Lost campaign seed");
                LaunchCampaign();
                return launched;
            }
            Require((guest || launched) && Equals(Get(session,"CampaignSeed"),TravelSeed),"Wrong opening seed");
            if ((bool)Get(session,"Returning"))
            {
                var next=(Guid)Get(session,"ReturnSession");
                Require(inFacility && facilityReady && (guest || pulled) && (bool)Get(session,"Extracted") &&
                    next!=Guid.Empty && next!=firstRoom && (returnRoom==Guid.Empty || returnRoom==next),
                    "Unexpected return or wipe");
                returnRoom=next;
            }
            else CheckFacility(session);
            return true;
        }
        Require(key==returnRoom && returnRoom!=Guid.Empty && (bool)MainValue("returned") &&
            (bool)MainValue("successfulReturn") && Get(session,"CampaignSeed")==null,"Wrong return route");
        if (MainValue("station")==null || !Runtime("Projecting",session,!guest)) return true;
        // The new observer can bind before the station gets its first Update.
        // Inspect the actual captured pre-projection state, never relock it here.
        var scope=AccessTools.Field(runtime,"bound").GetValue(null);
        var slots=(IEnumerable)AccessTools.Field(scope.GetType(),"slots").GetValue(scope);
        var starter=slots.Cast<object>().Single(s=>(uint)Get(s,"Bit")==2u);
        var nextShop=(Store)Get(starter,"Shop");
        var nextMerchant=(SosigNPCSpawner)Get(starter,"Npc");
        var current=SceneManager.GetActiveScene();
        Require(!(bool)Get(starter,"Visible") && nextShop && nextMerchant && current.handle!=scene &&
            nextShop.gameObject.scene==current && nextShop.GetInstanceID()!=firstStore &&
            nextMerchant.GetInstanceID()!=firstMerchant && !shop && !merchant && !actor &&
            !parts.Any(p=>p),"Reopened wrong Hub or leaked original seller");
        shop=nextShop;
        merchant=nextMerchant;
        scene=current.handle;
        tills=(StoreCheckOut[])Get(starter,"Tills");
        Require(tills.Length==2,"Changed Starter checkout count");
        registered=(bool)Get(starter,"Registered")?1:0;
        cycle=2;
        active=false;
        codeSent=true;
        return false;
    }

    void TravelIdentity(object session,ulong here,ulong there)
    {
        var profile=(Guid)((IDictionary)Get(session,"profiles"))[here];
        var scope=(Guid)Get(session,"UploadScope");
        var key=new Guid((byte[])Get(session,"session"));
        Require(profile!=Guid.Empty && scope!=Guid.Empty && key!=Guid.Empty &&
            (MainValue("hostFlags")==null)==guest && (MainValue("guestProjection")!=null)==guest &&
            (bool)Get(session,"WatchingMenuBoard")==guest,"Invalid travel identity or role");
        StarterValue();
        if (cycle==1)
        {
            firstProfile=profile;
            firstCampaign=scope;
            firstRoom=key;
            firstStore=shop.GetInstanceID();
            firstMerchant=merchant.GetInstanceID();
        }
        else Require(profile==firstProfile && scope==firstCampaign && key==returnRoom &&
            local!=there && peer!=here,"Campaign profile changed or stale stream");
    }

    void Observe(object session)
    {
        Require(connected && (bool)MainValue("guest")==guest &&
            IPAddress.Loopback.Equals(((IPEndPoint)Get(session,"LocalEndpoint")).Address),"Unexpected menu transport");
        var host=(IPEndPoint)Get(session,"HostEndpoint");
        Require(guest ? host!=null && IPAddress.Loopback.Equals(host.Address) : host==null,"Unexpected connection");
        if (Swapped && !nativeStarter) CheckLocked();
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
            if (nativeStarter)
                Require(actor && merchant.Sosig==actor && actor.body==originalBody && !actor.Dead &&
                    shop.isActiveAndEnabled!=Swapped && actor.enabled!=Swapped,"Original Starter changed while connected");
            if (Swapped)
                Require(Equals(Get(MainValue("wrist"),"ShopMask"),0u) &&
                    (!guest || Equals(Get(session,"appliedMenu"),0u)),"Changed locked menu decision");
            else Require(actor && merchant.Sosig==actor && merchant.Alive && shop.isActiveAndEnabled,"Lost projected merchant");
            return;
        }
        var tracks=Tracks(session);
        uint mask=Swapped?0u:TargetBit;
        if ((swapRoles || travel) && ((Guid)Get(session,"UploadScope")==Guid.Empty ||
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
        if (target!=0) CheckGated(mask);
        if (swapRoles) CheckIdentity(session,here,there);
        if (travel) TravelIdentity(session,here,there);
        if (nativeStarter) CheckOriginal(!Swapped,false);
        local=here;
        peer=there;
        if (!Swapped && !nativeStarter)
        {
            actor=merchant.Sosig;
            Require(actor.GetInstanceID()!=lastActor,"Reused retired merchant");
            lastActor=actor.GetInstanceID();
            parts=actor.body.links.Cast<Object>().Concat(actor.body.wearing.Cast<Object>()).Append(actor.body).ToArray();
        }
        observed=clock.ElapsedMilliseconds;
        active=true;
        Debug.Log($"[MenuShop] active {Tag} {Native} actor={(Swapped && !nativeStarter?0:lastActor)} tills=2");
        if (target!=0) Debug.Log($"[MenuMerchant] active {Tag} target={Target} bit={TargetBit} mask={mask} registered={registered}");
        if (Swapped) Debug.Log($"[MenuShop] PASS swapped {Tag} profile=True fresh=True mask=0 stash=0 balance=0");
        if (travel && cycle==2) Debug.Log($"[MenuTravel] PASS returned role={role} fresh=True profile=True campaign=True mask=2");
        if (nativeStarter) Debug.Log($"[NativeStarter] active {Tag} raw=2 visible={!Swapped} boxes={originals.Length}");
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

    // Observe actual native shutdown, never call Save or a lifecycle method.
    bool activeQuit,quitRequested,quitEntered,quitExited,quitFinished;
    int saveAttempts,quitWrites;
    object quitSession,quitOrders;
    string checkpoint,priorHash,savedHash;

    void WatchQuit(string root)
    {
        checkpoint=Path.Combine(root,"coop","slot-1","WorkOrders.json.gz");
        var plugin=main.GetType();
        var orders=plugin.Assembly.GetType("RetubedCoop.CampaignOrders",true);
        HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(MenuExercise72),name);
        patch.Patch(AccessTools.Method(plugin,"OnApplicationQuit"),Hook(nameof(BeginQuit)),Hook(nameof(EndQuit)));
        patch.Patch(AccessTools.Method(orders,"Save",new[]{typeof(long),typeof(bool)}),
            Hook(nameof(CountSave)),Hook(nameof(Saved)));
        patch.Patch(AccessTools.Method(plugin,"OnDestroy"),postfix:Hook(nameof(FinishQuit)));
    }

    string CheckpointHash(string suffix="")
    {
        var file=new FileInfo(checkpoint+suffix);
        Folder(file.Directory);
        Require(file.Exists && file.Length>0 && (file.Attributes & FileAttributes.ReparsePoint)==0,
            "Missing or unsafe host checkpoint");
        using var stream=file.OpenRead();
        using var hash=System.Security.Cryptography.SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
    }

    void QuitConnected()
    {
        if (quitRequested) return;
        var session=MainValue("session");
        Require(session!=null && !closing && connected && cycle==1 && !retired,"Lost room before active quit");
        Observe(session);
        if (guest)
        {
            if (Receive("Host","quit")==null) return;
            Send("quit",token);
            Debug.Log($"[MenuQuit] PASS {Tag} host=True");
        }
        else
        {
            if (clock.ElapsedMilliseconds-observed<700 || Receive("Guest","active")==null) return;
            Require(Tracks(session).Count==1 && Tracks(session).Contains(peer) &&
                Runtime("ReadyForSales") && Runtime("Projecting",session,true),"Missing connected guest");
            quitSession=session;
            quitOrders=MainValue("orders");
            Require(quitOrders!=null && Same((string)Get(quitOrders,"path")+".json.gz",checkpoint),
                "Unexpected host checkpoint");
            Debug.Log($"[MenuQuit] request {Tag} connected=True");
        }
        quitRequested=true;
        running=false;
        Application.Quit();
    }

    // Do not throw from an observer into production shutdown or save code.
    static void InspectQuit(Action<MenuExercise72> inspect)
    {
        var test=owner;
        if (ReferenceEquals(test,null) || !test.quitRequested || test.guest || test.quitFinished) return;
        try { inspect(test); }
        catch(Exception error)
        {
            test.quitFinished=true;
            Debug.LogError("[MenuQuit] Failed shutdown observation: "+error);
        }
    }

    static void BeginQuit(object __instance) => InspectQuit(t=>
    {
        Require(!t.quitEntered && ReferenceEquals(__instance,t.main) &&
            ReferenceEquals(t.quitSession,t.MainValue("session")) &&
            ReferenceEquals(t.quitOrders,t.MainValue("orders")) &&
            Tracks(t.quitSession).Count==1 && Tracks(t.quitSession).Contains(t.peer),
            "Quit did not begin in the connected room");
        t.priorHash=t.CheckpointHash();
        t.quitEntered=true;
    });

    static void CountSave(object __instance,bool __1) => InspectQuit(t=>
    {
        if (!t.quitEntered) return;
        Require(!t.quitExited && ReferenceEquals(__instance,t.quitOrders) && __1 && ++t.saveAttempts==1,
            "Unexpected checkpoint attempt during shutdown");
    });

    static void Saved(bool __result) => InspectQuit(t=>
    {
        if (t.quitEntered && __result) t.quitWrites++;
    });

    static void EndQuit() => InspectQuit(t=>
    {
        Require(t.quitEntered && !t.quitExited && t.saveAttempts==1 && t.quitWrites==1 &&
            (bool)Get(t.quitOrders,"quitSaved"),"Missing successful forced quit checkpoint");
        t.savedHash=t.CheckpointHash();
        t.quitExited=true;
    });

    static void FinishQuit(object __instance) => InspectQuit(t=>
    {
        Require(ReferenceEquals(__instance,t.main) && t.quitExited && t.MainValue("session")==null &&
            t.MainValue("orders")==null && t.MainValue("storage")==null && t.MainValue("discovery")==null &&
            t.CheckpointHash()==t.savedHash && t.CheckpointHash(".bak")==t.priorHash,
            "Unexpected host teardown or checkpoint rotation");
        t.Send("quit",t.token);
        Debug.Log($"[MenuQuit] PASS {t.Tag} saves={t.quitWrites} teardown=0 before={t.priorHash} after={t.savedHash}");
        t.quitFinished=true;
    });

    void Retire()
    {
        if (scannerHand) { WaitForScanner(); return; }
        if (MainValue("session")!=null || Runtime("Pending") || (!nativeStarter && (actor || parts.Any(p=>p)))) return;
        Current();
        Require(MainValue("discovery")==null && MainValue("stores")==null && MainValue("wrist")==null &&
            MainValue("guestProjection")==null && !Runtime("Installed",true) && !Runtime("Installed",false) &&
            !Runtime("ReadyForSales") && Runtime("IsBound",(object)null),"Failed to restore menu");
        if (nativeStarter)
        {
            CheckOriginal(true,true);
            if (restoredFrame<0) restoredFrame=Time.frameCount;
            if (Time.frameCount==restoredFrame) return;
        }
        else Require(!merchant.Sosig && !shop.gameObject.activeSelf && tills.All(t=>!t.isActiveAndEnabled),
            "Projected shop survived retirement");
        if (swapRoles || travel)
        {
            if (!nativeStarter) CheckLocked();
            Require(MainValue("storage")==null && MainValue("hostFlags")==null && MainValue("orders")==null,
                "Session-specific host state survived disconnect");
        }
        if (!retired)
        {
            if (nativeStarter)
            {
                Debug.Log($"[MenuShop] PASS retired {Tag} {Native} neutral=True original=True tills=2");
                Debug.Log($"[NativeStarter] PASS restored {Tag} raw=2 visible=True boxes={originals.Length}");
            }
            else Debug.Log($"[MenuShop] PASS retired {Tag} {Native} neutral=True actorGone=True tills=2");
            if (target!=0)
            {
                CheckGated(0);
                Debug.Log($"[MenuMerchant] PASS restored {Tag} target={Target} registered={registered} locked={gated.Length}");
            }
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
        restoredFrame=-1;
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
            Require(clock.ElapsedMilliseconds<(travel?285000:165000) && !File.Exists(Path.Combine(folder,"abort")),"Timed out or cancelled: "+Tag);
            Require(!Runtime("Faulted"),"Merchant fault");
            if (activeQuit && active) { QuitConnected(); return; }
            if (travel && cycle==1 && active && InTransit()) return;
            if (ReferenceEquals(shop,null) && !Baseline()) return;
            if (closing) Retire();
            else if (MainValue("session") is object session) Observe(session);
            else Require(!active,"Session disappeared");
        }
        catch(Exception e) { Fail(e); }
    }
}

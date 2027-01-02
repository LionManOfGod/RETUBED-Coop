using System;
using System.IO;
using System.Linq;
using System.Collections;
using BepInEx;
using HarmonyLib;
using Footlong;
using Footlong.Serialization;
using Footlong.Content;
using Footlong.FirearmModules;
using RetubedCoop;
using UnityEngine;

[BepInPlugin("coop.lab.disconnect","Disconnect test","1.0.0")]
[BepInDependency("lionmanofgod.coop")]
public class DisconnectTest : BaseUnityPlugin
{
    static string root, role;
    static SelfLoadingFirearm gun;
    static int shots;
    static bool held;
    static object Field(object p,string k) => AccessTools.Field(p.GetType(),k).GetValue(p);
    static object Call(object p,string k,params object[] args) => AccessTools.Method(p.GetType(),k).Invoke(p,args);
    static Type Inside(string k) => typeof(PresencePlugin).Assembly.GetType("RetubedCoop."+k,true);
    static void Need(bool ok,string note) { if(!ok) throw new InvalidOperationException(note); }
    void Awake()
    {
        root = Environment.GetEnvironmentVariable("RETUBED_COOP_AUTO_DIR");
        role = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_OWNSAVE");
        if (!Directory.Exists(root) || role!="host" && role!="guest" ||
            Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_RAID")!="levelhost") return;
        var h = new Harmony("coop.lab.disconnect");
        h.Patch(AccessTools.Method(typeof(PresencePlugin),role=="host"?"LevelLeaves":"LevelGoesOn"),
            prefix:new HarmonyMethod(typeof(DisconnectTest),nameof(Drive)));
        h.Patch(AccessTools.Method(typeof(FireControlGroup),"UpdateInput"),
            postfix:new HarmonyMethod(typeof(DisconnectTest),nameof(Pressure)));
        h.Patch(AccessTools.Method(typeof(FirearmBase),"Fire"),
            postfix:new HarmonyMethod(typeof(DisconnectTest),nameof(Count)));
        h.Patch(AccessTools.Method(typeof(InteractionHand),"Drop"),prefix:new HarmonyMethod(typeof(DisconnectTest),nameof(Drop)));
        Debug.Log("[AutoTest] armed "+role);
    }
    static void Drop(InteractionHand __instance)
    {
        if(gun && __instance.HoldingInteractable) Debug.Log("[AutoTest] drop "+Environment.StackTrace);
    }
    static void Count(FirearmBase __instance) { if(gun && __instance==gun) shots++; }
    static void Pressure(FireControlGroup __instance,ref float ___targetTriggerPos)
    {
        if(gun && gun.FireControlGroup==__instance)
            ___targetTriggerPos=__instance.Trigger.RemapTriggerInput(held ? 1f : 0f);
    }
    static bool Drive(PresencePlugin __instance,ref IEnumerator __result)
    {
        __result=Run(__instance);
        return false;
    }
    static IEnumerator Sync(string step,string value="ready")
    {
        string file=Path.Combine(root,role+step);
        File.WriteAllText(file+".tmp",value);
        File.Move(file+".tmp",file);
        string peer=Path.Combine(root,(role=="host"?"guest":"host")+step);
        float until=Time.realtimeSinceStartup+80;
        while(!File.Exists(peer)){Need(Time.realtimeSinceStartup<until,"peer absent "+step);yield return null;}
        Need(File.ReadAllText(peer)==value,"peer mismatch "+step);
    }
    static IEnumerator Run(PresencePlugin p)
    {
        bool host=role=="host";
        var c=Field(p,"campaign");
        var s=(PoseSession)Field(p,"session");
        ulong peer=s.Tracks.Keys.Single();
        int received=0;
        s.ShotReceived+=shot=>received++;
        yield return new WaitForSecondsRealtime(10);
        if(host){
            Call(c,"OpenLeaderTrial");
            yield return new WaitForSecondsRealtime(2);
            Call(c,"PullServerTrial",-2000510018);
        }
        for(int stage=0;stage<=1;stage++){
            float until=Time.realtimeSinceStartup+160;
            while(!(bool)Call(p,"InLevel",stage)){Need(Time.realtimeSinceStartup<until,"missing stage "+stage);yield return null;}
            yield return new WaitForSecondsRealtime(14);
            var player=(Player)Field(p,"player");
            var map=(string)AccessTools.Method(typeof(PresencePlugin),"LevelMap").Invoke(null,null);
            yield return Sync("map"+stage,map);
            Debug.Log("[AutoTest] matching stage "+stage+" "+map);
            AccessTools.Method(typeof(PresencePlugin),"WakeHands").Invoke(null,new object[]{player});
            var hand=player.RightInteractionHand;
            hand.doNotDrop.Set(120);
            Need(!hand.IsHoldingSomething || stage==1,"occupied");
            var arms=((IEnumerable)AccessTools.Property(Inside("BotGear"),"Arms").GetValue(null)).Cast<object>();
            var arm=arms.First(x=>((ItemDef)Field(x,"Gun")).name=="M4A1");
            var pos=player.Head.position+new Vector3(host?.48f:-.48f,-.2f,.4f);
            var rot=Quaternion.Euler(-65,0,0);
            void Move(Vector3 to)
            {
                var center=hand.ControllerRefTransform();
                var whole=hand.velocityEstimator.transform;
                whole.rotation=rot*Quaternion.Inverse(center.rotation)*whole.rotation;
                whole.position+=to-center.position;
            }
            Move(pos);
            gun=hand.HoldingInteractable ? hand.HoldingInteractable.Root.GetComponentInChildren<SelfLoadingFirearm>() : Items.SpawnItem((ItemDef)Field(arm,"Gun"),pos,rot).GetComponent<SelfLoadingFirearm>();
            gun.SetSafetyEngaged(false);
            gun.SetFiringMode(FireControlGroup.SelectorPositionType.FullAuto);
            var well=gun.GetMagazineWell(0);
            int count=(int)Field(arm,"Capacity");
            var mag=well.CurrentMagazine ? well.CurrentMagazine : Items.SpawnItem((ItemDef)Field(arm,"Mag"),pos,rot).GetComponent<Magazine>();
            var round=((ItemRoundDef)Field(arm,"Round")).Item;
            int seed=(host?751000:752000)+stage*10;
            gun.GetComponent<SerializableObjectRoot>().InstanceSeed=seed+1;
            mag.GetComponent<SerializableObjectRoot>().InstanceSeed=seed+2;
            mag.LoadWithRound(round,count);
            Need(well.CurrentMagazine==mag || well.TryInsertMagazine(mag,1,true),"cannot seat magazine");
            if(!hand.HoldingInteractable) hand.ForceGrab(gun.interactable.Root,gun.mainGrip,InteractionHand.GrabInput.Grip);
            // Keep the desktop gun at the controller without VR tracking.
            var body=gun.interactable.Root.Rigidbody;
            body.isKinematic=true;
            Debug.Log($"[AutoTest] held={hand.HoldingInteractable} root={gun.interactable.Root}");
            Debug.Log($"[AutoTest] seated {count} rounds");
            for(int i=0;i<(stage==0?4:1);i++){
                string id=stage+"-"+i;
                bool fire=stage==1 || i>=2 || (i==0)==host;
                if(!mag.RoundCount().Equals(count)) mag.LoadWithRound(round,count);
                int before=shots, incoming=received;
                long ack=s.AcknowledgedShots;
                var start=s.Accepted;
                yield return Sync("load"+id);
                float from=Time.realtimeSinceStartup;
                while(Time.realtimeSinceStartup-from<7){
                    var t=Time.realtimeSinceStartup-from;
                    Need(s.Playing && s.Tracks.ContainsKey(peer) && Field(p,"session")==s,"session lost "+id);
                    hand.doNotDrop.Set(120);
                    if(body && !body.isKinematic) body.isKinematic=true;
                    Move(pos+Vector3.right*.05f*Mathf.Sin(t*3));
                    Need(gun && hand.HoldingInteractable && hand.HoldingInteractable.Root==gun.interactable.Root,"rifle missing "+id+" "+t);
                    if(fire && t>.7f && t<1 && !gun.GetBarrel(0).chamber.Loaded()) gun.GetCyclicBolt(0).MoveBoltTo(1,.02f);
                    held=fire && t>1.5f && t<6;
                    yield return null;
                }
                held=false;
                yield return Sync("done"+id);
                yield return new WaitForSecondsRealtime(1);
                int n=shots-before;
                Debug.Log($"[AutoTest] {id} fire={fire} shots={n}/{count} remote={received-incoming} ack={s.AcknowledgedShots-ack} poses={s.Accepted-start} mag={mag.RoundCount()} mode={gun.GetFiringMode()}");
                Need(s.Accepted-start>20 && (!fire || n>=count-1),"no sustained fire or poses "+id);
                yield return Sync("shots"+id,(host?received-incoming:n).ToString());
                if(!host) Need(s.AcknowledgedShots-ack==n,"missing acknowledgment");
            }
            body.isKinematic=false;
            Call(p,"LetGoRight");
            Debug.Log("[AutoTest] PASS stage "+stage);
            yield return Sync("pass"+stage);
            string friend = stage == 0 ? (string)Call(s,"CodeOf",peer) : null;
            if(stage==0 && host){
                var exit=(SosigGrinder)AccessTools.Property(c.GetType(),"TrialNext").GetValue(c);
                Call(p,"StandAt",exit);
                yield return new WaitForSecondsRealtime(2);
                exit.GrindPlayer();
            }
            if(stage==0) yield return (IEnumerator)Call(p,"VerifyScoreboardFriend",peer,friend);
        }
        Debug.Log("[OwnTrial] PASS "+role+" sustained fire and second level");
        yield return Sync("end");
        yield return new WaitForSecondsRealtime(1);
        Application.Quit();
    }
}
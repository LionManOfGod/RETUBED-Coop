using System;
using System.Linq;
using Footlong;
using Footlong.VendOS.ChipR;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A copy of the Hub's vendo from before the game fills its screens. Each friend's vendo is made from it.
    internal static class VendoTemplate
    {
        private static GameObject machine;
        internal static readonly System.Reflection.FieldInfo Screen = AccessTools.Field(typeof(Vendo), "_vendOS");

        internal static void Watch() => SceneManager.sceneLoaded += (scene, mode) =>
        {
            try
            {
                var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "Scene");
                var source = root ? root.transform.Find("VendoMK1") : null;
                if (!source || !source.GetComponent<Vendo>()) return;
                var holder = new GameObject("RETUBED Multiplayer vendo template");
                holder.SetActive(false);
                SceneManager.MoveGameObjectToScene(holder, scene);
                machine = Object.Instantiate(source.gameObject, holder.transform);
                machine.name = "Friend's vendo";
                // Blueprints go into the vendo of whoever carries the chip. Uploads are shared already.
                foreach (var app in machine.GetComponentsInChildren<ChipR>(true)) app.enabled = false;
                foreach (var socket in machine.GetComponentsInChildren<CHIPSocket>(true)) Shut(socket);
                foreach (var port in machine.GetComponentsInChildren<Port_SynthCoil>(true)) Shut(port);
            }
            catch (Exception error) { machine = null; Debug.LogWarning("[Station] No copy of the vendo: " + error); }
        };

        private static void Shut(Behaviour part)
        {
            part.enabled = false;
            foreach (var trigger in part.GetComponentsInChildren<Collider>(true)) if (trigger.isTrigger) trigger.enabled = false;
        }

        internal static Vendo Make(Transform parent, Vector3 at, Quaternion turn)
        {
            if (!machine) throw new InvalidOperationException("There is no copy of the vendo.");
            return Object.Instantiate(machine, at, turn, parent).GetComponent<Vendo>();
        }
    }
}

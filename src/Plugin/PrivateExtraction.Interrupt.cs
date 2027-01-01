using System;
using System.IO;
using System.Text;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PrivateExtraction
    {
        // The disposable watcher stops the host after the durable deposit, before
        // the shared body is consumed or the transfer can acknowledge success.
        private void InterruptPurchase(uint id, bool pending = false, bool blocked = false)
        {
            string key = Environment.GetEnvironmentVariable("RETUBED_COOP_TRADE_INTERRUPT");
            if (string.IsNullOrEmpty(key)) return;
            if (guest || !tradedTrial || id == 0 || id != trialGun || !FieldVendos.TrialProfile("Host") ||
                !Guid.TryParseExact(key,"D",out var profile) || profile == Guid.Empty ||
                key != profile.ToString("D") || key != Environment.GetEnvironmentVariable("RETUBED_COOP_SESSION"))
                throw new InvalidOperationException("Invalid interrupted trade host profile.");

            var folder = new DirectoryInfo(Environment.GetEnvironmentVariable("RETUBED_COOP_DATA"));
            var lab = folder.Parent.Parent.Parent;
            var proof = new DirectoryInfo(Path.Combine(lab.FullName,"interrupt-" + key));
            if (lab.Parent?.Name != "build" || !proof.Exists || (proof.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Missing isolated trade interruption directory.");

            if (blocked)
                Debug.Log($"[Tube] PASS held uncommitted purchase id={id} seed={storage.TradeParkSeed}");
            else if (pending)
                Debug.Log($"[Tube] PASS journaled extraction before replacement id={id} seed={storage.TradeParkSeed}");
            else
            {
                var saved = storage.ReopenTrialWithdrawal(storage.TradeParkOwner,true);
                var roots = ObjectSerialization.RestoreObjects(saved,point,Quaternion.identity);
                try
                {
                    var restored = roots?.Length == 3 && roots[0] ? Capture(roots[0]) : null;
                    if (restored?.Gun == null || !SameWeapon(restored,storage.TradeParkSnapshot))
                        throw new InvalidOperationException("Committed purchase changed before acknowledgement.");
                }
                finally
                {
                    if (roots != null)
                        foreach (var root in roots)
                            if (root)
                            {
                                root.SetActive(false);
                                UnityEngine.Object.Destroy(root);
                            }
                }
            }

            string marker = Path.Combine(proof.FullName,"committed");
            var bytes = Encoding.ASCII.GetBytes(key);
            using (var stream = new FileStream(marker + ".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                stream.Write(bytes,0,bytes.Length);
                stream.Flush(true);
            }
            Debug.Log($"[Tube] PASS {(blocked ? "blocked" : "committed")} before acknowledgement id={id} seed={storage.TradeParkSeed}");
            File.Move(marker + ".tmp",marker);
            System.Threading.Thread.Sleep(15000);
            throw new TimeoutException("Trade interruption watcher failed.");
        }
    }
}

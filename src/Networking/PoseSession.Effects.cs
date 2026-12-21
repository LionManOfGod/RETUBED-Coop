using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        public readonly struct TimedEffect
        {
            public readonly float Seconds, Magnitude;
            public TimedEffect(float seconds, float magnitude)
            {
                Seconds = seconds;
                Magnitude = magnitude;
            }

            internal bool Valid => Seconds >= 0 && Seconds <= 600 && Magnitude >= 0 && Magnitude <= 1 &&
                (Seconds == 0) == (Magnitude == 0);

            internal void Write(byte[] packet, int at)
            {
                PosePacket.WriteFloat(packet, at, Seconds);
                PosePacket.WriteFloat(packet, at+4, Magnitude);
            }

            internal static TimedEffect Read(byte[] packet, int at) =>
                new TimedEffect(PosePacket.ReadFloat(packet, at), PosePacket.ReadFloat(packet, at+4));
        }

        private readonly byte[] effectPacket = new byte[80];
        private uint effectSequence;
        private bool effectsReceived;
        public event Action<uint,TimedEffect,TimedEffect,TimedEffect,TimedEffect,TimedEffect> EffectsChanged;

        public bool PublishEffects(ulong player, uint cleanse, TimedEffect ghost, TimedEffect shield, TimedEffect gravity, TimedEffect ammo = default, TimedEffect quad = default)
        {
            if (host != null || !Playing || Sandbox || !routes.TryGetValue(player,out var endpoint) ||
                !ghost.Valid || !shield.Valid || !gravity.Valid || !ammo.Valid || !quad.Valid) return false;
            PosePacket.WriteHeader(effectPacket, session, room, 39, LocalId);
            PosePacket.Write(effectPacket,32,++effectSequence);
            PosePacket.Write(effectPacket,36,cleanse);
            ghost.Write(effectPacket,40);
            shield.Write(effectPacket,48);
            gravity.Write(effectPacket,56);
            ammo.Write(effectPacket,64);
            quad.Write(effectPacket,72);
            Send(effectPacket,endpoint,effectPacket.Length);
            return true;
        }

        private bool ReceiveEffects(int length)
        {
            if (host == null || !Playing || Sandbox ||
                !PosePacket.ReadHeader(incoming,length,session,room,39,effectPacket.Length,out var owner) ||
                owner != leader) return false;
            uint sequence = PosePacket.Read(incoming,32);
            if (effectsReceived && unchecked((int)(sequence-effectSequence)) <= 0) return false;
            var ghost = TimedEffect.Read(incoming,40);
            var shield = TimedEffect.Read(incoming,48);
            var gravity = TimedEffect.Read(incoming,56);
            var ammo = TimedEffect.Read(incoming,64);
            var quad = TimedEffect.Read(incoming,72);
            if (!ghost.Valid || !shield.Valid || !gravity.Valid || !ammo.Valid || !quad.Valid) return false;
            effectSequence = sequence;
            effectsReceived = true;
            EffectsChanged?.Invoke(PosePacket.Read(incoming,36),ghost,shield,gravity,ammo,quad);
            return true;
        }
    }
}

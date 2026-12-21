using System;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        private readonly byte[] slowPacket = new byte[40];
        private uint slowSequence;
        private bool slowReceived;
        public event Action<float> SlowdownChanged;

        public bool PublishSlowdown(float scale)
        {
            if (host != null || !Playing || Sandbox || !(scale >= .1f && scale <= 1f)) return false;
            PosePacket.WriteHeader(slowPacket,session,room,41,LocalId);
            PosePacket.Write(slowPacket,32,++slowSequence);
            PosePacket.WriteFloat(slowPacket,36,scale);
            Broadcast(slowPacket,LocalId,slowPacket.Length);
            return true;
        }

        private bool ReceiveSlowdown(int length)
        {
            if (host == null || !Playing || Sandbox ||
                !PosePacket.ReadHeader(incoming,length,session,room,41,slowPacket.Length,out var owner) ||
                owner != leader) return false;
            uint sequence = PosePacket.Read(incoming,32);
            float scale = PosePacket.ReadFloat(incoming,36);
            if (!(scale >= .1f && scale <= 1f) ||
                (slowReceived && unchecked((int)(sequence - slowSequence)) <= 0)) return false;
            slowReceived = true;
            slowSequence = sequence;
            SlowdownChanged?.Invoke(scale);
            return true;
        }

        public readonly struct TimedEffect
        {
            public readonly float Seconds, Magnitude;
            public TimedEffect(float seconds, float magnitude)
            {
                Seconds = seconds;
                Magnitude = magnitude;
            }

            internal bool Valid => Within(1);
            internal bool Within(float limit) => Seconds >= 0 && Seconds <= 600 && Magnitude >= 0 && Magnitude <= limit &&
                (Seconds == 0) == (Magnitude == 0);

            internal void Write(byte[] packet, int at)
            {
                PosePacket.WriteFloat(packet, at, Seconds);
                PosePacket.WriteFloat(packet, at+4, Magnitude);
            }

            internal static TimedEffect Read(byte[] packet, int at) =>
                new TimedEffect(PosePacket.ReadFloat(packet, at), PosePacket.ReadFloat(packet, at+4));
        }

        private readonly byte[] effectPacket = new byte[88];
        private uint effectSequence;
        private bool effectsReceived;
        public event Action<uint,TimedEffect,TimedEffect,TimedEffect,TimedEffect,TimedEffect,TimedEffect> EffectsChanged;

        public bool PublishEffects(ulong player, uint cleanse, TimedEffect ghost, TimedEffect shield, TimedEffect gravity, TimedEffect ammo = default, TimedEffect quad = default, TimedEffect muscle = default)
        {
            if (host != null || !Playing || Sandbox || !routes.TryGetValue(player,out var endpoint) ||
                !ghost.Valid || !shield.Valid || !gravity.Valid || !ammo.Valid || !quad.Valid || !muscle.Within(16)) return false;
            PosePacket.WriteHeader(effectPacket, session, room, 39, LocalId);
            PosePacket.Write(effectPacket,32,++effectSequence);
            PosePacket.Write(effectPacket,36,cleanse);
            ghost.Write(effectPacket,40);
            shield.Write(effectPacket,48);
            gravity.Write(effectPacket,56);
            ammo.Write(effectPacket,64);
            quad.Write(effectPacket,72);
            muscle.Write(effectPacket,80);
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
            var muscle = TimedEffect.Read(incoming,80);
            if (!ghost.Valid || !shield.Valid || !gravity.Valid || !ammo.Valid || !quad.Valid || !muscle.Within(16)) return false;
            effectSequence = sequence;
            effectsReceived = true;
            EffectsChanged?.Invoke(PosePacket.Read(incoming,36),ghost,shield,gravity,ammo,quad,muscle);
            return true;
        }
    }
}

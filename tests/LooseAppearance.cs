using RetubedCoop;

static partial class Program
{
    static void LooseAppearance()
    {
        var bytes = new byte[Appearance.MaxSnapshot];
        var key = new byte[16];
        var gear = new Appearance { Height = 1.8f, Count = Appearance.Capacity };
        var pose = new TrackedPose(0,0,0,0,0,0,1);
        for (int i = 0; i < gear.Count; i++)
        {
            gear.Items[i] = (uint)(100+i);
            gear.Mounts[i] = pose;
            gear.Scale[i] = 1;
        }
        int Encode() => gear.Encode(bytes,key,12,7,0,90);
        for (int loose = 0; loose <= gear.Count; loose++)
        {
            gear.LooseCount = loose;
            int length = Encode();
            uint packed = (uint)(gear.Count | ((loose % 8) << 5) | ((loose / 8) << 13));
            var decoded = new Appearance();
            Check(PosePacket.Read(bytes,44) == packed && decoded.Accept(bytes,length,0,90) &&
                decoded.LooseCount == loose && decoded.VisibleCount == gear.Count-loose &&
                decoded.GridCount == 0 && decoded.FittingCount == 0,
                "loose count occupies only the spare count and fitting bits: " + loose);
        }

        // One belt pocket, two stacks of two, two grid items, then 17 loose items.
        gear.LeftStack = gear.RightStack = gear.GridCount = 2;
        gear.LooseCount = 17;
        gear.Worn[3] = 91;
        gear.WearTokens[3] = 3;
        gear.PocketMasks[3] = 1;
        gear.Worn[4] = 92;
        gear.WearTokens[4] = 4;
        gear.PocketMasks[4] = (1u << 5) | (1u << 6);
        gear.FittingCount = 1;
        gear.Fittings[0] = new Appearance.Fitting { Parent = 0, ParentId = gear.Items[0], Item = 77, Pose = pose };
        int size = Encode();
        var parsed = new Appearance();
        Check(parsed.Accept(bytes,size,0,90) && parsed.Count == 24 && parsed.VisibleCount == 5 &&
            parsed.GridCount == 2 && parsed.LooseCount == 17 && parsed.FittingCount == 1 &&
            parsed.Fittings[0].Item == 77 && parsed.PocketMasks[4] == gear.PocketMasks[4],
            "loose suffix preserves pack, belt fitting and both hand stacks");
        for (int i = 0; i < parsed.Count; i++)
        {
            int side = i == 0 || i >= 5 ? -1 : i <= 2 ? 0 : 1;
            Check(parsed.Items[i] == gear.Items[i] && parsed.StackSide(i) == side && parsed.Loose(i) == (i >= 7),
                "visible, stacked, grid and loose item boundaries at " + i);
        }
        Check(!parsed.Loose(parsed.Count), "end of loose suffix is exclusive");

        void Reject(string reason)
        {
            Check(!new Appearance().Accept(bytes,size,0,90) &&
                !new Appearance().Accept(bytes,size,0,90,true), reason);
        }
        uint valid = PosePacket.Read(bytes,44);
        PosePacket.Write(bytes,44,valid | (1u << 15));
        Reject("reserved bit 15 is invalid even for relayed outfits");
        PosePacket.Write(bytes,44,valid | (1u << 13));
        Reject("loose count cannot exceed total item count");
        PosePacket.Write(bytes,44,valid | (2u << 5));
        Reject("loose and grid items cannot displace a hand stack beyond capacity");
        foreach (int index in new[] { 1, 4, 7, 23 })
        {
            gear.PocketMasks[3] = 1u | (1u << index);
            Encode();
            Reject("carrier cannot claim stack or loose index " + index);
        }
        gear.PocketMasks[3] = 1;
        gear.PocketMasks[4] = 1u << 5;
        Encode();
        Reject("pack must claim both grid slots before the loose suffix");
        gear.PocketMasks[4] |= 1u << 6;
        foreach (int index in new[] { 1, 4, 5, 6, 7, 23 })
        {
            gear.Fittings[0].Parent = (uint)index;
            gear.Fittings[0].ParentId = gear.Items[index];
            Encode();
            Reject("matching content cannot attach a fitting to a stack, grid or loose index " + index);
        }
    }
}

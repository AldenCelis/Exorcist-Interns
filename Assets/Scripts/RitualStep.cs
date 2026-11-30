using System;
using Unity.Netcode;

public enum StepType : byte
{
    PlaceCandle,    // amount = which candle circle (0, 1, 2)
    PourSalt,       // amount = how many pinches of salt around the centre
    LightIncense,   // amount unused
    RingBell,       // amount = how many rings
    SplashDemon     // amount = how many splashes that must land on the demon
}

// One step of the ritual, and also exactly what is written on one book page.
// Small and unmanaged so it can sit in a NetworkList.
public struct RitualStep : INetworkSerializable, IEquatable<RitualStep>
{
    public byte number;      // 1-based position in the ritual
    public byte total;       // how many steps this ritual has
    public StepType type;
    public byte amount;
    public byte variant;     // which phrasing the page uses
    public byte note;        // which margin note (255 = none)

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        byte typeByte = (byte)type;
        serializer.SerializeValue(ref number);
        serializer.SerializeValue(ref total);
        serializer.SerializeValue(ref typeByte);
        serializer.SerializeValue(ref amount);
        serializer.SerializeValue(ref variant);
        serializer.SerializeValue(ref note);
        type = (StepType)typeByte;
    }

    public bool Equals(RitualStep other)
    {
        return number == other.number && total == other.total && type == other.type
            && amount == other.amount && variant == other.variant && note == other.note;
    }

    public override bool Equals(object obj) => obj is RitualStep other && Equals(other);
    public override int GetHashCode() => (number << 24) ^ (total << 16) ^ ((byte)type << 8) ^ amount;
}

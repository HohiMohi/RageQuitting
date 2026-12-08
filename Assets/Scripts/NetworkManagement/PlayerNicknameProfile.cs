using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

[Serializable]
public struct PlayerNicknameProfile : INetworkSerializable, IEquatable<PlayerNicknameProfile>
{
    public ulong ClientId;
    public FixedString64Bytes Name;
    public byte Red;
    public byte Green;
    public byte Blue;

    public Color Color => new Color(Red / 255f, Green / 255f, Blue / 255f, 1f);

    public PlayerNicknameProfile(ulong clientId, string name, Color color)
    {
        ClientId = clientId;
        Name = new FixedString64Bytes(name ?? string.Empty);
        Red = ToByte(color.r);
        Green = ToByte(color.g);
        Blue = ToByte(color.b);
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref ClientId);
        serializer.SerializeValue(ref Name);
        serializer.SerializeValue(ref Red);
        serializer.SerializeValue(ref Green);
        serializer.SerializeValue(ref Blue);
    }

    public bool Equals(PlayerNicknameProfile other)
    {
        return ClientId == other.ClientId && Name.Equals(other.Name)
            && Red == other.Red && Green == other.Green && Blue == other.Blue;
    }

    public override bool Equals(object obj) => obj is PlayerNicknameProfile other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(ClientId, Name, Red, Green, Blue);

    public static bool operator ==(PlayerNicknameProfile left, PlayerNicknameProfile right) => left.Equals(right);
    public static bool operator !=(PlayerNicknameProfile left, PlayerNicknameProfile right) => !left.Equals(right);

    public static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(value) * 255f), 0, 255);
}

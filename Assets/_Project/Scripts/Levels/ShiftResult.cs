using System;
using Unity.Netcode;

namespace OverSmithed.Levels
{
    /// <summary>
    /// The result of a finished shift (CR-17): the team's coins and the stars they give (0 to 3). Made by the host when
    /// the shift ends and sent to every machine by <see cref="ShiftTimer"/>, so all show the same thing. Read by the
    /// results screen (UI-11) and the save (FLOW-7) through <see cref="ShiftTimer.Result"/>.
    /// </summary>
    public struct ShiftResult : INetworkSerializable, IEquatable<ShiftResult>
    {
        public int Coins;
        public int Stars;

        public ShiftResult(int coins, int stars)
        {
            Coins = coins;
            Stars = stars;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Coins);
            serializer.SerializeValue(ref Stars);
        }

        public bool Equals(ShiftResult other) => Coins == other.Coins && Stars == other.Stars;

        public override bool Equals(object obj) => obj is ShiftResult other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Coins, Stars);

        public override string ToString() => $"{Coins} coins, {Stars} star(s)";
    }
}

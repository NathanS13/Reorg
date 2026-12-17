using System.IO;

namespace Reorg.Sim;

/// <summary>Per-player debug avatars. Movement is intent (direction), applied every tick by the avatar system.</summary>
public sealed class Avatars
{
    public const int MaxPlayers = 5;
    public readonly bool[] Active = new bool[MaxPlayers];
    public readonly Fx[] X = new Fx[MaxPlayers];
    public readonly Fx[] Y = new Fx[MaxPlayers];
    public readonly sbyte[] Dx = new sbyte[MaxPlayers];
    public readonly sbyte[] Dy = new sbyte[MaxPlayers];

    /// <summary>What an avatar carries: one stack of one kind of item (item = type | grade &lt;&lt; 8). Count 0 means empty-handed.</summary>
    public const int MaxCarry = 40;
    public readonly int[] CarryItem = new int[MaxPlayers];
    public readonly byte[] CarryCount = new byte[MaxPlayers];

    public void WriteState(CanonSink s)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            s.WriteBool(Active[i]);
            s.WriteFx(X[i]); s.WriteFx(Y[i]); s.WriteI8(Dx[i]); s.WriteI8(Dy[i]);
            s.WriteI32(CarryItem[i]); s.WriteU8(CarryCount[i]);
        }
    }

    public void ReadState(CanonReader s)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            Active[i] = s.ReadBool();
            X[i] = s.ReadFx(); Y[i] = s.ReadFx();
            Dx[i] = s.ReadI8(); Dy[i] = s.ReadI8();
            if (Dx[i] < -1 || Dx[i] > 1 || Dy[i] < -1 || Dy[i] > 1) throw new InvalidDataException("avatar direction out of range");
            CarryItem[i] = s.ReadI32(); CarryCount[i] = s.ReadU8();
            if (CarryCount[i] > MaxCarry || (CarryCount[i] == 0) != (CarryItem[i] == 0)) throw new InvalidDataException("avatar carry out of range");
        }
    }
}

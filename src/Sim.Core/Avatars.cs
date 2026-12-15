using System.IO;

namespace Syndicate.Sim;

/// <summary>Per-player debug avatars. Movement is intent (direction), applied every tick by the avatar system.</summary>
public sealed class Avatars
{
    public const int MaxPlayers = 5;
    public readonly bool[] Active = new bool[MaxPlayers];
    public readonly Fx[] X = new Fx[MaxPlayers];
    public readonly Fx[] Y = new Fx[MaxPlayers];
    public readonly sbyte[] Dx = new sbyte[MaxPlayers];
    public readonly sbyte[] Dy = new sbyte[MaxPlayers];

    public void WriteState(CanonSink s)
    {
        for (int i = 0; i < MaxPlayers; i++)
        {
            s.WriteBool(Active[i]);
            s.WriteFx(X[i]); s.WriteFx(Y[i]); s.WriteI8(Dx[i]); s.WriteI8(Dy[i]);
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
        }
    }
}

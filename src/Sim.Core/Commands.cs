using System;
using System.Collections.Generic;

namespace Reorg.Sim;

public enum CommandType : byte
{
    None = 0,
    PlaceBuilding = 1,    // P0 = building type, P1 = x, P2 = y, P3 = rotation
    RemoveBuilding = 2,   // P0 = entity index, P1 = entity generation
    RotateBuilding = 3,   // P0 = entity index, P1 = entity generation, P2 = rotation
    ConfigureMachine = 4, // P0 = entity index, P1 = entity generation, P2 = recipe id
    MoveAvatar = 5,       // P0 = direction x, P1 = direction y (clamped to -1..1)
    PlantSeed = 6,        // P0 = x, P1 = y of one plot cell. The planter pays the seed cost. Needs the avatar within reach.
    Harvest = 7,          // P0 = x, P1 = y of a ripe plot cell. The crop goes onto the avatar's carry stack.
    Deposit = 8,          // P0 = x, P1 = y of a building. Moves the avatar's carried items into it as far as it takes them.
    Unlock = 9,           // P0 = unlock id. Charges the player's wallet once and opens that unlock's buildings and recipes for the player.

    Cheat = 10,           // P0 = cheat kind (World.CheatCash, CheatUnlockAll, CheatGive), P1.. = its values. Only a server started with AllowCheats forwards it.

    // Server-issued only (Player must be World.ServerPlayer). They keep joins and leaves inside the ordered stream.
    PlayerJoin = 250,     // P0 = slot, P1 = starting cash in cents (granted once per wallet)
    PlayerLeave = 251,    // P0 = slot
}

/// <summary>
/// One player intent. Payloads are integers only. The simulation validates every command and never trusts it.
/// Wire and replay format is exactly <see cref="WriteTo"/>: tick u32, player u8, seq u32, type u8, then four i32 payload
/// fields, 26 bytes in all. Unused payload fields are zero.
/// </summary>
public readonly struct Command
{
    public readonly uint Tick;
    public readonly byte Player;
    public readonly uint Seq;
    public readonly CommandType Type;
    public readonly int P0, P1, P2, P3;

    public Command(uint tick, byte player, uint seq, CommandType type, int p0 = 0, int p1 = 0, int p2 = 0, int p3 = 0)
    {
        Tick = tick; Player = player; Seq = seq; Type = type; P0 = p0; P1 = p1; P2 = p2; P3 = p3;
    }

    public static Command Place(uint tick, byte player, uint seq, ushort building, int x, int y, int rot = 0)
        => new(tick, player, seq, CommandType.PlaceBuilding, building, x, y, rot);
    public static Command Remove(uint tick, byte player, uint seq, EntityId id)
        => new(tick, player, seq, CommandType.RemoveBuilding, id.Index, id.Generation);
    public static Command Rotate(uint tick, byte player, uint seq, EntityId id, int rot)
        => new(tick, player, seq, CommandType.RotateBuilding, id.Index, id.Generation, rot);
    public static Command Move(uint tick, byte player, uint seq, int dx, int dy)
        => new(tick, player, seq, CommandType.MoveAvatar, dx, dy);
    public static Command Plant(uint tick, byte player, uint seq, int x, int y)
        => new(tick, player, seq, CommandType.PlantSeed, x, y);
    public static Command HarvestCell(uint tick, byte player, uint seq, int x, int y)
        => new(tick, player, seq, CommandType.Harvest, x, y);
    public static Command UnlockIt(uint tick, byte player, uint seq, int unlock)
        => new(tick, player, seq, CommandType.Unlock, unlock);
    public static Command DepositCarried(uint tick, byte player, uint seq, int x, int y)
        => new(tick, player, seq, CommandType.Deposit, x, y);

    public void WriteTo(CanonSink s)
    {
        s.WriteU32(Tick); s.WriteU8(Player); s.WriteU32(Seq); s.WriteU8((byte)Type);
        s.WriteI32(P0); s.WriteI32(P1); s.WriteI32(P2); s.WriteI32(P3);
    }

    public static Command Read(CanonReader r)
    {
        uint tick = r.ReadU32(); byte player = r.ReadU8(); uint seq = r.ReadU32(); var type = (CommandType)r.ReadU8();
        return new Command(tick, player, seq, type, r.ReadI32(), r.ReadI32(), r.ReadI32(), r.ReadI32());
    }

    public const int WireSize = 4 + 1 + 4 + 1 + 16;
}

/// <summary>A stable id: pool index plus a generation that changes every time the index is reused.</summary>
public readonly struct EntityId : IEquatable<EntityId>
{
    public readonly int Index;
    public readonly int Generation;
    public EntityId(int index, int generation) { Index = index; Generation = generation; }
    public static readonly EntityId None = new(-1, 0);
    public bool IsNone => Index < 0;
    public bool Equals(EntityId o) => Index == o.Index && Generation == o.Generation;
    public override bool Equals(object? obj) => obj is EntityId e && Equals(e);
    public override int GetHashCode() => Index;
    public static bool operator ==(EntityId a, EntityId b) => a.Equals(b);
    public static bool operator !=(EntityId a, EntityId b) => !a.Equals(b);
    public override string ToString() => IsNone ? "none" : Index + "g" + Generation;
}

/// <summary>Total order used before applying a tick: player id, then sequence number, then everything else as a tie-break.</summary>
public sealed class CommandOrder : IComparer<Command>
{
    public static readonly CommandOrder Instance = new();

    public int Compare(Command a, Command b)
    {
        int c = a.Player.CompareTo(b.Player); if (c != 0) return c;
        c = a.Seq.CompareTo(b.Seq); if (c != 0) return c;
        c = a.Type.CompareTo(b.Type); if (c != 0) return c;
        c = a.P0.CompareTo(b.P0); if (c != 0) return c;
        c = a.P1.CompareTo(b.P1); if (c != 0) return c;
        c = a.P2.CompareTo(b.P2); if (c != 0) return c;
        return a.P3.CompareTo(b.P3);
    }
}

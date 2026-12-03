using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fantasy.Helper;

namespace Fantasy.IdFactory;

/// <summary>
/// 表示一个唯一实体的ID。
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly struct EntityIdStruct
{
    // EntityId 高位 -> 低位 : 符号位(1) + Time(31) + SceneId(16) + Sequence(16) = 64 bits
    // +-----------+----------------------------------+----------------------+--------------------------------+
    // | 符号位(1) | Time(31) 秒                      | SceneId(16) 场景编号 | Sequence(16) 秒内序号          |
    // | 恒为 0    | 从 Epoch 起，约 68 年            | 范围：0～65535       | 每个 Scene、每个逻辑秒 65536 个 |
    // +-----------+----------------------------------+----------------------+--------------------------------+
    // 符号位恒为 0，所以 Id 永远是正数，客户端用有符号的 64 位整数就能传递。
    // 序号耗尽后，逻辑时间加 1 秒，序号归零；时钟回拨时保持逻辑时间不回退。

    /// <summary>
    /// 默认的 Time 起点：2026-01-01 00:00:00 UTC 的 Unix 秒数。
    /// </summary>
    internal const long DefaultEpoch = 1767225600L;

    internal const int TimeShift = 32;
    internal const uint MaskSequence = 0xFFFF;

    private const int SceneIdShift = 16;
    private const uint MaskSceneId = 0xFFFF;

    public readonly uint Time;                      // 自 Epoch 起的秒数。
    public readonly uint SceneId;
    public readonly uint Sequence;
    
    /// <summary>
    /// Time 的起点（Unix 秒），来自 Fantasy.jsonc 的 entityIdEpoch，没配置时是 <see cref="DefaultEpoch"/>。
    /// 上线后不能改，所有进程必须一致，否则会和已有的 Id 冲突。
    /// </summary>
    public static long Epoch { get; internal set; }

    public EntityIdStruct(uint time, uint sceneId, uint sequence)
    {
        // 为了最大化提升性能，不做边界判定，按照常理这个不可能溢出的。
        // 如果有需要的可以手动把下面的代码注释解除掉。
        // if (time > int.MaxValue)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(time), time, "Time cannot exceed 31 bits.");
        // }
        //
        // if (sceneId > MaskSceneId)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(sceneId), sceneId, "SceneId cannot exceed 65535.");
        // }
        //
        // if (sequence > MaskSequence)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(sequence), sequence, "Sequence cannot exceed 65535.");
        // }

        Time = time;
        SceneId = sceneId;
        Sequence = sequence;
    }

    public static implicit operator long(EntityIdStruct value)
    {
        return ((long)value.Time << TimeShift)
               | ((long)value.SceneId << SceneIdShift)
               | value.Sequence;
    }

    public static implicit operator EntityIdStruct(long entityId)
    {
        return new EntityIdStruct(GetTime(entityId), GetSceneId(entityId), GetSequence(entityId));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetTime(long entityId)
    {
        return (uint)(entityId >> TimeShift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetTime(ref long entityId)
    {
        return (uint)(entityId >> TimeShift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(long entityId)
    {
        return (uint)(entityId >> SceneIdShift) & MaskSceneId;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(ref long entityId)
    {
        return (uint)(entityId >> SceneIdShift) & MaskSceneId;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSequence(long entityId)
    {
        return (uint)entityId & MaskSequence;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSequence(ref long entityId)
    {
        return (uint)entityId & MaskSequence;
    }
}

public sealed class EntityIdFactory(uint sceneId)
{
    private long _lastTime;
    private uint _lastSequence;

    public long Create
    {
        get
        {
            var time = TimeHelper.Now / 1000 - EntityIdStruct.Epoch;

            if (time > _lastTime)
            {
                _lastTime = time;
                _lastSequence = 0;
            }
            else if (_lastSequence == EntityIdStruct.MaskSequence)
            {
                // if (_lastTime == int.MaxValue)
                // {
                //     throw new InvalidOperationException("EntityId exhausted.");
                // }
                // 序号耗尽，使用下一逻辑秒。
                // shortcut: 借用的未来秒数不落盘，持续超过每秒 65536 个后立刻重启的 Scene 可能生成重复的 Id；
                // 真有这种创建量时，启动后先等到真实时间追上上次的逻辑时间再创建。
                ++_lastTime;
                _lastSequence = 0;
            }
            else
            {
                ++_lastSequence;
            }

            return (_lastTime << EntityIdStruct.TimeShift)
                   | ((long)sceneId << 16)
                   | _lastSequence;
        }
    }
}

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
    // EntityId 高位 -> 低位 : Time(48) + SceneId(16) + Sequence(64) = 128 bits
    // +--------------------------------+-------------------------+-----------------------------------------+
    // | Time(48) 毫秒时间戳             | SceneId(16) 场景编号    | Sequence(64) 毫秒内序号                  |
    // | 从 1970 UTC 起，约 8920 年跨度  | 范围：0～65535          | 每个 Scene、每个逻辑毫秒最多 2^64 个序号 |
    // +--------------------------------+-------------------------+-----------------------------------------+
    // 序号容量约为 1.84 × 10^19 个，不代表实际生成速度。
    // 序号耗尽后，逻辑时间加 1 毫秒，序号归零；时钟回拨时保持逻辑时间不回退。
    
    internal const int TimeShift = 80;
    internal const ulong MaskTime = 0xFFFF_FFFF_FFFFUL;
    internal const ulong MaskSequence = ulong.MaxValue;
    
    private const int SceneIdShift = 64;
    private const uint MaskSceneId = 0xFFFF;
    
    public readonly ulong Time;                     // 自 1970-01-01 00:00:00 UTC 起的毫秒数。
    public readonly uint SceneId;
    public readonly ulong Sequence;
    
    public EntityIdStruct(ulong time, uint sceneId, ulong sequence)
    {
        // 为了最大化提升性能，不做边界判定，按照常理这个不可能溢出的。
        // 如果有需要的可以手动把下面的代码注释解除掉。
        // if (sceneId > MaskSceneId)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(sceneId), sceneId, "SceneId cannot exceed 65535.");
        // }
        //
        // if (time > MaskTime)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(time), time, "Time cannot exceed 48 bits.");
        // }

        Time = time;
        SceneId = sceneId;
        Sequence = sequence;
    }
    
    public static implicit operator UInt128(EntityIdStruct value)
    {
        return ((UInt128)value.Time << TimeShift)
               | ((UInt128)value.SceneId << SceneIdShift)
               | value.Sequence;
    }

    public static implicit operator EntityIdStruct(UInt128 entityId)
    {
        return new EntityIdStruct(
            (ulong)(entityId >> TimeShift),
            (uint)((entityId >> SceneIdShift) & MaskSceneId),
            (ulong)(entityId & MaskSequence));
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong GetTime(UInt128 entityId)
    {
        return (ulong)(entityId >> TimeShift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong GetTime(ref UInt128 entityId)
    {
        return (ulong)(entityId >> TimeShift);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(UInt128 entityId)
    {
        return (uint)((entityId >> SceneIdShift) & MaskSceneId);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(ref UInt128 entityId)
    {
        return (uint)((entityId >> SceneIdShift) & MaskSceneId);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong GetSequence(UInt128 entityId)
    {
        return (ulong)(entityId & MaskSequence);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong GetSequence(ref UInt128 entityId)
    {
        return (ulong)(entityId & MaskSequence);
    }
}

public sealed class EntityIdFactory(uint sceneId)
{
    private ulong _lastTime;
    private ulong _lastSequence;

    public UInt128 Create
    {
        get
        {
            var time = (ulong)TimeHelper.Now;

            if (time > _lastTime)
            {
                _lastTime = time;
                _lastSequence = 0;
            }
            else if (_lastSequence == EntityIdStruct.MaskSequence)
            {
                // if (_lastTime == EntityIdStruct.MaskTime)
                // {
                //     throw new InvalidOperationException("EntityId exhausted.");
                // }
                // 序号耗尽，使用下一逻辑毫秒。
                ++_lastTime;
                _lastSequence = 0;
            }
            else
            {
                ++_lastSequence;
            }

            return ((UInt128)_lastTime << EntityIdStruct.TimeShift)
                   | ((UInt128)sceneId << 64)
                   | _lastSequence;
        }
    }
}
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fantasy.IdFactory;

/// <summary>
/// 表示一个运行时的ID。
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly struct PeerIdStruct
{
    // PeerId 高位 -> 低位 : ProcessId(16) + SceneId(16) + Sequence(96) = 128 bits
    // +------------------+-------------------+-----------------------------+--------------------------------------------------+
    // | ProcessId(16) 最多65535个ProcessId | SceneId(16) 最多65535个SceneId | Sequence(96) 如果每秒生成 100 万个 ID，约 2510.6 万亿年
    // +------------------+-------------------+-----------------------------+--------------------------------------------------+
    
    private const int ProcessIdShift = 112;
    private const int SceneIdShift = 96;
    
    private const uint MaskProcessId = 0xFFFF;       
    private const uint MaskSceneId = 0xFFFF;         
    
    public readonly uint ProcessId;
    public readonly uint SceneId;
    public readonly UInt128 Sequence;
    
    private static readonly UInt128 MaskSequence = (UInt128.One << SceneIdShift) - UInt128.One;

    public PeerIdStruct(uint processId, uint sceneId) : this(processId, sceneId, UInt128.Zero) { }
    
    public PeerIdStruct(uint processId, uint sceneId, UInt128 sequence)
    {
        // 为了最大化提升性能，不做边界判定，按照常理这个不可能溢出的。
        // 因为参数都是配置表里拿到的，配置表在启动的时候已经做了边界判定了。
        // 如果有需要的可以手动把下面的代码注释解除掉。
        // if (processId > MaskProcessId)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(processId), processId, "ProcessId cannot exceed 65535.");
        // }
        //
        // if (sceneId > MaskSceneId)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(sceneId), sceneId, "SceneId cannot exceed 65535.");
        // }
        //
        // if (sequence > MaskSequence)
        // {
        //     throw new ArgumentOutOfRangeException( nameof(sequence), sequence, "Sequence cannot exceed 96 bits.");
        // }
        
        ProcessId = processId;
        SceneId = sceneId;
        Sequence = sequence;
    }
    
    public static implicit operator UInt128(PeerIdStruct value)
    {
        return ((UInt128)value.ProcessId << ProcessIdShift)
               | ((UInt128)value.SceneId << SceneIdShift)
               | value.Sequence;
    }

    public static implicit operator PeerIdStruct(UInt128 peerId)
    {
        return new PeerIdStruct(
            (uint)((peerId >> ProcessIdShift) & MaskProcessId),
            (uint)((peerId >> SceneIdShift) & MaskSceneId),
            peerId & MaskSequence);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetProcessId(UInt128 peerId)
    {
        return (uint)((peerId >> ProcessIdShift) & MaskProcessId);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetProcessId(ref UInt128 peerId)
    {
        return (uint)((peerId >> ProcessIdShift) & MaskProcessId);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(UInt128 peerId)
    {
        return (uint)((peerId >> SceneIdShift) & MaskSceneId);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint GetSceneId(ref UInt128 peerId)
    {
        return (uint)((peerId >> SceneIdShift) & MaskSceneId);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static UInt128 GetSequence(UInt128 peerId)
    {
        return peerId & MaskSequence;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static UInt128 GetSequence(ref UInt128 peerId)
    {
        return peerId & MaskSequence;
    }
}

public sealed class PeerIdFactory(uint processId, uint sceneId)
{
    private UInt128 _sequence;
    private readonly UInt128 _prefix = new PeerIdStruct(processId, sceneId, UInt128.Zero);
    
    public UInt128 Create()
    {
        // if (_sequence >= PeerIdStruct.MaskSequence)
        // {
        //     throw new InvalidOperationException("PeerId sequence exhausted.");
        // }
        // 为了最大化提升性能，不做边界判定，按照常理这个不可能溢出的。
        // 如果有需要的可以手动把上面的代码注释解除掉。
        return _prefix | ++_sequence;
    }
}
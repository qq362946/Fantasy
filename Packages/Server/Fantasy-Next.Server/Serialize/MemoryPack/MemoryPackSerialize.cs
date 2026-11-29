using System.Buffers;
using System.Runtime.CompilerServices;
using Fantasy.Assembly;
using Fantasy.Network;
using Fantasy.Stream;
using MemoryPack;

namespace Fantasy.Serialize;

public static class MemoryPackSerialize
{
    static MemoryPackSerialize()
    {
        MemoryPackFormatterProvider.Register(new IPAddressFormatter());
    }
    
    #region Deserialize

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(byte[] bytes)
    {
        return MemoryPackSerializer.Deserialize<T>(bytes)!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(NetworkPackStream packStream)
    {
        var span = new ReadOnlySpan<byte>(packStream.GetBuffer(), (int)packStream.Position,
            (int)(packStream.Length - packStream.Position));
        return MemoryPackSerializer.Deserialize<T>(span);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(Type type, byte[] bytes)
    {
        return MemoryPackSerializer.Deserialize(type, bytes);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(Type type, NetworkPackStream packStream)
    {
        var span = new ReadOnlySpan<byte>(packStream.GetBuffer(), (int)packStream.Position,
            (int)(packStream.Length - packStream.Position));
        return MemoryPackSerializer.Deserialize(type, span);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Deserialize<T>(byte[] bytes, int index, int count)
    {
        var span = new ReadOnlySpan<byte>(bytes, index, count);
        return MemoryPackSerializer.Deserialize<T>(span)!;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Deserialize(Type type, byte[] bytes, int index, int count)
    {
        var span = new ReadOnlySpan<byte>(bytes, index, count);
        return MemoryPackSerializer.Deserialize(type, span)!;
    }

    #endregion

    #region Serialize

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize(Type type, IMessage obj)
    {
        return MemoryPackSerializer.Serialize(type, obj);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte[] Serialize<T>(T @object)
    {
        return MemoryPackSerializer.Serialize(@object);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize<T>(T @object, IBufferWriter<byte> buffer)
    {
        MemoryPackSerializer.Serialize(buffer, @object);
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Serialize(Type type, IMessage @object, IBufferWriter<byte> buffer)
    {
        MemoryPackSerializer.Serialize(type, buffer, @object);
    }

    #endregion

    #region Clone

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Clone<T>(T t)
    {
        var bytes = MemoryPackSerializer.Serialize(t);
        return MemoryPackSerializer.Deserialize<T>(bytes)!;
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static object Clone(Type type, IMessage @object)
    {
        var bytes = MemoryPackSerializer.Serialize(type, @object);
        var span = new ReadOnlySpan<byte>(bytes, 0, bytes.Length);
        return MemoryPackSerializer.Deserialize(type, span);
    }

    #endregion
}
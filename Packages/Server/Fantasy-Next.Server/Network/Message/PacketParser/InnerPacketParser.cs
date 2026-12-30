using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Serialize;
using Fantasy.Stream;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network;

internal sealed class InnerPacketParser(Scene scene) : IMessageParser
{
    private bool _isDisposed;
    private int _headOffset;
    private int _bodySize;

    private Scene _scene = scene;
    private NetworkPackStream _packStream;
    private ParserState _state = ParserState.Head;
    
    private readonly byte[] _rentHeadBuff = ArrayPool<byte>.Shared.Rent(Packet.InnerPacketHeadLength);
    
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _packStream?.Return();
        _packStream = null;
        _headOffset = 0;
        _bodySize = 0;
        _scene = null;
        
        ArrayPool<byte>.Shared.Return(_rentHeadBuff);
        
        _state = ParserState.Head;
    }

    /// <summary>
    /// 从本次接收的有效数据中解析一条消息，buffer 返回尚未消费的部分。
    /// 不完整的包头和包体会保存到解析器自己的缓存中，不保留接收数组的引用。
    /// </summary>
    public bool Parse(ref Memory<byte> buffer, out NetworkPackStream packStream)
    {
        packStream = null;

        for (;;)
        {
            switch (_state)
            {
                case ParserState.Head:
                {
                    ReadOnlySpan<byte> header;

                    if (_headOffset == 0 && buffer.Length >= Packet.InnerPacketHeadLength)
                    {
                        // 完整包头直接解析，不复制到包头缓存。
                        header = buffer.Span.Slice(0, Packet.InnerPacketHeadLength);
                        buffer = buffer.Slice(Packet.InnerPacketHeadLength);
                    }
                    else
                    {
                        var count = Math.Min(buffer.Length, Packet.InnerPacketHeadLength - _headOffset);
                        buffer.Span.Slice(0, count).CopyTo(_rentHeadBuff.AsSpan(_headOffset, count));
                        buffer = buffer.Slice(count);
                        _headOffset += count;

                        if (_headOffset < Packet.InnerPacketHeadLength)
                        {
                            return false;
                        }

                        header = _rentHeadBuff.AsSpan(0, Packet.InnerPacketHeadLength);
                        _headOffset = 0;
                    }
                    
                    _bodySize = BinaryPrimitives.ReadInt32LittleEndian(header);
                    
                    if (_bodySize < -1 || _bodySize > Config.Network.MaxMessageSize)
                    {
                        throw new PacketParserException(
                            $"The packet body length is invalid. bodySize={_bodySize}, maxBodySize={Config.Network.MaxMessageSize}");
                    }
                    
                    _packStream = NetworkBufferPool.Rent(NetworkStreamSource.UnPack);
                    _packStream.ParseInnerHeader(header);
                    
                    if (_bodySize <= 0)
                    {
                        // 0 和 -1 都表示空包体，包头信息仍然交给 Session。
                        packStream = _packStream;
                        _packStream = null;
                        _bodySize = 0;
                        return true;
                    }

                    // 长度已校验，预留包体容量，避免分段写入时反复扩容。
                    if (_packStream.Capacity < _bodySize)
                    {
                        _packStream.Capacity = _bodySize;
                    }

                    _state = ParserState.Body;
                    break;
                }
                case ParserState.Body:
                {
                    // _bodySize 在 Body 状态下表示尚未收到的包体字节数。
                    var count = Math.Min(buffer.Length, _bodySize);
                    
                    if (count == 0)
                    {
                        return false;
                    }
                    
                    _packStream.Write(buffer.Slice(0, count));
                    
                    buffer = buffer.Slice(count);
                    _bodySize -= count;

                    if (_bodySize > 0)
                    {
                        return false;
                    }

                    _packStream.Seek(0, SeekOrigin.Begin);
                    packStream = _packStream;
                    _packStream = null;
                    _state = ParserState.Head;
                    return true;
                }
            }
        }
    }

    /// <summary>
    /// 将一个消息打包成NetworkPackStream
    /// </summary>
    /// <param name="rpcId"></param>
    /// <param name="peerId"></param>
    /// <param name="messageType"></param>
    /// <param name="message"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    public NetworkPackStream Pack(ref uint rpcId, ref UInt128 peerId, Type messageType, IMessage message)
    {
        return Pack(_scene, rpcId, peerId, messageType, message);
    }

    /// <summary>
    /// 不依赖具体连接的内网打包：广播时只打一次，再按目标改写包头里的 PeerId。
    /// </summary>
    internal static NetworkPackStream Pack(Scene scene, uint rpcId, UInt128 peerId, Type messageType, IMessage message)
    {
        var opCode = message.OpCode();
        var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack, Packet.InnerPacketHeadLength);

        try
        {
            if (opCode >> 31 == (uint)ProtocolScope.Outer)
            {
                // 外网协议（发给客户端的推送、漫游响应）在内网上也保持 ProtoBuf，Gate 才能原样转给客户端。
                scene.ProtoBufSerialize.Serialize(messageType, message, packStream);
            }
            else
            {
                MemoryPackSerialize.Serialize(messageType, message, packStream);
            }
            
            var memoryStreamLength = (int)packStream.Position;
            var packetBodyCount = memoryStreamLength - Packet.InnerPacketHeadLength;
            
            if (packetBodyCount == 0)
            {
                // protoBuf做了一个优化、就是当序列化的对象里的属性和字段都为默认值的时候就不会序列化任何东西。
                // 为了TCP的分包和粘包、需要判定下是当前包数据不完整还是本应该如此、所以用-1代表。
                packetBodyCount = -1;
            }

            if (packetBodyCount < -1 || packetBodyCount > Config.Network.MaxMessageSize)
            {
                // 检查消息体长度是否超出限制
                throw new Exception($"Message content exceeds {Config.Network.MaxMessageSize} bytes");
            }
            
            var buffer = packStream.GetBuffer();
            ref var bufferRef = ref MemoryMarshal.GetArrayDataReference(buffer);
            Unsafe.WriteUnaligned(ref bufferRef, packetBodyCount);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref bufferRef, Packet.PacketLength), opCode);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref bufferRef, Packet.RpcIdLocation), rpcId);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref bufferRef, Packet.PeerIdLocation), peerId);
        }
        catch
        {
            packStream.Return();
            throw;
        }
        finally
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
        }
        
        return packStream;
    }
}
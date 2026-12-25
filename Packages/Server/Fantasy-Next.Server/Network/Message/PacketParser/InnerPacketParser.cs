using System.Buffers;
using System.Buffers.Binary;
using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Stream;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network;

internal sealed class InnerPacketParser : IMessageParser
{
    private bool _isDisposed;
    private int _headOffset;
    private int _bodySize;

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
}

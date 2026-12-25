using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Fantasy.Network.Message;
// ReSharper disable PossibleNullReferenceException
// ReSharper disable AssignNullToNotNullAttribute

namespace Fantasy.Stream
{
    [Flags]
    public enum NetworkStreamSource : byte
    {
        None = 0,
        Pack = 1,
        UnPack = 1 << 1,
        MultiPack = 1 << 2,
        Serializer = 1 << 3,
        Deserialize = 1 << 4,
        
        Return = Pack | MultiPack
    }

    public sealed class NetworkPackStream : MemoryStream, IBufferWriter<byte>, IObjectPool
    {
        public uint RpcId { get; private set; }

        public UInt128 PeerId { get; private set; }
        
        public bool IsRented { get; set; }

        // 租借方持有一个引用。仅允许仍持有引用的调用方在交给下一个消费者前增加计数。
        private int _references;
        internal int References => Volatile.Read(ref _references);
        internal void BeginRent() => _references = 1;
        internal bool Release() => Interlocked.Decrement(ref _references) == 0;

        internal NetworkPackStream Retain()
        {
            Interlocked.Increment(ref _references);
            return this;
        }

        // 已打包的流发送 [0, Position)。Gate 只转发接收包内剩余的外网帧，跳过内网头和路由表。
        // 交给通道后流只读，部分发送的进度保存在各自通道中。
        internal ArraySegment<byte> SendBuffer => Source == NetworkStreamSource.UnPack
            ? new ArraySegment<byte>(GetBuffer(), (int)Position, (int)(Length - Position))
            : new ArraySegment<byte>(GetBuffer(), 0, (int)Position);
        
        public OpCodeIdStruct OpCodeIdStruct { get; private set; }

        public uint ProtocolCode
        {
            get;
            private set
            {
                field = value;
                OpCodeIdStruct = value;
            }
        }

        public NetworkStreamSource Source { get; internal set; }
        
        private NetworkPackStream() { }
        
        internal NetworkPackStream(NetworkStreamSource source) : base(256)
        {
            Source = source;
        }

        internal NetworkPackStream(NetworkStreamSource source, byte[] buffer) : base(buffer)
        {
            Source = source;
        }

        internal NetworkPackStream(NetworkStreamSource source, int capacity) : base(capacity)
        {
            Source = source;
        }

        /// <summary>
        /// 数组支持的 Memory 直接使用数组重载写入，追加时不清零即将覆盖的区域。
        /// </summary>
        public void Write(ReadOnlyMemory<byte> buffer)
        {
            if (MemoryMarshal.TryGetArray(buffer, out var source))
            {
                base.Write(source.Array, source.Offset, source.Count);
                return;
            }

            base.Write(buffer.Span);
        }

        /// <summary>
        /// 从完整的外网包头中按小端序读取协议编号和 RPC 编号，不改变流的内容或位置。
        /// 外网包头不带 PeerId，PeerId 保持为 0。
        /// </summary>
        internal void ParseOuterHeader(ReadOnlySpan<byte> header)
        {
            if (header.Length < Packet.OuterPacketHeadLength)
            {
                throw new ArgumentException($"The packet header must contain at least {Packet.OuterPacketHeadLength} bytes.", nameof(header));
            }

            ProtocolCode = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(Packet.PacketLength, Packet.ProtocolCodeLength));
            RpcId = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(Packet.RpcIdLocation, Packet.RpcIdLength));
            PeerId = 0;
        }

        /// <summary>
        /// 从完整的内网包头中按小端序读取协议编号、RPC 编号和地址，不改变流的内容或位置。
        /// </summary>
        internal void ParseInnerHeader(ReadOnlySpan<byte> header)
        {
            if (header.Length < Packet.InnerPacketHeadLength)
            {
                throw new ArgumentException($"The packet header must contain at least {Packet.InnerPacketHeadLength} bytes.", nameof(header));
            }

            ProtocolCode = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(Packet.PacketLength, Packet.ProtocolCodeLength));
            RpcId = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(Packet.RpcIdLocation, Packet.RpcIdLength));
            PeerId = BinaryPrimitives.ReadUInt128LittleEndian(header.Slice(Packet.PeerIdLocation, Packet.PeerIdLength));
        }

        /// <summary>
        /// 把一个打好的内网包原地改成解析器产出的样子：包头读进属性，位置停在包体开头。
        /// 同进程直投时用，省掉一次拷贝；反序列化都是从 Position 读到 Length。
        /// </summary>
        internal void ToUnpacked()
        {
            var end = Position;
            ParseInnerHeader(GetBuffer().AsSpan(0, Packet.InnerPacketHeadLength));
            // 空包体时 Length 可能还没到包头末尾，SetLength 扩长会清零扩出的部分，所以先读包头再设长度。
            SetLength(end);
            Position = Packet.InnerPacketHeadLength;
            Source = NetworkStreamSource.UnPack;
        }

        /// <summary>
        /// 清空消息数据和包头信息，保留缓冲区容量供下次复用。
        /// </summary>
        internal void Reset()
        {
            SetLength(0);
            ProtocolCode = 0;
            RpcId = 0;
            PeerId = 0;
        }

        public void Return()
        {
            NetworkBufferPool.Return(this);
        }
        
        // IBufferWriter<byte> 的实现说明：
        // 序列化器先用 GetSpan / GetMemory 拿到一段可写区域，写完后用 Advance 提交实际写入的字节数。

        /// <summary>
        /// sizeHint 为 0 时至少保证的可写字节数
        /// </summary>
        private const int MinimumWritableBytes = 256;

        /// <summary>
        /// 提交 count 个已经写入的字节：位置前移 count，并把流的长度设为新的位置（写在中间时会截断后面的内容）。
        /// </summary>
        public void Advance(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count, "The value of 'count' cannot be negative.");
            }

            var position = Position;
            var length = Length;
            var newLength = position + count;

            if (newLength <= length)
            {
                // 写在已有数据的范围内：缩短长度不会清零任何东西。
                if (newLength != length)
                {
                    SetLength(newLength);
                }

                Position = newLength;
                return;
            }

            if (position > length)
            {
                // 位置在末尾之后（例如预留了包头）：先把长度推到当前位置，中间的空隙会被清零，
                // 这一步不会碰到位置之后已经写好的数据。
                SetLength(position);
            }

            if (count == 0)
            {
                return;
            }

            // 数据已经在底层数组的 [position, position + count) 里了。
            // 让 MemoryStream 把这段数据"写"到它原本的位置上：内容不变，但长度和位置会被推进，并且不触发清零。
            base.Write(GetBuffer(), (int)position, count);
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            var position = EnsureWritable(sizeHint);
            var buffer = GetBuffer();
            return new Memory<byte>(buffer, position, buffer.Length - position);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            var position = EnsureWritable(sizeHint);
            var buffer = GetBuffer();
            return new Span<byte>(buffer, position, buffer.Length - position);
        }

        /// <summary>
        /// 保证从当前位置起至少有 sizeHint 个字节的容量（为 0 时至少 <see cref="MinimumWritableBytes"/>），返回当前位置。
        /// 只扩容，不改变流的长度，所以不会清零。
        /// </summary>
        private int EnsureWritable(int sizeHint)
        {
            if (sizeHint < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sizeHint), sizeHint, "The value of 'count' cannot be negative.");
            }

            var position = Position;
            var required = position + (sizeHint == 0 ? MinimumWritableBytes : sizeHint);
            var capacity = Capacity;

            if (required > capacity)
            {
                // 至少翻倍，避免连续小块写入时反复扩容。
                Capacity = checked((int)Math.Max(required, capacity * 2L));
            }

            return (int)position;
        }
    }
}

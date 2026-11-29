using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;

namespace Fantasy.Stream
{
    /// 环形缓存（自增式缓存，自动扩充、不会收缩缓存、所以不要用这个操作过大的IO流）
    /// 1、环大小8192，溢出的会自动增加环的大小。
    /// 2、每个块都是一个环形缓存，当溢出的时候会自动添加到下一个环中。
    /// 3、当读取完成后用过的环会放在缓存中，不会销毁掉。
    /// <summary>
    /// 自增式缓存类，继承自 Stream 和 IDisposable 接口。
    /// 环形缓存具有自动扩充的特性，但不会收缩，适用于操作不过大的 IO 流。
    /// </summary>
    /// <remarks>
    /// 非线程安全，读写和直接访问块必须由调用方串行执行。
    /// 直接操作 First/Last 和索引时，调用方负责维护有效数据范围。
    /// 块从 ArrayPool 租借，数组可能大于 ChunkSize，且未写入区域的内容未定义。
    /// Dispose 前必须等待使用这些数组的异步 IO 完成；Dispose 后不得再访问旧数组。
    /// </remarks>
    public sealed class CircularBuffer : System.IO.Stream, IDisposable
    {
        private byte[] _firstBuffer;
        private byte[] _lastBuffer;
        private int _firstIndex;
        private int _lastIndex;
        /// <summary>
        /// 环形缓存块的默认大小
        /// </summary>
        public const int ChunkSize = 8192;
        private readonly Queue<byte[]> _bufferCache = new Queue<byte[]>();
        private readonly Queue<byte[]> _bufferQueue = new Queue<byte[]>();
        /// <summary>
        /// 获取或设置环形缓存的第一个索引位置
        /// </summary>
        public int FirstIndex
        {
            get => _firstIndex;
            set
            {
                if ((uint)value > ChunkSize)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                _firstIndex = value;
            }
        }
        /// <summary>
        /// 获取或设置环形缓存的最后一个索引位置
        /// </summary>
        public int LastIndex
        {
            get => _lastIndex;
            set
            {
                if ((uint)value > ChunkSize)
                {
                    throw new ArgumentOutOfRangeException(nameof(value));
                }

                _lastIndex = value;
            }
        }
        /// <summary>
        /// 获取环形缓存的总长度
        /// </summary>
        public override long Length
        {
            get
            {
                if (_bufferQueue.Count == 0)
                {
                    return 0;
                }

                return (long)(_bufferQueue.Count - 1) * ChunkSize + _lastIndex - _firstIndex;
            }
        }

        /// <summary>
        /// 获取环形缓存的第一个块
        /// </summary>
        public byte[] First
        {
            get
            {
                if (_firstBuffer == null)
                {
                    AddLast();
                }

                return _firstBuffer;
            }
        }

        /// <summary>
        /// 获取环形缓存的最后一个块
        /// </summary>
        public byte[] Last
        {
            get
            {
                if (_lastBuffer == null)
                {
                    AddLast();
                }

                return _lastBuffer;
            }
        }
        /// <summary>
        /// 向环形缓存中添加一个新的块
        /// </summary>
        public void AddLast()
        {
            var buffer = _bufferCache.Count > 0 ? _bufferCache.Dequeue() : ArrayPool<byte>.Shared.Rent(ChunkSize);
            
            if (_bufferQueue.Count == 0)
            {
                _firstBuffer = buffer;
                _firstIndex = 0;
                _lastIndex = 0;
            }

            _bufferQueue.Enqueue(buffer);
            _lastBuffer = buffer;
        }
        /// <summary>
        /// 从环形缓存中移除第一个块
        /// </summary>
        public void RemoveFirst()
        {
            _bufferCache.Enqueue(_bufferQueue.Dequeue());
            _firstBuffer = _bufferQueue.Count > 0 ? _bufferQueue.Peek() : null;
            if (_firstBuffer == null)
            {
                _lastBuffer = null;
                _firstIndex = 0;
                _lastIndex = 0;
            }
        }

        /// <summary>
        /// 从缓存中读取指定数量的数据并写入目标流。
        /// </summary>
        /// <param name="stream">目标数据流。</param>
        /// <param name="count">要读取的字节数。</param>
        public void Read(System.IO.Stream stream, int count)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            ValidateReadCount(count);
            var copyCount = 0;
            while (copyCount < count)
            {
                var n = Math.Min(count - copyCount, ChunkSize - _firstIndex);
                stream.Write(First, _firstIndex, n);
                _firstIndex += n;
                copyCount += n;
                if (_firstIndex == ChunkSize)
                {
                    _firstIndex = 0;
                    RemoveFirst();
                }
            }
        }

        /// <summary>
        /// 从缓存中读取指定数量的数据到内存。
        /// </summary>
        /// <param name="memory">目标内存。</param>
        /// <param name="count">要读取的字节数。</param>
        public void Read(Memory<byte> memory, int count)
        {
            ValidateReadCount(count);
            _ = Read(memory.Span.Slice(0, count));
        }

        /// <summary>
        /// 从自定义流中读取数据到指定的缓冲区。
        /// </summary>
        /// <param name="buffer">目标缓冲区，用于存储读取的数据。</param>
        /// <param name="offset">目标缓冲区中的起始偏移量。</param>
        /// <param name="count">要读取的字节数。</param>
        /// <returns>实际读取的字节数。</returns>
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return Read(buffer.AsSpan(offset, count));
        }

        /// <summary>
        /// 从缓存中读取数据。仅在同步拷贝期间固定托管内存，不保留指针。
        /// </summary>
        public override unsafe int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(Length, buffer.Length);
            var copied = 0;
            fixed (byte* destination = buffer)
            {
                while (copied < count)
                {
                    var first = First;
                    var n = Math.Min(count - copied, ChunkSize - _firstIndex);
                    
                    fixed (byte* source = first)
                    {
                        // MemoryCopy 支持重叠区域，First/Last 暴露的数组也可以作为参数。
                        Buffer.MemoryCopy(source + _firstIndex, destination + copied, buffer.Length - copied, n);
                    }

                    _firstIndex += n;
                    copied += n;
                    if (_firstIndex == ChunkSize)
                    {
                        _firstIndex = 0;
                        RemoveFirst();
                    }
                }
            }

            return count;
        }

        private void ValidateReadCount(int count)
        {
            if (count < 0 || count > Length)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
        }

        /// <summary>
        /// 将数据从给定的字节数组写入流中。
        /// </summary>
        /// <param name="buffer">包含要写入的数据的字节数组。</param>
        public void Write(byte[] buffer)
        {
            Write(buffer, 0, buffer?.Length ?? 0);
        }

        /// <summary>
        /// 将可定位流的剩余数据写入缓存。
        /// </summary>
        /// <param name="stream">包含要写入的数据的流。</param>
        public void Write(System.IO.Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            var remaining = stream.Length - stream.Position;
            while (remaining > 0)
            {
                if (_lastIndex == ChunkSize)
                {
                    AddLast();
                    _lastIndex = 0;
                }

                var last = Last;
                var n = (int)Math.Min(remaining, ChunkSize - _lastIndex);
                var read = stream.Read(last, _lastIndex, n);
                if (read == 0)
                {
                    throw new EndOfStreamException();
                }
                if ((uint)read > (uint)n)
                {
                    throw new IOException("Stream returned an invalid byte count.");
                }

                _lastIndex += read;
                remaining -= read;
            }
        }

        /// <summary>
        /// 将数据从给定的字节数组写入流中。
        /// </summary>
        /// <param name="buffer">包含要写入的数据的字节数组。</param>
        /// <param name="offset">开始写入的缓冲区中的索引。</param>
        /// <param name="count">要写入的字节数。</param>
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            Write(buffer.AsSpan(offset, count));
        }

        /// <summary>
        /// 将连续内存写入缓存，跨块时复用已有的 8KB 数组。
        /// </summary>
        public override unsafe void Write(ReadOnlySpan<byte> buffer)
        {
            var copied = 0;
            fixed (byte* source = buffer)
            {
                while (copied < buffer.Length)
                {
                    if (_lastIndex == ChunkSize)
                    {
                        AddLast();
                        _lastIndex = 0;
                    }

                    var last = Last;
                    var n = Math.Min(buffer.Length - copied, ChunkSize - _lastIndex);
                    fixed (byte* destination = last)
                    {
                        Buffer.MemoryCopy(source + copied, destination + _lastIndex, ChunkSize - _lastIndex, n);
                    }

                    _lastIndex += n;
                    copied += n;
                }
            }
        }

        /// <summary>
        /// 获取一个值，指示流是否支持读取操作。
        /// </summary>
        public override bool CanRead { get; } = true;
        /// <summary>
        /// 获取一个值，指示流是否支持寻找操作。
        /// </summary>
        public override bool CanSeek { get; } = false;
        /// <summary>
        /// 获取一个值，指示流是否支持写入操作。
        /// </summary>
        public override bool CanWrite { get; } = true;
        /// <summary>
        /// 获取或设置流中的位置。
        /// </summary>
        public override long Position { get; set; }

        /// <summary>
        /// 刷新流（在此实现中引发未实现异常）。
        /// </summary>
        public override void Flush()
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// 在流中寻找特定位置（在此实现中引发未实现异常）。
        /// </summary>
        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// 设置流的长度（在此实现中引发未实现异常）。
        /// </summary>
        public override void SetLength(long value)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// 清零并归还所有缓存块；通过 Stream 或 IDisposable 释放也会执行清理。
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                while (_bufferQueue.Count > 0)
                {
                    ArrayPool<byte>.Shared.Return(_bufferQueue.Dequeue(), clearArray: true);
                }
                while (_bufferCache.Count > 0)
                {
                    ArrayPool<byte>.Shared.Return(_bufferCache.Dequeue(), clearArray: true);
                }
                _firstBuffer = null;
                _lastBuffer = null;
                _firstIndex = 0;
                _lastIndex = 0;
            }

            base.Dispose(disposing);
        }
    }
}

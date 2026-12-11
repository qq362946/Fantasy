using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#if NET5_0_OR_GREATER
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#if NET8_0_OR_GREATER
using System.Runtime.Intrinsics.Wasm;
#endif
#endif

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    public sealed partial class ChaCha20Rng
    {
        /// <summary>
        ///     Stores the key, stream position, and buffered output.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private partial struct State : IRandomState
        {
            /// <summary>
            ///     The number of output bytes in a ChaCha20 block.
            /// </summary>
            private const int BLOCK_SIZE = 64;

            /// <summary>
            ///     The first word of the ChaCha20 constant.
            /// </summary>
            private const uint SIGMA0 = 0x61707865U;

            /// <summary>
            ///     The second word of the ChaCha20 constant.
            /// </summary>
            private const uint SIGMA1 = 0x3320646EU;

            /// <summary>
            ///     The third word of the ChaCha20 constant.
            /// </summary>
            private const uint SIGMA2 = 0x79622D32U;

            /// <summary>
            ///     The fourth word of the ChaCha20 constant.
            /// </summary>
            private const uint SIGMA3 = 0x6B206574U;

            /// <summary>
            ///     The four little-endian words that store the 256-bit key.
            /// </summary>
            private readonly ulong _key0, _key1, _key2, _key3;

            /// <summary>
            ///     The 64-bit stream identifier.
            /// </summary>
            private readonly ulong _stream;

            /// <summary>
            ///     The counter of the next block.
            /// </summary>
            private ulong _counter;

            /// <summary>
            ///     Whether the last counter has already been used.
            /// </summary>
            private bool _exhausted;

            /// <summary>
            ///     The next cached byte offset relative to the end of the block. Zero means the cache is empty.
            /// </summary>
            private int _cacheOffset;

            /// <summary>
            ///     The cached output block.
            /// </summary>
            private Block _block;

            /// <summary>
            ///     Initializes a new state from prepared key words and a stream identifier.
            /// </summary>
            /// <param name="key0">The first key word.</param>
            /// <param name="key1">The second key word.</param>
            /// <param name="key2">The third key word.</param>
            /// <param name="key3">The fourth key word.</param>
            /// <param name="stream">The stream identifier.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private State(ulong key0, ulong key1, ulong key2, ulong key3, ulong stream)
            {
                this = default;
                _key0 = key0;
                _key1 = key1;
                _key2 = key2;
                _key3 = key3;
                _stream = stream;
            }

            /// <summary>
            ///     Creates the initial state for the specified seed and stream.
            /// </summary>
            /// <param name="seed">Exactly 32 bytes of secret key material.</param>
            /// <param name="stream">The 64-bit stream identifier.</param>
            /// <returns>The state at the start of the specified stream.</returns>
            /// <exception cref="ArgumentOutOfRangeException">Thrown when the seed length is not 32 bytes.</exception>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static State Create(ReadOnlySpan<byte> seed, ulong stream)
            {
                ThrowHelper.ThrowIfNotEqual(seed.Length, 32, ExceptionArgument.seed);

                ref var first = ref MemoryMarshal.GetReference(seed);
                var key0 = BinaryPrimitivesHelpers.ReadU64LittleEndian(ref first);
                var key1 = BinaryPrimitivesHelpers.ReadU64LittleEndian(ref Unsafe.AddByteOffset(ref first, (nint)8));
                var key2 = BinaryPrimitivesHelpers.ReadU64LittleEndian(ref Unsafe.AddByteOffset(ref first, (nint)16));
                var key3 = BinaryPrimitivesHelpers.ReadU64LittleEndian(ref Unsafe.AddByteOffset(ref first, (nint)24));
                return new State(key0, key1, key2, key3, stream);
            }

            /// <summary>
            ///     Returns a non-negative random integer.
            /// </summary>
            /// <returns>A 32-bit unsigned integer.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public uint Next32()
            {
                var offset = _cacheOffset;
                if (offset > -4)
                    return Next32FromNewBlock(offset);

                ref var first = ref BufferedStart(ref _block, offset);
                _cacheOffset = offset + 4;
                return BinaryPrimitivesHelpers.ReadU32LittleEndian(ref first);
            }

            /// <summary>
            ///     Returns a non-negative random integer.
            /// </summary>
            /// <returns>A 64-bit unsigned integer.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public ulong Next64()
            {
                var offset = _cacheOffset;
                if (offset > -8)
                    return Next64FromNewBlock(offset);

                ref var first = ref BufferedStart(ref _block, offset);
                _cacheOffset = offset + 8;
                return BinaryPrimitivesHelpers.ReadU64LittleEndian(ref first);
            }

            /// <summary>
            ///     Generates a random <see cref="bool" /> value.
            /// </summary>
            /// <returns><see langword="true" /> or <see langword="false" />.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool NextBool()
            {
#if NET7_0_OR_GREATER
                var offset = _cacheOffset;
                if (offset == 0)
                {
                    Refill();
                    offset = -BLOCK_SIZE;
                }

                var result = BinaryNumberHelpers.IsOddInteger(BufferedStart(ref _block, offset));
                _cacheOffset = offset + 1;
                return result;
#else
                if (_cacheOffset == 0)
                    Refill();

                var result = BinaryNumberHelpers.IsOddInteger(BufferedStart(ref _block, _cacheOffset));
                _cacheOffset++;
                return result;
#endif
            }

            /// <summary>
            ///     Fills the elements of a specified buffer of bytes with random numbers.
            /// </summary>
            /// <param name="buffer">The buffer to be filled with random numbers.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void NextBytes(Span<byte> buffer)
            {
                var available = -_cacheOffset;
                if (buffer.Length <= available)
                {
#if !NET7_0_OR_GREATER
                    if (!Environment.Is64BitProcess && buffer.Length == 1)
                    {
                        MemoryMarshal.GetReference(buffer) = BufferedStart(ref _block, _cacheOffset);
                        _cacheOffset++;
                        return;
                    }
#endif

                    if (!buffer.IsEmpty)
                        CopyBuffered(buffer, buffer.Length, true);

                    return;
                }

                FillBytes(buffer, available);
            }

            /// <summary>
            ///     Fills a buffer that extends past the current cached block.
            /// </summary>
            /// <param name="buffer">The destination of the generated bytes.</param>
            /// <param name="available">The number of cached bytes to write first.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private void FillBytes(Span<byte> buffer, int available)
            {
                if (available != 0)
                {
                    CopyBuffered(buffer, available, false);
                    buffer = buffer.Slice(available);
                }

                ref var destination = ref MemoryMarshal.GetReference(buffer);
                var offset = 0;

#if NET7_0_OR_GREATER
                var wideVectors = Vector256.IsHardwareAccelerated;

#if NET9_0_OR_GREATER
                var vectorPairs = wideVectors || Vector128.IsHardwareAccelerated;
#else
                var vectorPairs = wideVectors;
#endif

                if (BitConverter.IsLittleEndian && vectorPairs)
                {
                    if (wideVectors)
                    {
                        const ulong maxFourBlockCounter = ulong.MaxValue - 3UL;
                        var lastFourBlocks = buffer.Length - BLOCK_SIZE * 4;
                        while (offset <= lastFourBlocks && _counter <= maxFourBlockCounter)
                        {
                            var counter = ReserveCounters(4UL);
                            GenerateFourVectorBlocks(ref Unsafe.AddByteOffset(ref destination, (nint)offset), counter);
                            offset += BLOCK_SIZE * 4;
                        }
                    }

                    var lastPair = buffer.Length - BLOCK_SIZE * 2;
                    while (offset <= lastPair && _counter != ulong.MaxValue)
                    {
                        var counter = ReserveCounters(2UL);
                        ref var start = ref Unsafe.AddByteOffset(ref destination, (nint)offset);
#if NET9_0_OR_GREATER
                        if (!wideVectors)
                            GenerateNarrowVectorPair(ref start, counter);
                        else
#endif
                            GenerateVectorPair(ref start, counter);

                        offset += BLOCK_SIZE * 2;
                    }
                }
#endif

                var lastBlock = buffer.Length - BLOCK_SIZE;
                for (; offset <= lastBlock; offset += BLOCK_SIZE)
                    GenerateBlock(ref Unsafe.AddByteOffset(ref destination, (nint)offset));

                if (offset != buffer.Length)
                {
                    Refill();
                    CopyBuffered(buffer.Slice(offset), buffer.Length - offset, false);
                }
            }

            /// <summary>
            ///     Loads a 32-bit value when the current block has too few bytes left.
            /// </summary>
            /// <param name="offset">The cached byte offset relative to the end of the block.</param>
            /// <returns>The next four bytes interpreted as a little-endian integer.</returns>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private uint Next32FromNewBlock(int offset)
            {
                var prefix = 0U;
                if (offset != 0)
                {
                    prefix = BinaryPrimitivesHelpers.ReadU32LittleEndian(ref BufferedStart(ref _block, -4)) >> ((4 + offset) << 3);
                    _cacheOffset = 0;
                }

                ref var block = ref Unsafe.As<Block, byte>(ref _block);
                GenerateBlock(ref block);
                _cacheOffset = 4 - BLOCK_SIZE + offset;
                return prefix | (BinaryPrimitivesHelpers.ReadU32LittleEndian(ref block) << ((-offset) << 3));
            }

            /// <summary>
            ///     Loads a 64-bit value when the current block has too few bytes left.
            /// </summary>
            /// <param name="offset">The cached byte offset relative to the end of the block.</param>
            /// <returns>The next eight bytes interpreted as a little-endian integer.</returns>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private ulong Next64FromNewBlock(int offset)
            {
                var prefix = 0UL;
                if (offset != 0)
                {
                    prefix = BinaryPrimitivesHelpers.ReadU64LittleEndian(ref BufferedStart(ref _block, -8)) >> ((8 + offset) << 3);
                    _cacheOffset = 0;
                }

                ref var block = ref Unsafe.As<Block, byte>(ref _block);
                GenerateBlock(ref block);
                _cacheOffset = 8 - BLOCK_SIZE + offset;
                return prefix | (BinaryPrimitivesHelpers.ReadU64LittleEndian(ref block) << ((-offset) << 3));
            }

            /// <summary>
            ///     Returns the first unconsumed byte of the current block.
            /// </summary>
            /// <param name="block">The cached block.</param>
            /// <param name="offset">The next byte offset relative to the end of the cached block.</param>
            /// <returns>A reference to the first unconsumed byte.</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static ref byte BufferedStart(ref Block block, int offset) => ref Unsafe.AddByteOffset(ref Unsafe.As<Block, byte>(ref block), (nint)(offset + BLOCK_SIZE));

            /// <summary>
            ///     Copies and consumes bytes from the current block.
            /// </summary>
            /// <param name="destination">The destination span.</param>
            /// <param name="count">The number of buffered bytes to consume.</param>
            /// <param name="useShortCopy">Whether to use short fixed-width copies.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void CopyBuffered(Span<byte> destination, int count, bool useShortCopy)
            {
                ref var source = ref BufferedStart(ref _block, _cacheOffset);
                if (count == 1)
                {
                    MemoryMarshal.GetReference(destination) = source;
                }
                else if (count == Unsafe.SizeOf<nuint>())
                {
                    Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(destination), Unsafe.ReadUnaligned<nuint>(ref source));
                }
                else if (count == Unsafe.SizeOf<ushort>())
                {
                    Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(destination), Unsafe.ReadUnaligned<ushort>(ref source));
                }
                else if (Environment.Is64BitProcess && count == Unsafe.SizeOf<uint>())
                {
                    Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(destination), Unsafe.ReadUnaligned<uint>(ref source));
                }
                else if (!Environment.Is64BitProcess && count == Unsafe.SizeOf<ulong>())
                {
                    Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(destination), Unsafe.ReadUnaligned<ulong>(ref source));
                }
                else if (useShortCopy && count == 3)
                {
                    var first = Unsafe.ReadUnaligned<ushort>(ref source);
                    var last = Unsafe.ReadUnaligned<ushort>(ref Unsafe.AddByteOffset(ref source, (nint)1));
                    ref var target = ref MemoryMarshal.GetReference(destination);
                    Unsafe.WriteUnaligned(ref target, first);
                    Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref target, (nint)1), last);
                }
                else if (useShortCopy && count < Unsafe.SizeOf<ulong>())
                {
                    var tailOffset = (nint)(count - Unsafe.SizeOf<uint>());
                    var first = Unsafe.ReadUnaligned<uint>(ref source);
                    var last = Unsafe.ReadUnaligned<uint>(ref Unsafe.AddByteOffset(ref source, tailOffset));
                    ref var target = ref MemoryMarshal.GetReference(destination);
                    Unsafe.WriteUnaligned(ref target, first);
                    Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref target, tailOffset), last);
                }
                else
                {
                    MemoryMarshal.CreateReadOnlySpan(ref source, count).CopyTo(destination);
                }

                _cacheOffset += count;
            }

            /// <summary>
            ///     Generates the next block in the cache.
            /// </summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private void Refill()
            {
                GenerateBlock(ref Unsafe.As<Block, byte>(ref _block));
                _cacheOffset = -BLOCK_SIZE;
            }

            /// <summary>
            ///     Generates the next complete block and advances the counter.
            /// </summary>
            /// <param name="destination">The first byte of a writable 64-byte region.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void GenerateBlock(ref byte destination)
            {
                var counter = ReserveCounters(1UL);

#if NET5_0_OR_GREATER
#if NET7_0_OR_GREATER
                var vector = Vector128.IsHardwareAccelerated;
#else
                var vector = Sse2.IsSupported || AdvSimd.IsSupported;
#endif

                if (BitConverter.IsLittleEndian && vector)
                {
                    GenerateVectorBlock(ref destination, counter);
                    return;
                }
#endif

                GenerateScalarBlock(ref destination, counter);
            }

            /// <summary>
            ///     Reserves consecutive counters for the next output.
            /// </summary>
            /// <param name="count">The number of counters that can be consumed without reuse.</param>
            /// <returns>The first reserved counter.</returns>
            /// <exception cref="InvalidOperationException">
            ///     Thrown when all counters have been consumed.
            /// </exception>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private ulong ReserveCounters(ulong count)
            {
                if (_exhausted)
                    ThrowHelper.ThrowInvalidOperationException();

                var counter = _counter;
                _counter = unchecked(counter + count);
                _exhausted = _counter == 0UL;
                return counter;
            }

            /// <summary>
            ///     Writes an output word in little-endian order.
            /// </summary>
            /// <param name="destination">The first byte of the block.</param>
            /// <param name="offset">The output byte offset.</param>
            /// <param name="value">The output word.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void WriteWord(ref byte destination, int offset, uint value) => BinaryPrimitivesHelpers.WriteU32LittleEndian(ref Unsafe.AddByteOffset(ref destination, (nint)offset), value);

            /// <summary>
            ///     Executes one ChaCha quarter round.
            /// </summary>
            /// <param name="a">The first lane.</param>
            /// <param name="b">The second lane.</param>
            /// <param name="c">The third lane.</param>
            /// <param name="d">The fourth lane.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void QuarterRound(ref uint a, ref uint b, ref uint c, ref uint d)
            {
                unchecked
                {
                    a += b;
                    d = BitOperationsHelpers.RotateLeft(d ^ a, 16);
                    c += d;
                    b = BitOperationsHelpers.RotateLeft(b ^ c, 12);
                    a += b;
                    d = BitOperationsHelpers.RotateLeft(d ^ a, 8);
                    c += d;
                    b = BitOperationsHelpers.RotateLeft(b ^ c, 7);
                }
            }

            /// <summary>
            ///     Generates a block with the architecture-independent scalar rounds.
            /// </summary>
            /// <param name="destination">The first byte of a writable 64-byte region.</param>
            /// <param name="counter">The block counter.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private readonly void GenerateScalarBlock(ref byte destination, ulong counter)
            {
                unchecked
                {
                    var k0 = (uint)_key0;
                    var k1 = (uint)(_key0 >> 32);
                    var k2 = (uint)_key1;
                    var k3 = (uint)(_key1 >> 32);
                    var k4 = (uint)_key2;
                    var k5 = (uint)(_key2 >> 32);
                    var k6 = (uint)_key3;
                    var k7 = (uint)(_key3 >> 32);
                    var counterLow = (uint)counter;
                    var counterHigh = (uint)(counter >> 32);
                    var streamLow = (uint)_stream;
                    var streamHigh = (uint)(_stream >> 32);

                    var x0 = SIGMA0;
                    var x1 = SIGMA1;
                    var x2 = SIGMA2;
                    var x3 = SIGMA3;
                    var x4 = k0;
                    var x5 = k1;
                    var x6 = k2;
                    var x7 = k3;
                    var x8 = k4;
                    var x9 = k5;
                    var x10 = k6;
                    var x11 = k7;
                    var x12 = counterLow;
                    var x13 = counterHigh;
                    var x14 = streamLow;
                    var x15 = streamHigh;

                    for (var round = 0; round < 10; round++)
                    {
                        QuarterRound(ref x0, ref x4, ref x8, ref x12);
                        QuarterRound(ref x1, ref x5, ref x9, ref x13);
                        QuarterRound(ref x2, ref x6, ref x10, ref x14);
                        QuarterRound(ref x3, ref x7, ref x11, ref x15);
                        QuarterRound(ref x0, ref x5, ref x10, ref x15);
                        QuarterRound(ref x1, ref x6, ref x11, ref x12);
                        QuarterRound(ref x2, ref x7, ref x8, ref x13);
                        QuarterRound(ref x3, ref x4, ref x9, ref x14);
                    }

                    WriteWord(ref destination, 0, x0 + SIGMA0);
                    WriteWord(ref destination, 4, x1 + SIGMA1);
                    WriteWord(ref destination, 8, x2 + SIGMA2);
                    WriteWord(ref destination, 12, x3 + SIGMA3);
                    WriteWord(ref destination, 16, x4 + k0);
                    WriteWord(ref destination, 20, x5 + k1);
                    WriteWord(ref destination, 24, x6 + k2);
                    WriteWord(ref destination, 28, x7 + k3);
                    WriteWord(ref destination, 32, x8 + k4);
                    WriteWord(ref destination, 36, x9 + k5);
                    WriteWord(ref destination, 40, x10 + k6);
                    WriteWord(ref destination, 44, x11 + k7);
                    WriteWord(ref destination, 48, x12 + counterLow);
                    WriteWord(ref destination, 52, x13 + counterHigh);
                    WriteWord(ref destination, 56, x14 + streamLow);
                    WriteWord(ref destination, 60, x15 + streamHigh);
                }
            }

#if NET7_0_OR_GREATER
            /// <summary>
            ///     Executes four independent quarter rounds in parallel.
            /// </summary>
            /// <param name="a">The first row.</param>
            /// <param name="b">The second row.</param>
            /// <param name="c">The third row.</param>
            /// <param name="d">The fourth row.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void QuarterRound(ref Vector128<uint> a, ref Vector128<uint> b, ref Vector128<uint> c, ref Vector128<uint> d)
            {
                var byteShuffle = Ssse3.IsSupported || AdvSimd.Arm64.IsSupported;

#if NET8_0_OR_GREATER
                byteShuffle |= PackedSimd.IsSupported;
#endif

                a += b;
                d ^= a;
                d = byteShuffle ? Vector128.Shuffle(d.AsByte(), Vector128.Create(0x01000302U, 0x05040706U, 0x09080B0AU, 0x0D0C0F0EU).AsByte()).AsUInt32() : Vector128.ShiftLeft(d, 16) | Vector128.ShiftRightLogical(d, 16);
                c += d;
                b ^= c;
                b = Vector128.ShiftLeft(b, 12) | Vector128.ShiftRightLogical(b, 20);
                a += b;
                d ^= a;
                d = byteShuffle ? Vector128.Shuffle(d.AsByte(), Vector128.Create(0x02010003U, 0x06050407U, 0x0A09080BU, 0x0E0D0C0FU).AsByte()).AsUInt32() : Vector128.ShiftLeft(d, 8) | Vector128.ShiftRightLogical(d, 24);
                c += d;
                b ^= c;
                b = Vector128.ShiftLeft(b, 7) | Vector128.ShiftRightLogical(b, 25);
            }

            /// <summary>
            ///     Rotates the three working rows within a 128-bit block.
            /// </summary>
            /// <param name="first">The row to rotate by one word.</param>
            /// <param name="second">The row to rotate by two words.</param>
            /// <param name="third">The row to rotate by three words.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void PermuteBlockRows(ref Vector128<uint> first, ref Vector128<uint> second, ref Vector128<uint> third)
            {
                first = Vector128.Shuffle(first, Vector128.Create(1U, 2U, 3U, 0U));
                second = Vector128.Shuffle(second, Vector128.Create(2U, 3U, 0U, 1U));
                third = Vector128.Shuffle(third, Vector128.Create(3U, 0U, 1U, 2U));
            }
#endif

#if NET5_0_OR_GREATER
            /// <summary>
            ///     Generates a little-endian block using 128-bit SIMD.
            /// </summary>
            /// <param name="destination">The first byte of a writable 64-byte region.</param>
            /// <param name="counter">The block counter.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private readonly void GenerateVectorBlock(ref byte destination, ulong counter)
            {
                var row0 = Vector128.Create(SIGMA0, SIGMA1, SIGMA2, SIGMA3);
                var row1 = Vector128.Create(_key0, _key1).AsUInt32();
                var row2 = Vector128.Create(_key2, _key3).AsUInt32();
                var row3 = Vector128.Create(counter, _stream).AsUInt32();
                var a = row0;
                var b = row1;
                var c = row2;
                var d = row3;

#if NET7_0_OR_GREATER
#if !NET9_0_OR_GREATER
                if (Sse2.IsSupported || AdvSimd.IsSupported)
                {
                    RunLegacyRounds(ref a, ref b, ref c, ref d);
                }
                else
#endif
                {
                    for (var round = 0; round < 10; round++)
                    {
                        QuarterRound(ref a, ref b, ref c, ref d);
                        PermuteBlockRows(ref b, ref c, ref d);

                        QuarterRound(ref a, ref b, ref c, ref d);
                        PermuteBlockRows(ref d, ref c, ref b);
                    }
                }

                a += row0;
                b += row1;
                c += row2;
                d += row3;
#else
                RunLegacyRounds(ref a, ref b, ref c, ref d);
                if (Sse2.IsSupported)
                {
                    a = Sse2.Add(a, row0);
                    b = Sse2.Add(b, row1);
                    c = Sse2.Add(c, row2);
                    d = Sse2.Add(d, row3);
                }
                else
                {
                    a = AdvSimd.Add(a, row0);
                    b = AdvSimd.Add(b, row1);
                    c = AdvSimd.Add(c, row2);
                    d = AdvSimd.Add(d, row3);
                }
#endif

                WriteVectorBlock(ref destination, a, b, c, d);
            }

            /// <summary>
            ///     Writes one SIMD block in stream order.
            /// </summary>
            /// <param name="destination">The first byte of a writable 64-byte region.</param>
            /// <param name="a">The first row.</param>
            /// <param name="b">The second row.</param>
            /// <param name="c">The third row.</param>
            /// <param name="d">The fourth row.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void WriteVectorBlock(ref byte destination, Vector128<uint> a, Vector128<uint> b, Vector128<uint> c, Vector128<uint> d)
            {
                Unsafe.WriteUnaligned(ref destination, a);
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)16), b);
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)32), c);
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)48), d);
            }
#endif

#if NET9_0_OR_GREATER
            /// <summary>
            ///     Generates two little-endian blocks using 128-bit SIMD.
            /// </summary>
            /// <param name="destination">The first byte of a writable 128-byte region.</param>
            /// <param name="counter">The counter of the first block.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private readonly void GenerateNarrowVectorPair(ref byte destination, ulong counter)
            {
                var row0 = Vector128.Create(SIGMA0, SIGMA1, SIGMA2, SIGMA3);
                var row1 = Vector128.Create(_key0, _key1).AsUInt32();
                var row2 = Vector128.Create(_key2, _key3).AsUInt32();
                var firstCounter = Vector128.Create(counter, _stream).AsUInt32();
                var secondCounter = Vector128.Create(counter + 1UL, _stream).AsUInt32();
                var a = row0;
                var b = row1;
                var c = row2;
                var d = firstCounter;
                var e = row0;
                var f = row1;
                var g = row2;
                var h = secondCounter;

                for (var round = 0; round < 10; round++)
                {
                    QuarterRound(ref a, ref b, ref c, ref d);
                    QuarterRound(ref e, ref f, ref g, ref h);
                    PermuteBlockRows(ref b, ref c, ref d);
                    PermuteBlockRows(ref f, ref g, ref h);

                    QuarterRound(ref a, ref b, ref c, ref d);
                    QuarterRound(ref e, ref f, ref g, ref h);
                    PermuteBlockRows(ref d, ref c, ref b);
                    PermuteBlockRows(ref h, ref g, ref f);
                }

                WriteVectorBlock(ref destination, a + row0, b + row1, c + row2, d + firstCounter);
                WriteVectorBlock(ref Unsafe.AddByteOffset(ref destination, (nint)BLOCK_SIZE), e + row0, f + row1, g + row2, h + secondCounter);
            }
#endif

#if NET7_0_OR_GREATER
            /// <summary>
            ///     Executes corresponding quarter rounds in two blocks in parallel.
            /// </summary>
            /// <param name="a">The first rows.</param>
            /// <param name="b">The second rows.</param>
            /// <param name="c">The third rows.</param>
            /// <param name="d">The fourth rows.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void QuarterRound(ref Vector256<uint> a, ref Vector256<uint> b, ref Vector256<uint> c, ref Vector256<uint> d)
            {
                a += b;
                d ^= a;

#if NET10_0_OR_GREATER
                d = Vector256.Shuffle(d.AsByte(), Vector256.Create(0x01000302U, 0x05040706U, 0x09080B0AU, 0x0D0C0F0EU, 0x11101312U, 0x15141716U, 0x19181B1AU, 0x1D1C1F1EU).AsByte()).AsUInt32();
#else
                d = Vector256.ShiftLeft(d, 16) | Vector256.ShiftRightLogical(d, 16);
#endif

                c += d;
                b ^= c;
                b = Vector256.ShiftLeft(b, 12) | Vector256.ShiftRightLogical(b, 20);
                a += b;
                d ^= a;

#if NET10_0_OR_GREATER
                d = Vector256.Shuffle(d.AsByte(), Vector256.Create(0x02010003U, 0x06050407U, 0x0A09080BU, 0x0E0D0C0FU, 0x12111013U, 0x16151417U, 0x1A19181BU, 0x1E1D1C1FU).AsByte()).AsUInt32();
#else
                d = Vector256.ShiftLeft(d, 8) | Vector256.ShiftRightLogical(d, 24);
#endif

                c += d;
                b ^= c;
                b = Vector256.ShiftLeft(b, 7) | Vector256.ShiftRightLogical(b, 25);
            }

            /// <summary>
            ///     Generates two consecutive little-endian blocks in parallel.
            /// </summary>
            /// <param name="destination">The first byte of a writable 128-byte region.</param>
            /// <param name="counter">The counter for the first block.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private readonly void GenerateVectorPair(ref byte destination, ulong counter)
            {
                var constants = Vector128.Create(SIGMA0, SIGMA1, SIGMA2, SIGMA3);
                var key0 = Vector128.Create(_key0, _key1).AsUInt32();
                var key1 = Vector128.Create(_key2, _key3).AsUInt32();
                var row0 = Vector256.Create(constants, constants);
                var row1 = Vector256.Create(key0, key0);
                var row2 = Vector256.Create(key1, key1);
                var row3 = Vector256.Create(Vector128.Create(counter, _stream), Vector128.Create(counter + 1UL, _stream)).AsUInt32();
                var a = row0;
                var b = row1;
                var c = row2;
                var d = row3;

                for (var round = 0; round < 10; round++)
                {
                    QuarterRound(ref a, ref b, ref c, ref d);
                    PermutePairRows(ref b, ref c, ref d);

                    QuarterRound(ref a, ref b, ref c, ref d);
                    PermutePairRows(ref d, ref c, ref b);
                }

                a += row0;
                b += row1;
                c += row2;
                d += row3;
                WriteVectorPair(ref destination, a, b, c, d);
            }

            /// <summary>
            ///     Generates four consecutive little-endian blocks in parallel.
            /// </summary>
            /// <param name="destination">The first byte of a writable 256-byte region.</param>
            /// <param name="counter">The counter for the first block.</param>
            [MethodImpl(MethodImplOptions.NoInlining)]
            private readonly void GenerateFourVectorBlocks(ref byte destination, ulong counter)
            {
                var constants = Vector128.Create(SIGMA0, SIGMA1, SIGMA2, SIGMA3);
                var key0 = Vector128.Create(_key0, _key1).AsUInt32();
                var key1 = Vector128.Create(_key2, _key3).AsUInt32();
                var row0 = Vector256.Create(constants, constants);
                var row1 = Vector256.Create(key0, key0);
                var row2 = Vector256.Create(key1, key1);
                var firstCounters = Vector256.Create(Vector128.Create(counter, _stream), Vector128.Create(counter + 1UL, _stream)).AsUInt32();
                var secondCounters = Vector256.Create(Vector128.Create(counter + 2UL, _stream), Vector128.Create(counter + 3UL, _stream)).AsUInt32();
                var a = row0;
                var b = row1;
                var c = row2;
                var d = firstCounters;
                var e = row0;
                var f = row1;
                var g = row2;
                var h = secondCounters;

                for (var round = 0; round < 10; round++)
                {
                    QuarterRound(ref a, ref b, ref c, ref d);
                    QuarterRound(ref e, ref f, ref g, ref h);
                    PermutePairRows(ref b, ref c, ref d);
                    PermutePairRows(ref f, ref g, ref h);

                    QuarterRound(ref a, ref b, ref c, ref d);
                    QuarterRound(ref e, ref f, ref g, ref h);
                    PermutePairRows(ref d, ref c, ref b);
                    PermutePairRows(ref h, ref g, ref f);
                }

                WriteVectorPair(ref destination, a + row0, b + row1, c + row2, d + firstCounters);
                WriteVectorPair(ref Unsafe.AddByteOffset(ref destination, (nint)(BLOCK_SIZE * 2)), e + row0, f + row1, g + row2, h + secondCounters);
            }

            /// <summary>
            ///     Rotates three vector rows within each 128-bit block.
            /// </summary>
            /// <param name="first">The row to rotate by one word.</param>
            /// <param name="second">The row to rotate by two words.</param>
            /// <param name="third">The row to rotate by three words.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void PermutePairRows(ref Vector256<uint> first, ref Vector256<uint> second, ref Vector256<uint> third)
            {
                first = Vector256.Shuffle(first, Vector256.Create(1U, 2U, 3U, 0U, 5U, 6U, 7U, 4U));
                second = Vector256.Shuffle(second, Vector256.Create(2U, 3U, 0U, 1U, 6U, 7U, 4U, 5U));
                third = Vector256.Shuffle(third, Vector256.Create(3U, 0U, 1U, 2U, 7U, 4U, 5U, 6U));
            }

            /// <summary>
            ///     Writes two blocks in stream order.
            /// </summary>
            /// <param name="destination">The first byte of a writable 128-byte region.</param>
            /// <param name="a">The first rows of the two blocks.</param>
            /// <param name="b">The second rows of the two blocks.</param>
            /// <param name="c">The third rows of the two blocks.</param>
            /// <param name="d">The fourth rows of the two blocks.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void WriteVectorPair(ref byte destination, Vector256<uint> a, Vector256<uint> b, Vector256<uint> c, Vector256<uint> d)
            {
                Unsafe.WriteUnaligned(ref destination, a.GetLower());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)16), b.GetLower());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)32), c.GetLower());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)48), d.GetLower());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)64), a.GetUpper());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)80), b.GetUpper());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)96), c.GetUpper());
                Unsafe.WriteUnaligned(ref Unsafe.AddByteOffset(ref destination, (nint)112), d.GetUpper());
            }
#endif

            /// <summary>
            ///     Inline storage for one output block.
            /// </summary>
            [StructLayout(LayoutKind.Sequential, Size = BLOCK_SIZE)]
            private struct Block
            {
            }
        }
    }
}

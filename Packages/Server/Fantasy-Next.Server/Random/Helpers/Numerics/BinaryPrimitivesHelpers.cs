using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     Provides unaligned little-endian read and write operations for primitive values in byte memory.
    /// </summary>
    internal static class BinaryPrimitivesHelpers
    {
        /// <summary>
        ///     Reads an unaligned <see cref="UInt32" /> in little-endian order.
        /// </summary>
        /// <param name="source">The first of 4 readable bytes.</param>
        /// <returns>The value read in little-endian order.</returns>
        /// <remarks>
        ///     The read does not require alignment. The source is not validated, so callers must ensure that at
        ///     least 4 readable bytes are available. Otherwise, the result is undefined and the read may fault.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadU32LittleEndian(ref byte source)
        {
            var result = Unsafe.ReadUnaligned<uint>(ref source);
            if (BitConverter.IsLittleEndian)
                return result;

            return BinaryPrimitives.ReverseEndianness(result);
        }

        /// <summary>
        ///     Writes an unaligned <see cref="UInt32" /> in little-endian order.
        /// </summary>
        /// <param name="destination">The first of 4 writable bytes.</param>
        /// <param name="value">The value to write.</param>
        /// <remarks>
        ///     The write does not require alignment. The destination is not validated, so callers must ensure that
        ///     at least 4 writable bytes are available. Otherwise, the result is undefined and the write may fault.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteU32LittleEndian(ref byte destination, uint value) => Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? value : BinaryPrimitives.ReverseEndianness(value));

        /// <summary>
        ///     Reads an unaligned <see cref="UInt64" /> in little-endian order.
        /// </summary>
        /// <param name="source">The first of 8 readable bytes.</param>
        /// <returns>The value read in little-endian order.</returns>
        /// <remarks>
        ///     The read does not require alignment. The source is not validated, so callers must ensure that at
        ///     least 8 readable bytes are available. Otherwise, the result is undefined and the read may fault.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadU64LittleEndian(ref byte source)
        {
            var result = Unsafe.ReadUnaligned<ulong>(ref source);
            if (BitConverter.IsLittleEndian)
                return result;

            return BinaryPrimitives.ReverseEndianness(result);
        }
    }
}

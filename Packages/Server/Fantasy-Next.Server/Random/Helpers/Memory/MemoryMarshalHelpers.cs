using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     Provides a collection of methods for interoperating with <see cref="Memory{T}" />,
    ///     <see cref="ReadOnlyMemory{T}" />, <see cref="Span{T}" />, <see cref="ReadOnlySpan{T}" />.
    /// </summary>
    internal static class MemoryMarshalHelpers
    {
        /// <summary>
        ///     Casts to a Span of byte.
        /// </summary>
        /// <param name="value">The value to reinterpret as bytes.</param>
        /// <typeparam name="T">The type of the value to reinterpret as bytes.</typeparam>
        /// <returns>A span over the bytes that represent <paramref name="value" />.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Span<byte> AsBytes<T>(ref T value) where T : unmanaged
#if NET9_0_OR_GREATER
            , allows ref struct
#endif
            => MemoryMarshal.CreateSpan(ref Unsafe.As<T, byte>(ref value), Unsafe.SizeOf<T>());

        /// <summary>
        ///     Converts a <see cref="ReadOnlySpan{T}" /> to a mutable <see cref="Span{T}" />.
        /// </summary>
        /// <param name="value">The read-only span to convert.</param>
        /// <typeparam name="T">The type of elements in the span.</typeparam>
        /// <returns>A mutable span that references the same memory location as <paramref name="value" />.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Span<T> AsSpan<T>(ReadOnlySpan<T> value) => MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(value), value.Length);
    }
}

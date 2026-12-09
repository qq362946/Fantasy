using System;
using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fantasy.Helper
{
    /// <summary>
    /// 哈希算法帮助类。
    /// </summary>
    public static partial class HashCodeHelper
    {
        /// <summary>
        /// 计算两个字符串组合后的 <see cref="int" /> 哈希值。
        /// </summary>
        /// <param name="a">第一个字符串。</param>
        /// <param name="b">第二个字符串。</param>
        /// <returns>两个字符串组合后的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetHashCode(string a, string b)
        {
            var hash = 17;
            hash = hash * 31 + a.GetHashCode();
            hash = hash * 31 + b.GetHashCode();
            return hash;
        }

        /// <summary>
        /// 使用 BKDR 算法根据字符串计算一个 <see cref="long" /> 值。
        /// </summary>
        /// <param name="str">待计算的字符串。</param>
        /// <returns>BKDR 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long GetBKDRHashCode(string str)
        {
            ulong hash = 0;
            const uint seed = 13131; // 如果修改种子，建议选择质数，例如 31、131、1313 或 13131。
            var span = str.AsSpan();
            ref var local = ref MemoryMarshal.GetReference(span);

            for (var i = 0; i < span.Length; i++)
            {
                var c = Unsafe.Add(ref local, i);
                var high = (byte)(c >> 8);
                var low = (byte)(c & byte.MaxValue);
                hash = hash * seed + high;
                hash = hash * seed + low;
            }

            return (long)hash;
        }

        /// <summary>
        /// 使用 MurmurHash3 算法根据字符串计算一个 <see cref="uint" /> 值。
        /// </summary>
        /// <param name="str">待计算的字符串。</param>
        /// <returns>MurmurHash3 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint MurmurHash3(string str)
        {
            const uint seed = 0xc58f1a7b;
            uint hash = seed;
            uint c1 = 0xcc9e2d51;
            uint c2 = 0x1b873593;

            var span = str.AsSpan();
            ref var local = ref MemoryMarshal.GetReference(span);

            for (var i = 0; i < span.Length; i++)
            {
                var k1 = (uint)Unsafe.Add(ref local, i);
                k1 *= c1;
                k1 = (k1 << 15) | (k1 >> (32 - 15));
                k1 *= c2;

                hash ^= k1;
                hash = (hash << 13) | (hash >> (32 - 13));
                hash = hash * 5 + 0xe6546b64;
            }

            hash ^= (uint)str.Length;
            hash ^= hash >> 16;
            hash *= 0x85ebca6b;
            hash ^= hash >> 13;
            hash *= 0xc2b2ae35;
            hash ^= hash >> 16;
            return hash;
        }

        /// <summary>
        /// 使用 <see cref="XxHash64" /> 根据字符串的 UTF-16 字节表示计算一个 <see cref="long" /> 值。
        /// </summary>
        /// <param name="str">待计算的字符串。</param>
        /// <returns>XxHash64 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long ComputeHash64(string str) => Hash64(MemoryMarshal.AsBytes(str.AsSpan()));

        /// <summary>
        /// 使用 <see cref="XxHash32" /> 根据字符串的 UTF-16 字节表示计算一个 <see cref="int" /> 值。
        /// </summary>
        /// <param name="obj">待计算的字符串。</param>
        /// <param name="seed">XxHash32 种子。按位转换为底层 API 使用的有符号整数。</param>
        /// <returns>XxHash32 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Hash32(string obj, uint seed = 0) => Hash32(MemoryMarshal.AsBytes(obj.AsSpan()), seed);

        /// <summary>
        /// 使用 <see cref="XxHash32" /> 根据非托管值的内存表示计算一个 <see cref="int" /> 值。
        /// </summary>
        /// <typeparam name="T">非托管值类型。</typeparam>
        /// <param name="obj">待计算的值。</param>
        /// <param name="seed">XxHash32 种子。按位转换为底层 API 使用的有符号整数。</param>
        /// <returns>XxHash32 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Hash32<T>(in T obj, uint seed = 0) where T : unmanaged => Hash32(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in obj)), Unsafe.SizeOf<T>()),
            seed);

        /// <summary>
        /// 使用 System.IO.Hashing 提供的 XxHash32 实现计算字节序列的哈希值。
        /// </summary>
        /// <param name="buffer">待计算的字节序列。</param>
        /// <param name="seed">XxHash32 种子。</param>
        /// <returns>XxHash32 的有符号 32 位结果。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash32(ReadOnlySpan<byte> buffer, uint seed = 0) =>
            unchecked((int)XxHash32.HashToUInt32(buffer, unchecked((int)seed)));

        /// <summary>
        /// 使用 <see cref="XxHash64" /> 根据非托管值的内存表示计算一个 <see cref="long" /> 值。
        /// </summary>
        /// <typeparam name="T">非托管值类型。</typeparam>
        /// <param name="obj">待计算的值。</param>
        /// <param name="seed">XxHash64 种子。按位转换为底层 API 使用的有符号整数。</param>
        /// <returns>XxHash64 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Hash64<T>(in T obj, ulong seed = 0) where T : unmanaged => Hash64(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in obj)), Unsafe.SizeOf<T>()),
            seed);

        /// <summary>
        /// 使用 <see cref="XxHash64" /> 根据字符串的 UTF-16 字节表示计算一个 <see cref="long" /> 值。
        /// </summary>
        /// <param name="obj">待计算的字符串。</param>
        /// <param name="seed">XxHash64 种子。按位转换为底层 API 使用的有符号整数。</param>
        /// <returns>XxHash64 算法计算出的哈希值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Hash64(string obj, ulong seed = 0) => Hash64(MemoryMarshal.AsBytes(obj.AsSpan()), seed);

        /// <summary>
        /// 使用 System.IO.Hashing 提供的 XxHash64 实现计算字节序列的哈希值。
        /// </summary>
        /// <param name="buffer">待计算的字节序列。</param>
        /// <param name="seed">XxHash64 种子。</param>
        /// <returns>XxHash64 的有符号 64 位结果。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long Hash64(ReadOnlySpan<byte> buffer, ulong seed = 0) =>
            unchecked((long)XxHash64.HashToUInt64(buffer, unchecked((long)seed)));
    }
}

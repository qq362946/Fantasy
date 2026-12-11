using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Fantasy.Helper
{
    /// <summary>
    /// HashCode算法帮助类
    /// </summary>
    public static partial class HashCodeHelper
    {
        /// <summary>
        /// 计算两个字符串的HashCode
        /// </summary>
        /// <param name="a"></param>
        /// <param name="b"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetHashCode(string a, string b)
        {
            var hash = 17;
            hash = hash * 31 + a.GetHashCode();
            hash = hash * 31 + b.GetHashCode();
            return hash;
        }

        /// <summary>
        /// 使用bkdr算法生成一个long的值
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long GetBKDRHashCode(string str)
        {
            ulong hash = 0;
            const uint seed = 13131; //  如果要修改这个种子、建议选择一个质数来做种子 31 131 1313 13131 131313 etc..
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
        /// 使用MurmurHash3算法生成一个uint的值
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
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
        /// 使用MurmurHash3算法生成一个long的值
        /// </summary>
        /// <param name="str"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long ComputeHash64(string str) => Hash64(MemoryMarshal.AsBytes(str.AsSpan()));

        /// <summary>
        /// 根据字符串计算一个Hash值
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="seed"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Hash32(string obj, uint seed = 0) => Hash32(obj.AsSpan(), seed);

        /// <summary>
        /// 根据字符串计算一个Hash值
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="seed"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Hash32<T>(in T obj, uint seed = 0) where T : unmanaged => Hash32(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in obj)), Unsafe.SizeOf<T>()),
            seed);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash32<T>(ReadOnlySpan<T> buffer, uint seed = 0) where T : unmanaged =>
            Hash32(MemoryMarshal.Cast<T, byte>(buffer), seed);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash32(ReadOnlySpan<byte> buffer, uint seed = 0)
        {
            const int CHUNK_SIZE = sizeof(uint) * 4;
            const uint PRIME_1 = 0x9E3779B1U;
            const uint PRIME_2 = 0x85EBCA77U;
            const uint PRIME_3 = 0xC2B2AE3DU;
            const uint PRIME_4 = 0x27D4EB2FU;
            const uint PRIME_5 = 0x165667B1U;

            var result = (uint)buffer.Length;
            var cursor = 0;

            if (buffer.Length >= CHUNK_SIZE)
            {
                var v1 = unchecked(seed + PRIME_1 + PRIME_2);
                var v2 = unchecked(seed + PRIME_2);
                var v3 = seed;
                var v4 = unchecked(seed - PRIME_1);

                while (true)
                {
                    v1 = Round(v1, ReadU32LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());
                    v2 = Round(v2, ReadU32LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());
                    v3 = Round(v3, ReadU32LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());
                    v4 = Round(v4, ReadU32LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());

                    if (unchecked(buffer.Length - cursor) < CHUNK_SIZE)
                        break;
                }

                result = unchecked(result + (RotateLeft(v1, 1) + (RotateLeft(v2, 7) + (RotateLeft(v3, 12) + RotateLeft(v4, 18)))));
            }
            else
            {
                result = unchecked(result + (seed + PRIME_5));
            }

            return unchecked((int)Finalize(result, buffer, cursor));

            static uint Finalize(uint input, ReadOnlySpan<byte> data, int cursor)
            {
                var len = unchecked(data.Length - cursor);

                while (len >= 4)
                {
                    input = unchecked(input + ReadU32LittleEndian(data, cursor) * PRIME_3);
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());
                    len = unchecked(len - Unsafe.SizeOf<uint>());
                    input = unchecked(RotateLeft(input, 17) * PRIME_4);
                }

                while (len > 0)
                {
                    input = unchecked(input + (uint)data[cursor] * PRIME_5);
                    cursor = unchecked(cursor + Unsafe.SizeOf<byte>());
                    len = unchecked(len - Unsafe.SizeOf<byte>());
                    input = unchecked(RotateLeft(input, 11) * PRIME_1);
                }

                return Avalanche(input);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static uint Round(uint acc, uint input) => unchecked(RotateLeft(acc + input * PRIME_2, 13) * PRIME_1);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static uint Avalanche(uint input)
            {
                input ^= input >> 15;
                input = unchecked(input * PRIME_2);
                input ^= input >> 13;
                input = unchecked(input * PRIME_3);
                input ^= input >> 16;
                return input;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static uint ReadU32LittleEndian(ReadOnlySpan<byte> source, int start)
            {
                var result = Unsafe.ReadUnaligned<uint>(ref MemoryMarshal.GetReference(source.Slice(start)));
                if (BitConverter.IsLittleEndian)
                    return result;

                return BinaryPrimitives.ReverseEndianness(result);
            }


            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static uint RotateLeft(uint value, int offset) => (value << offset) | (value >> unchecked(32 - offset));
        }

        /// <summary>
        /// 根据字符串计算一个Hash值
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="seed"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Hash64(string obj, ulong seed = 0) => Hash64(obj.AsSpan(), seed);

        /// <summary>
        /// 根据字符串计算一个Hash值
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="seed"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Hash64<T>(in T obj, ulong seed = 0) where T : unmanaged => Hash64(
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in obj)), Unsafe.SizeOf<T>()),
            seed);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long Hash64<T>(ReadOnlySpan<T> buffer, ulong seed = 0) where T : unmanaged =>
            Hash64(MemoryMarshal.Cast<T, byte>(buffer), seed);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long Hash64(ReadOnlySpan<byte> buffer, ulong seed = 0)
        {
            const int CHUNK_SIZE = sizeof(ulong) * 4;
            const ulong PRIME_1 = 0x9E3779B185EBCA87UL;
            const ulong PRIME_2 = 0xC2B2AE3D27D4EB4FUL;
            const ulong PRIME_3 = 0x165667B19E3779F9UL;
            const ulong PRIME_4 = 0x85EBCA77C2B2AE63UL;
            const ulong PRIME_5 = 0x27D4EB2F165667C5UL;

            var inputLen = (ulong)buffer.Length;
            var cursor = 0;
            ulong result;

            if (buffer.Length >= CHUNK_SIZE)
            {
                var v1 = unchecked(seed + PRIME_1 + PRIME_2);
                var v2 = unchecked(seed + PRIME_2);
                var v3 = seed;
                var v4 = unchecked(seed - PRIME_1);

                while (true)
                {
                    v1 = Round(v1, ReadU64LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<ulong>());
                    v2 = Round(v2, ReadU64LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<ulong>());
                    v3 = Round(v3, ReadU64LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<ulong>());
                    v4 = Round(v4, ReadU64LittleEndian(buffer, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<ulong>());

                    if (unchecked(buffer.Length - cursor) < CHUNK_SIZE)
                        break;
                }

                result = unchecked(RotateLeft(v1, 1) + RotateLeft(v2, 7) + RotateLeft(v3, 12) + RotateLeft(v4, 18));

                result = MergeRound(result, v1);
                result = MergeRound(result, v2);
                result = MergeRound(result, v3);
                result = MergeRound(result, v4);
            }
            else
            {
                result = unchecked(seed + PRIME_5);
            }

            result = unchecked(result + inputLen);

            return unchecked((long)Finalize(result, buffer, cursor));

            static ulong Finalize(ulong input, ReadOnlySpan<byte> data, int cursor)
            {
                var len = unchecked(data.Length - cursor);

                while (len >= 8)
                {
                    input ^= Round(0UL, ReadU64LittleEndian(data, cursor));
                    cursor = unchecked(cursor + Unsafe.SizeOf<ulong>());
                    len = unchecked(len - Unsafe.SizeOf<ulong>());
                    input = unchecked(RotateLeft(input, 27) * PRIME_1 + PRIME_4);
                }

                if (len >= 4)
                {
                    input ^= unchecked((ulong)ReadU32LittleEndian(data, cursor) * PRIME_1);
                    cursor = unchecked(cursor + Unsafe.SizeOf<uint>());
                    len = unchecked(len - Unsafe.SizeOf<uint>());
                    input = unchecked(RotateLeft(input, 23) * PRIME_2 + PRIME_3);
                }

                while (len > 0)
                {
                    input ^= unchecked((ulong)data[cursor] * PRIME_5);
                    cursor = unchecked(cursor + Unsafe.SizeOf<byte>());
                    len = unchecked(len - Unsafe.SizeOf<byte>());
                    input = unchecked(RotateLeft(input, 11) * PRIME_1);
                }

                return Avalanche(input);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ulong Round(ulong acc, ulong input) => unchecked(RotateLeft(acc + input * PRIME_2, 31) * PRIME_1);

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ulong MergeRound(ulong acc, ulong val)
            {
                acc ^= Round(0UL, val);
                return unchecked(acc * PRIME_1 + PRIME_4);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ulong Avalanche(ulong input)
            {
                input ^= input >> 33;
                input = unchecked(input * PRIME_2);
                input ^= input >> 29;
                input = unchecked(input * PRIME_3);
                input ^= input >> 32;
                return input;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ulong ReadU64LittleEndian(ReadOnlySpan<byte> source, int start)
            {
                var result = Unsafe.ReadUnaligned<ulong>(ref MemoryMarshal.GetReference(source.Slice(start)));
                if (BitConverter.IsLittleEndian)
                    return result;

                return BinaryPrimitives.ReverseEndianness(result);
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static uint ReadU32LittleEndian(ReadOnlySpan<byte> source, int start)
            {
                var result = Unsafe.ReadUnaligned<uint>(ref MemoryMarshal.GetReference(source.Slice(start)));
                if (BitConverter.IsLittleEndian)
                    return result;

                return BinaryPrimitives.ReverseEndianness(result);
            }


            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ulong RotateLeft(ulong value, int offset) => (value << offset) | (value >> unchecked(64 - offset));
        }
    }
}

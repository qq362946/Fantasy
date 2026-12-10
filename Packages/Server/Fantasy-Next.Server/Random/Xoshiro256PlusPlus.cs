using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

#pragma warning disable CS9084 // Struct member returns 'this' or other instance members by reference.

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     表示一种伪随机数生成器；该算法生成
    ///     满足随机性统计要求的数字序列。
    /// </summary>
    /// <remarks>https://xoshiro.di.unimi.it/xoshiro256plusplus.c</remarks>
    public sealed class Xoshiro256PlusPlus
    {
        /// <summary>
        ///     表示生成器状态。
        /// </summary>
        private State _state;

        /// <summary>
        ///     使用指定状态初始化此类的新实例。
        /// </summary>
        /// <param name="state">伪随机数生成器的状态。</param>
        private Xoshiro256PlusPlus(State state) => _state = state;

        /// <summary>
        ///     根据初始状态字创建伪随机数生成器。
        /// </summary>
        /// <param name="s0">第一个初始状态字。</param>
        /// <param name="s1">第二个初始状态字。</param>
        /// <param name="s2">第三个初始状态字。</param>
        /// <param name="s3">第四个初始状态字。</param>
        /// <returns>根据指定状态字初始化的伪随机数生成器。</returns>
        /// <exception cref="ArgumentNullException">
        ///     当指定状态为未初始化的全零状态时抛出。
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Xoshiro256PlusPlus Create(ulong s0, ulong s1, ulong s2, ulong s3) => new(State.Create(s0, s1, s2, s3));

        /// <summary>
        ///     根据序列化状态字节创建伪随机数生成器。
        /// </summary>
        /// <param name="buffer">包含序列化状态数据的字节跨度。</param>
        /// <returns>从 <paramref name="buffer" /> 初始化的伪随机数生成器。</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     当 <paramref name="buffer" /> 短于状态大小时抛出。
        /// </exception>
        /// <exception cref="ArgumentNullException">
        ///     当 反序列化状态表示未初始化的全零状态时抛出。
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Xoshiro256PlusPlus Create(ReadOnlySpan<byte> buffer) => new(State.Create(buffer));

        /// <summary>
        ///     使用非确定性系统随机源作为种子创建新实例。
        /// </summary>
        /// <returns>无法复现其序列的新实例。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [SkipLocalsInit]
        public static Xoshiro256PlusPlus Create()
        {
            State state = default;
            Span<byte> seed = stackalloc byte[Unsafe.SizeOf<State>()];
            while ((state._s0 | state._s1 | state._s2 | state._s3) == 0UL)
            {
                RandomNumberGenerator.Fill(seed);
                state = RandomHelpers.ReadUnaligned<State>(seed);
            }

            return new Xoshiro256PlusPlus(state);
        }

        /// <summary>
        ///     创建一个由随机选取字符填充的字符串，字符来自 <paramref name="source" />.
        /// </summary>
        /// <param name="source">用于填充字符串的字符。</param>
        /// <param name="stringLength">要返回的字符串长度。</param>
        /// <returns>由随机选取元素填充的字符串，元素来自 <paramref name="source" />.</returns>
        /// <exception cref="ArgumentException">当 <paramref name="source" /> 为空时抛出。</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     当 <paramref name="stringLength" /> 不是零或正数时抛出。
        /// </exception>
        /// <seealso cref="GetItems{T}(ReadOnlySpan{T}, Span{T})" />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string GetString(ReadOnlySpan<char> source, int stringLength) => _state.GetString(source, stringLength);

        /// <summary>
        ///     创建一个填充随机十六进制字符的字符串。
        /// </summary>
        /// <param name="stringLength">要创建的字符串长度。</param>
        /// <param name="lowercase">
        ///     <see langword="true" /> 十六进制字符是否使用小写；
        ///     <see langword="false" /> 是否使用大写。默认值为 <see langword="false" />.
        /// </param>
        /// <returns>由随机十六进制字符填充的字符串。</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     当 <paramref name="stringLength" /> 为负数时抛出。
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string GetHexString(int stringLength, bool lowercase = false) => _state.GetHexString(stringLength, lowercase);

        /// <summary>
        ///     用随机十六进制字符填充缓冲区。
        /// </summary>
        /// <param name="destination">接收字符的缓冲区。</param>
        /// <param name="lowercase">
        ///     <see langword="true" /> 十六进制字符是否使用小写；
        ///     <see langword="false" /> 是否使用大写。默认值为 <see langword="false" />.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetHexString(Span<char> destination, bool lowercase = false) => _state.GetHexString(destination, lowercase);

        /// <summary>
        ///     就地打乱缓冲区。
        /// </summary>
        /// <param name="buffer">要打乱的缓冲区。</param>
        /// <typeparam name="T">缓冲区的类型。</typeparam>
        /// <remarks>
        ///     此方法使用 <see cref="NextI32(int, int)" /> 来选择
        ///     用于打乱的值。此方法的时间复杂度为 O(n)。
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Shuffle<T>(Span<T> buffer) => _state.Shuffle(buffer);

        /// <summary>
        ///     使用给定选项集中随机选取的元素填充指定缓冲区。
        /// </summary>
        /// <param name="source">用于填充缓冲区的元素。</param>
        /// <param name="destination">要填充元素的缓冲区。</param>
        /// <typeparam name="T">缓冲区的类型。</typeparam>
        /// <exception cref="ArgumentException">当 <paramref name="source" /> 为空时抛出。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetItems<T>(ReadOnlySpan<T> source, Span<T> destination) => _state.GetItems(source, destination);

        /// <summary>
        ///     从缓冲区中随机选择元素。
        /// </summary>
        /// <param name="buffer">元素缓冲区。</param>
        /// <typeparam name="T">缓冲区中元素的类型。</typeparam>
        /// <returns>从缓冲区中随机选取的元素。</returns>
        /// <exception cref="ArgumentException">当 <paramref name="buffer" /> 为空时抛出。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T Choose<T>(Span<T> buffer) => ref _state.Choose(buffer);

        /// <summary>
        ///     从缓冲区中随机选择元素。
        /// </summary>
        /// <param name="buffer">元素缓冲区。</param>
        /// <typeparam name="T">缓冲区中元素的类型。</typeparam>
        /// <returns>从缓冲区中随机选取的元素。</returns>
        /// <exception cref="ArgumentException">当 <paramref name="buffer" /> 为空时抛出。</exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref readonly T ChooseReadOnly<T>(ReadOnlySpan<T> buffer) => ref _state.ChooseReadOnly(buffer);

        /// <summary>
        ///     返回小于指定上限的随机 64 位双精度浮点数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        /// </param>
        /// <returns>
        ///     上限为正数时返回 [0, maxValue) 中的值；上限为负数时返回 (maxValue, 0] 中的值；
        ///     上限为零时返回零。
        /// </returns>
        /// <seealso cref="NextF64()" />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double LerpF64(double maxValue) => _state.LerpF64(maxValue);

        /// <summary>
        ///     返回指定范围内的随机 64 位双精度浮点数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        /// <seealso cref="NextF64()" />
        /// <remarks>
        ///     由于浮点舍入，返回值可能等于
        ///     <paramref name="maxValue" /> 尽管该范围名义上不包含该上界。
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double LerpF64(double minValue, double maxValue) => _state.LerpF64(minValue, maxValue);

        /// <summary>
        ///     返回小于指定上限的随机 32 位单精度浮点数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        /// </param>
        /// <returns>
        ///     上限为正数时返回 [0, maxValue) 中的值；上限为负数时返回 (maxValue, 0] 中的值；
        ///     上限为零时返回零。
        /// </returns>
        /// <seealso cref="NextF32()" />
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float LerpF32(float maxValue) => _state.LerpF32(maxValue);

        /// <summary>
        ///     返回指定范围内的随机 32 位单精度浮点数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        /// <seealso cref="NextF32()" />
        /// <remarks>
        ///     由于浮点舍入，返回值可能等于
        ///     <paramref name="maxValue" /> 尽管该范围名义上不包含该上界。
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float LerpF32(float minValue, float maxValue) => _state.LerpF32(minValue, maxValue);

        /// <summary>
        ///     返回非负随机整数。
        /// </summary>
        /// <returns>
        ///     32 位无符号整数，大于或等于 0 且小于 <see cref="uint.MaxValue" />.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint NextU32() => _state.NextU32();

        /// <summary>
        ///     返回小于指定上限的非负随机整数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        ///     <paramref name="maxValue" /> 必须大于或等于 0.
        /// </param>
        /// <returns>
        ///     大于或等于零且小于 <paramref name="maxValue" /> 的整数；
        ///     如果上限为零，则返回零。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint NextU32(uint maxValue) => _state.NextU32(maxValue);

        /// <summary>
        ///     返回指定范围内的非负随机整数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />；
        ///     即返回值范围包含
        ///     <paramref name="minValue" /> 但不包含 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint NextU32(uint minValue, uint maxValue) => _state.NextU32(minValue, maxValue);

        /// <summary>
        ///     返回非负随机整数。
        /// </summary>
        /// <returns>
        ///     64 位无符号整数，大于或
        ///     等于 0 且小于 <see cref="ulong.MaxValue" />.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong NextU64() => _state.NextU64();

        /// <summary>
        ///     返回小于指定上限的非负随机整数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        ///     <paramref name="maxValue" /> 必须大于或等于 0.
        /// </param>
        /// <returns>
        ///     大于或等于零且小于 <paramref name="maxValue" /> 的整数；
        ///     如果上限为零，则返回零。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong NextU64(ulong maxValue) => _state.NextU64(maxValue);

        /// <summary>
        ///     返回指定范围内的非负随机整数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />；
        ///     即返回值范围包含
        ///     <paramref name="minValue" /> 但不包含 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong NextU64(ulong minValue, ulong maxValue) => _state.NextU64(minValue, maxValue);

        /// <summary>
        ///     返回非负随机整数。
        /// </summary>
        /// <returns>
        ///     32 位有符号整数，大于或等于 0 且小于 <see cref="int.MaxValue" />.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int NextI32() => _state.NextI32();

        /// <summary>
        ///     返回小于指定上限的非负随机整数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        ///     <paramref name="maxValue" /> 必须大于或等于 0.
        /// </param>
        /// <returns>
        ///     大于或等于零且小于 <paramref name="maxValue" /> 的整数；
        ///     如果上限为零，则返回零。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int NextI32(int maxValue) => _state.NextI32(maxValue);

        /// <summary>
        ///     返回指定范围内的非负随机整数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />；
        ///     即返回值范围包含
        ///     <paramref name="minValue" /> 但不包含 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int NextI32(int minValue, int maxValue) => _state.NextI32(minValue, maxValue);

        /// <summary>
        ///     返回非负随机整数。
        /// </summary>
        /// <returns>
        ///     64 位有符号整数，大于或等于 0 且小于 <see cref="long.MaxValue" />.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long NextI64() => _state.NextI64();

        /// <summary>
        ///     返回小于指定上限的非负随机整数。
        /// </summary>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。
        ///     <paramref name="maxValue" /> 必须大于或等于 0.
        /// </param>
        /// <returns>
        ///     大于或等于零且小于 <paramref name="maxValue" /> 的整数；
        ///     如果上限为零，则返回零。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long NextI64(long maxValue) => _state.NextI64(maxValue);

        /// <summary>
        ///     返回指定范围内的非负随机整数。
        /// </summary>
        /// <param name="minValue">随机数返回值的包含下界。</param>
        /// <param name="maxValue">
        ///     随机数返回值的独占上界。 <paramref name="maxValue" />
        ///     必须大于或等于 <paramref name="minValue" />.
        /// </param>
        /// <returns>
        ///     大于或等于 <paramref name="minValue" /> 且小于 <paramref name="maxValue" />；
        ///     即返回值范围包含
        ///     <paramref name="minValue" /> 但不包含 <paramref name="maxValue" />。但是，如果
        ///     <paramref name="minValue" /> 等于 <paramref name="maxValue" /> 时返回 <paramref name="minValue" />。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long NextI64(long minValue, long maxValue) => _state.NextI64(minValue, maxValue);

        /// <summary>
        ///     返回大于或等于 0.0 且小于 1.0 的随机 64 位双精度浮点数。
        /// </summary>
        /// <returns>
        ///     返回值大于或等于 0.0 且小于 1.0。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public double NextF64() => _state.NextF64();

        /// <summary>
        ///     返回大于或等于 0.0 且小于 1.0 的随机 32 位单精度浮点数。
        /// </summary>
        /// <returns>
        ///     返回值大于或等于 0.0 且小于 1.0。
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float NextF32() => _state.NextF32();

        /// <summary>
        ///     用随机数填充指定字节缓冲区。
        /// </summary>
        /// <param name="buffer">要填充随机数的字节缓冲区。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void NextBytes(Span<byte> buffer) => _state.NextBytes(buffer);

        /// <summary>
        ///     向指定内存块填充随机字节。
        /// </summary>
        /// <param name="startAddress">随机字节将写入的内存位置引用。</param>
        /// <param name="byteCount">要填充随机数的字节数。</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void NextBytes(ref byte startAddress, nuint byteCount) => _state.NextBytes(ref startAddress, byteCount);

        /// <summary>
        ///     生成随机 <see cref="bool" /> 值。
        /// </summary>
        /// <returns><see langword="true" /> 或 <see langword="false" />。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NextBool() => _state.NextBool();

        /// <summary>
        ///     生成随机 <see cref="bool" /> 值。
        /// </summary>
        /// <param name="trueProbability">
        ///     返回 <see langword="true" />, 的概率，范围为 [0.0, 1.0]。
        /// </param>
        /// <returns><see langword="true" /> 或 <see langword="false" />。</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     当 <paramref name="trueProbability" /> 超出范围 [0.0, 1.0]。
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool NextBool(double trueProbability) => _state.NextBool(trueProbability);

        /// <summary>
        ///     生成可直接复制类型的随机值。
        /// </summary>
        /// <typeparam name="T">可直接复制类型。</typeparam>
        /// <returns>生成的随机值。</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T Next<T>() where T : unmanaged
#if NET9_0_OR_GREATER
            , allows ref struct
#endif
            => _state.Next<State, T>();

        /// <summary>
        ///     向指定引用写入指定可直接复制类型的随机值。
        /// </summary>
        /// <param name="destination">要写入随机数据的内存位置引用。</param>
        /// <typeparam name="T">可直接复制类型。</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Next<T>(ref T destination) where T : unmanaged
#if NET9_0_OR_GREATER
            , allows ref struct
#endif
            => _state.Next(ref destination);

        /// <summary>
        ///     表示 Xoshiro 生成器的状态。
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct State : IRandomState
        {
            /// <summary>
            ///     表示 Xoshiro 生成器的四个 64 位状态字。
            /// </summary>
            internal ulong _s0, _s1, _s2, _s3;

            /// <summary>
            ///     根据状态初始化此类的新实例。
            /// </summary>
            /// <param name="s0">第一个状态字的值。</param>
            /// <param name="s1">第二个状态字的值。</param>
            /// <param name="s2">第三个状态字的值。</param>
            /// <param name="s3">第四个状态字的值。</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private State(ulong s0, ulong s1, ulong s2, ulong s3)
            {
                _s0 = s0;
                _s1 = s1;
                _s2 = s2;
                _s3 = s3;
            }

            /// <summary>
            ///     根据指定状态字创建新状态。
            /// </summary>
            /// <param name="s0">第一个状态字的值。</param>
            /// <param name="s1">第二个状态字的值。</param>
            /// <param name="s2">第三个状态字的值。</param>
            /// <param name="s3">第四个状态字的值。</param>
            /// <returns>新创建的状态。</returns>
            /// <exception cref="ArgumentNullException">
            ///     当 反序列化状态表示未初始化的全零状态时抛出。
            /// </exception>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static State Create(ulong s0, ulong s1, ulong s2, ulong s3)
            {
                var state = new State(s0, s1, s2, s3);
                if ((state._s0 | state._s1 | state._s2 | state._s3) == 0UL)
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument._dummy);
                return state;
            }

            /// <summary>
            ///     根据字节初始化此类的新实例。
            /// </summary>
            /// <param name="buffer">包含序列化状态数据的字节跨度。</param>
            /// <returns>新创建的状态。</returns>
            /// <exception cref="ArgumentOutOfRangeException">
            ///     当 <paramref name="buffer" /> 短于状态大小时抛出。
            /// </exception>
            /// <exception cref="ArgumentNullException">
            ///     当 反序列化状态表示未初始化的全零状态时抛出。
            /// </exception>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static State Create(ReadOnlySpan<byte> buffer)
            {
                var state = RandomHelpers.ReadUnaligned<State>(buffer);
                if ((state._s0 | state._s1 | state._s2 | state._s3) == 0UL)
                    ThrowHelper.ThrowArgumentNullException(ExceptionArgument.buffer);
                return state;
            }

            /// <summary>
            ///     返回非负随机整数。
            /// </summary>
            /// <returns>64 位无符号整数。</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private ulong Next()
            {
                var result = unchecked(BitOperationsHelpers.RotateLeft(_s0 + _s3, 23) + _s0);
                var t = _s1 << 17;
                _s2 ^= _s0;
                _s3 ^= _s1;
                _s1 ^= _s2;
                _s0 ^= _s3;
                _s2 ^= t;
                _s3 = BitOperationsHelpers.RotateLeft(_s3, 45);
                return result;
            }

            /// <summary>
            ///     返回非负随机整数。
            /// </summary>
            /// <returns>32 位无符号整数。</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public uint Next32() => (uint)(Next64() >> 32);

            /// <summary>
            ///     返回非负随机整数。
            /// </summary>
            /// <returns>64 位无符号整数。</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public ulong Next64()
            {
                var state = this;
                var result = state.Next();
                this = state;
                return result;
            }

            /// <summary>
            ///     用随机数填充指定字节缓冲区。
            /// </summary>
            /// <param name="buffer">要填充随机数的字节缓冲区。</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void NextBytes(Span<byte> buffer)
            {
                var state = this;
                for (; buffer.Length >= 8; buffer = buffer.Slice(8))
                {
                    var num1 = state.Next();
                    Unsafe.WriteUnaligned(ref MemoryMarshal.GetReference(buffer), num1);
                }

                if (!buffer.IsEmpty)
                {
                    var num2 = state.Next();
                    Unsafe.CopyBlockUnaligned(ref MemoryMarshal.GetReference(buffer), ref Unsafe.As<ulong, byte>(ref num2), (uint)buffer.Length);
                }

                this = state;
            }

            /// <summary>
            ///     生成随机 <see cref="bool" /> 值。
            /// </summary>
            /// <returns><see langword="true" /> 或 <see langword="false" />。</returns>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool NextBool() => BinaryNumberHelpers.IsOddInteger(Next64());
        }
    }
}

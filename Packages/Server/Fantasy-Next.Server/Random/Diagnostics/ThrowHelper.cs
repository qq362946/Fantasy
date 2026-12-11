using System;
#pragma warning disable CS8632
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

#if NET7_0_OR_GREATER
using System.Numerics;
#endif

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     Provides helper methods for validating arguments and throwing standard exceptions with consistent messaging.
    /// </summary>
    internal static class ThrowHelper
    {
        /// <summary>
        ///     Throws an <see cref="ArgumentOutOfRangeException" /> if <paramref name="value" /> is negative.
        /// </summary>
        /// <param name="value">The argument to validate as non-negative.</param>
        /// <param name="paramName">The name of the parameter with which <paramref name="value" /> corresponds.</param>
        /// <typeparam name="T">The type of the value to validate.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfNegative<T>(T value, ExceptionArgument paramName) where T : unmanaged,
#if NET7_0_OR_GREATER
            ISignedNumber<T>
#else
            IComparable<T>
#endif
        {
#if NET7_0_OR_GREATER
            if (T.IsNegative(value))
#else
            if (value.CompareTo(default) < 0)
#endif
                throw new ArgumentOutOfRangeException(GetArgumentName(paramName), value, SR.ArgumentOutOfRange_MustBeNonNegative);
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentOutOfRangeException" /> if
        ///     <paramref name="value" /> is less than <paramref name="other" />.
        /// </summary>
        /// <param name="value">
        ///     The argument to validate as greater than or equal to <paramref name="other" />.
        /// </param>
        /// <param name="other">The value to compare with <paramref name="value" />.</param>
        /// <param name="paramName">The name of the parameter with which <paramref name="value" /> corresponds.</param>
        /// <typeparam name="T">The type of the values to compare.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfLessThan<T>(T value, T other, ExceptionArgument paramName) where T : unmanaged, IComparable<T>
        {
            if (value.CompareTo(other) < 0)
                throw new ArgumentOutOfRangeException(GetArgumentName(paramName), value, SR.ArgumentOutOfRange_MustBeGreaterOrEqual);
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentOutOfRangeException" /> if
        ///     <paramref name="value" /> is not equal to <paramref name="other" />.
        /// </summary>
        /// <param name="value">The argument to validate as equal to <paramref name="other" />.</param>
        /// <param name="other">The value to compare with <paramref name="value" />.</param>
        /// <param name="paramName">The name of the parameter with which <paramref name="value" /> corresponds.</param>
        /// <typeparam name="T">The type of the values to compare.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfNotEqual<T>(T value, T other, ExceptionArgument paramName) where T : unmanaged, IEquatable<T>
        {
            if (!value.Equals(other))
                throw new ArgumentOutOfRangeException(GetArgumentName(paramName), value, SR.Format(SR.ArgumentOutOfRange_MustBeEqual, value, other));
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentOutOfRangeException" /> if
        ///     <paramref name="value" /> is not in the range [0.0, 1.0].
        /// </summary>
        /// <param name="value">The argument to validate as a probability in the range [0.0, 1.0] inclusive.</param>
        /// <param name="paramName">The name of the parameter with which <paramref name="value" /> corresponds.</param>
        /// <remarks>
        ///     <see cref="double.NaN" /> compares false against both bounds, so the test is written
        ///     as a negated in-range check in order to reject it.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfProbabilityOutOfRange(double value, ExceptionArgument paramName)
        {
            if (!(value >= 0.0 && value <= 1.0))
                throw new ArgumentOutOfRangeException(GetArgumentName(paramName), value, SR.ArgumentOutOfRange_MustBeBetweenZeroAndOne);
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentException" /> if <paramref name="argument" /> is empty.
        /// </summary>
        /// <param name="argument">The buffer to validate.</param>
        /// <param name="paramName">
        ///     The name of the parameter with which <paramref name="argument" /> corresponds.
        /// </param>
        /// <typeparam name="T">The type of the elements in the buffer.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfSpanEmpty<T>(Span<T> argument, ExceptionArgument paramName)
        {
            if (argument.IsEmpty)
                throw new ArgumentException(SR.Argument_Empty, GetArgumentName(paramName));
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentException" /> if <paramref name="argument" /> is empty.
        /// </summary>
        /// <param name="argument">The buffer to validate.</param>
        /// <param name="paramName">
        ///     The name of the parameter with which <paramref name="argument" /> corresponds.
        /// </param>
        /// <typeparam name="T">The type of the elements in the buffer.</typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ThrowIfReadOnlySpanEmpty<T>(ReadOnlySpan<T> argument, ExceptionArgument paramName)
        {
            if (argument.IsEmpty)
                throw new ArgumentException(SR.Argument_Empty, GetArgumentName(paramName));
        }

        /// <summary>
        ///     Throws an <see cref="ArgumentNullException" /> for null arguments.
        /// </summary>
        /// <param name="paramName">The name of the parameter that is null.</param>
        [DoesNotReturn]
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ThrowArgumentNullException(ExceptionArgument paramName) => throw new ArgumentNullException(GetArgumentName(paramName));

        /// <summary>
        ///     Throws a <see cref="NotSupportedException" />.
        /// </summary>
        [DoesNotReturn]
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ThrowNotSupportedException() => throw new NotSupportedException();

        /// <summary>
        ///     Throws a <see cref="InvalidOperationException" />.
        /// </summary>
        [DoesNotReturn]
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ThrowInvalidOperationException() => throw new InvalidOperationException();

        /// <summary>
        ///     Returns the argument name string associated with the specified <see cref="ExceptionArgument" /> value.
        /// </summary>
        /// <param name="argument">The <see cref="ExceptionArgument" /> value to convert.</param>
        /// <returns>
        ///     The name of the parameter, or <see langword="null" /> if
        ///     <paramref name="argument" /> has no corresponding name.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string? GetArgumentName(ExceptionArgument argument) => argument switch
        {
            ExceptionArgument.buffer => "buffer",
            ExceptionArgument.seed => "seed",
            ExceptionArgument.source => "source",
            ExceptionArgument.stringLength => "stringLength",
            ExceptionArgument.trueProbability => "trueProbability",
            _ => null
        };
    }
}

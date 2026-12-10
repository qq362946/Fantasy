using System;

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     Contains constant string resources used for exception messages and formatting.
    /// </summary>
    internal static class SR
    {
        /// <summary>
        ///     The resource key for an error indicating that a value must not be negative.
        /// </summary>
        public const string ArgumentOutOfRange_MustBeNonNegative = "MustBeNonNegative";

        /// <summary>
        ///     The resource key for an error indicating that a value must be greater than or equal to another value.
        /// </summary>
        public const string ArgumentOutOfRange_MustBeGreaterOrEqual = "MustBeGreaterOrEqual";

        /// <summary>
        ///     The format string for an error indicating that an actual value must equal an expected value.
        /// </summary>
        public const string ArgumentOutOfRange_MustBeEqual = "MustBeEqual: actual: {0}, expected: {1}";

        /// <summary>
        ///     The resource key for an error indicating that a value must be between zero and one.
        /// </summary>
        public const string ArgumentOutOfRange_MustBeBetweenZeroAndOne = "MustBeBetweenZeroAndOne";

        /// <summary>
        ///     The resource key for an error indicating that an argument is empty.
        /// </summary>
        public const string Argument_Empty = "Empty";

        /// <summary>
        ///     Returns the result of processing a composite format string with two arguments.
        /// </summary>
        /// <param name="format">The composite format string.</param>
        /// <param name="arg0">The first argument to format.</param>
        /// <param name="arg1">The second argument to format.</param>
        /// <typeparam name="T0">The type of the first argument to format.</typeparam>
        /// <typeparam name="T1">The type of the second argument to format.</typeparam>
        /// <returns>The formatted string.</returns>
        public static string Format<T0, T1>(string format, T0 arg0, T1 arg1) => string.Format(format, arg0, arg1);
    }
}

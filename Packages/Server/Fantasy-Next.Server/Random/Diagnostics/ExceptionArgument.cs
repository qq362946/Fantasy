// ReSharper disable ALL

namespace Fantasy.Randoms
{
    /// <summary>
    ///     Represents parameter names used in exception messages for argument validation failures.
    /// </summary>
    internal enum ExceptionArgument
    {
        /// <summary>
        ///     The name of the <c>buffer</c> argument.
        /// </summary>
        buffer,

        /// <summary>
        ///     The name of the <c>seed</c> argument.
        /// </summary>
        seed,

        /// <summary>
        ///     The name of the <c>source</c> argument.
        /// </summary>
        source,

        /// <summary>
        ///     The name of the <c>stringLength</c> argument.
        /// </summary>
        stringLength,

        /// <summary>
        ///     The name of the <c>trueProbability</c> argument.
        /// </summary>
        trueProbability,

        /// <summary>
        ///     A placeholder used when an exception has no associated argument.
        /// </summary>
        _dummy
    }
}

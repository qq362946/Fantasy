using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LightProto.Parser;

namespace LightProto
{
    public static partial class Serializer
    {
#if NET7_0_OR_GREATER
        public static int CalculateSize<T>(T message)
            where T : IProtoParser<T>
        {
            return T.ProtoWriter.CalculateSize(message);
        }

        public static long CalculateLongSize<T>(T message)
            where T : IProtoParser<T>
        {
            return T.ProtoWriter.CalculateLongSize(message);
        }

        /// <summary>
        /// Serializes the message to a byte array.
        /// </summary>
        /// <param name="message"> The message to serialize. </param>
        /// <typeparam name="T"> The type of the message. </typeparam>
        /// <returns> A byte array containing the serialized message. </returns>
        public static byte[] ToByteArray<T>(this T message)
            where T : IProtoParser<T> => ToByteArray(message, T.ProtoWriter);
#endif

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CalculateMessageSize<T>(this IProtoWriter<T> writer, T value)
        {
            var size = writer.CalculateSize(value);
            return writer.IsMessage ? CodedOutputStream.ComputeLengthSize(size) + size : size;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CalculateMessageSize(this IProtoWriter writer, object value)
        {
            var size = writer.CalculateSize(value);
            return writer.IsMessage ? CodedOutputStream.ComputeLengthSize(size) + size : size;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long CalculateLongMessageSize<T>(this IProtoWriter<T> writer, T value)
        {
            var size = writer.CalculateLongSize(value);
            return writer.IsMessage ? CodedOutputStream.ComputeLongLengthSize(size) + size : size;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long CalculateLongMessageSize(this IProtoWriter writer, object value)
        {
            var size = writer.CalculateLongSize(value);
            return writer.IsMessage ? CodedOutputStream.ComputeLongLengthSize(size) + size : size;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteMessageTo(this IProtoWriter writer, ref WriterContext output, object value)
        {
            if (writer.IsMessage)
            {
                output.WriteLongLength(writer.CalculateLongSize(value));
            }

            writer.WriteTo(ref output, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteMessageTo<T>(this IProtoWriter<T> writer, ref WriterContext output, T value)
        {
            if (writer.IsMessage)
            {
                output.WriteLongLength(writer.CalculateLongSize(value));
            }

            writer.WriteTo(ref output, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object ParseMessageFrom(this IProtoReader reader, ref ReaderContext input)
        {
            if (!reader.IsMessage)
            {
                return reader.ParseFrom(ref input);
            }

            var length = input.ReadInt64();
            var oldLimit = PushLimit(ref input, length);
            var message = reader.ParseFrom(ref input);
            PopLimit(ref input, oldLimit);
            return message;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void PopLimit(ref ReaderContext input, long oldLimit)
        {
            if (input.state.lastTag != 0)
            {
                throw InvalidProtocolBufferException.MoreDataAvailable();
            }

            // Check that we've read exactly as much data as expected.
            if (!SegmentedBufferHelper.IsReachedLimit(ref input.state))
            {
                throw InvalidProtocolBufferException.TruncatedMessage();
            }

            --input.state.recursionDepth;
            SegmentedBufferHelper.PopLimit(ref input.state, oldLimit);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long PushLimit(ref ReaderContext input, long length)
        {
            if (input.state.recursionDepth >= input.state.recursionLimit)
            {
                throw InvalidProtocolBufferException.RecursionLimitExceeded();
            }

            var oldLimit = SegmentedBufferHelper.PushLimit(ref input.state, length);
            ++input.state.recursionDepth;
            return oldLimit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T ParseMessageFrom<T>(this IProtoReader<T> reader, ref ReaderContext input)
        {
            if (!reader.IsMessage)
            {
                return reader.ParseFrom(ref input);
            }

            var length = input.ReadInt64();
            var oldLimit = PushLimit(ref input, length);
            var message = reader.ParseFrom(ref input);
            PopLimit(ref input, oldLimit);
            return message;
        }

        /// <summary>
        /// Serializes the message to a byte array.
        /// </summary>
        /// <param name="message"> The message to serialize. </param>
        /// <param name="writer"> The proto writer for the message. </param>
        /// <typeparam name="T"> The type of the message. </typeparam>
        /// <returns> A byte array containing the serialized message. </returns>
        public static byte[] ToByteArray<T>(this T message, IProtoWriter<T> writer)
        {
            if (!writer.IsMessage && writer is not ICollectionWriter)
            {
                writer = MessageWrapper<T>.ProtoWriter.From(writer);
            }
            var longSize = writer.CalculateLongSize(message);
            if (longSize > int.MaxValue)
                throw new OverflowException(
                    "Message size exceeds maximum array size. Use Stream-based serialization for messages larger than 2GB."
                );
            var buffer = new byte[(int)longSize];
            var span = buffer.AsSpan();
            WriterContext.Initialize(ref span, out var ctx);
            writer.WriteTo(ref ctx, message);
            ctx.Flush();
            return buffer;
        }

        /// <summary>
        /// Serializes the instance to the given destination stream.
        /// </summary>
        /// <param name="instance"> The instance to serialize. </param>
        /// <param name="destination"> The destination buffer to serialize to. </param>
        /// <param name="writer"> The proto writer to use for serialization. </param>
        /// <typeparam name="T"> The type of the instance to serialize. </typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SerializeTo<T>(this T instance, Stream destination, IProtoWriter<T> writer) =>
            Serialize(destination, instance, writer);

        /// <summary>
        /// Asynchronously serializes the instance to the given destination stream.
        /// The instance is encoded synchronously into a pooled buffer before asynchronous I/O begins.
        /// </summary>
        public static Task SerializeToAsync<T>(
            this T instance,
            Stream destination,
            IProtoWriter<T> writer,
            CancellationToken cancellationToken = default
        ) => SerializeAsync(destination, instance, writer, cancellationToken);

        /// <summary>
        /// Serializes the instance to the given destination buffer.
        /// </summary>
        /// <param name="instance"> The instance to serialize. </param>
        /// <param name="destination"> The destination buffer to serialize to. </param>
        /// <param name="writer"> The proto writer to use for serialization. </param>
        /// <typeparam name="T"> The type of the instance to serialize. </typeparam>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SerializeTo<T>(this T instance, IBufferWriter<byte> destination, IProtoWriter<T> writer) =>
            Serialize(destination, instance, writer);
    }
}

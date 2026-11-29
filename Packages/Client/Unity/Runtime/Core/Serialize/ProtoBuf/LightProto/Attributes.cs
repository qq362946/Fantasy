using System;
using System.Diagnostics.CodeAnalysis;
#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.

namespace LightProto
{
    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum)]
    public class ProtoContractAttribute : Attribute
    {
        /// <summary>
        /// Gets or sets the defined name of the type. This can be fully qualified , for example <c>.foo.bar.someType</c> if required.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// If true, the constructor for the type is bypassed during deserialization, meaning any field initializers
        /// or other initialization code is skipped.
        /// </summary>
        public bool SkipConstructor { get; set; } = false;

        /// <summary>
        /// Gets or sets the mechanism used to automatically infer field tags
        /// for members. This option should be used in advanced scenarios only.
        /// Please review the important notes against the ImplicitFields enumeration.
        /// </summary>
        public ImplicitFields ImplicitFields { get; set; }

        /// <summary>
        /// Gets or sets the first offset to use with implicit field tags;
        /// only used if ImplicitFields is set.
        /// </summary>
        public uint ImplicitFirstTag { get; set; } = 1;
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    [ExcludeFromCodeCoverage]
    public class ProtoMemberAttribute : Attribute
    {
        public ProtoMemberAttribute(uint tag)
        {
            Tag = tag;
        }

        public uint Tag { get; }
        public DataFormat DataFormat { get; set; } = DataFormat.Default;

        /// <summary>
        /// If true, the member must be present when deserializing; if it is not, an exception will be thrown.
        /// </summary>
        public bool IsRequired { get; set; } = false;
        public bool IsPacked { get; set; } = false;
        public string Name { get; set; } = string.Empty;
        public Type? ParserType { get; set; } = null;
    }

    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class ProtoMapAttribute : Attribute
    {
        public DataFormat KeyFormat { get; set; } = DataFormat.Default;
        public DataFormat ValueFormat { get; set; } = DataFormat.Default;
    }

    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class ProtoIgnoreAttribute : Attribute { }
    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public class ProtoSurrogateForAttribute : Attribute
    {
        public ProtoSurrogateForAttribute(Type type)
        {
            Type = type;
        }

        public Type Type { get; }
    }

    /// <summary>
    /// Defines the compatibiltiy level to use for an element
    /// </summary>
    [AttributeUsage(
        AttributeTargets.Assembly
            | AttributeTargets.Module
            | AttributeTargets.Class
            | AttributeTargets.Struct
            | AttributeTargets.Field
            | AttributeTargets.Property
    )]
    [ExcludeFromCodeCoverage]
    public sealed class CompatibilityLevelAttribute : Attribute
    {
        public CompatibilityLevelAttribute(CompatibilityLevel level)
        {
            Level = level;
        }

        /// <summary>
        /// The compatibiltiy level to use for this element
        /// </summary>
        public CompatibilityLevel Level { get; }
    }

    [AttributeUsage(
        AttributeTargets.Assembly
            | AttributeTargets.Module
            | AttributeTargets.Class
            | AttributeTargets.Struct
            | AttributeTargets.Field
            | AttributeTargets.Property
    )]
    [ExcludeFromCodeCoverage]
    public sealed class StringInternAttribute : Attribute { }
    /// <summary>
    /// Indicates the known-types to support for an individual
    /// message. This serializes each level in the hierarchy as
    /// a nested message to retain wire-compatibility with
    /// other protocol-buffer implementations.
    /// <param name="tag">The unique index (within the type) that will identify this data.</param>
    /// <param name="knownType">The additional type to serialize/deserialize.</param>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true, Inherited = false)]
    [ExcludeFromCodeCoverage]
    public sealed class ProtoIncludeAttribute : Attribute
    {
        public ProtoIncludeAttribute(uint tag, Type knownType)
        {
            Tag = tag;
            KnownType = knownType;
        }

        public uint Tag { get; }
        public Type KnownType { get; }
    }

    /// <summary>
    /// Specifies a parser type to use for serializing/deserializing the target type.
    /// <param name="parserType">The type that implements the parser logic for serialization/deserialization.</param>
    /// </summary>
    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class ProtoParserTypeAttribute : Attribute
    {
        public ProtoParserTypeAttribute(Type parserType)
        {
            ParserType = parserType;
        }

        public Type ParserType { get; }
    }

    /// <summary>
    /// Specifies the ProtoParser type to use for a given message type for serialization/deserialization.
    /// <param name="messageType">The message type to be serialized/deserialized.</param>
    /// <param name="parserType">The parser type for serialization/deserialization.</param>
    /// </summary>
    [ExcludeFromCodeCoverage]
    [AttributeUsage(
        AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct,
        AllowMultiple = true
    )]
    public sealed class ProtoParserTypeMapAttribute : Attribute
    {
        public ProtoParserTypeMapAttribute(Type messageType, Type parserType)
        {
            MessageType = messageType;
            ParserType = parserType;
        }

        public Type MessageType { get; }
        public Type ParserType { get; }
    }

    /// <summary>
    /// Specifies reader and writer types for a repeated collection.
    /// </summary>
    /// <remarks>
    /// The reader type must have a constructor accepting <c>IProtoReader&lt;TItem&gt;</c> and an item fixed size.
    /// The writer type must have a constructor accepting <c>IProtoWriter&lt;TItem&gt;</c>, the field tag, and an item fixed size.
    /// </remarks>
    [ExcludeFromCodeCoverage]
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class ProtoRepeatedParserTypeAttribute : Attribute
    {
        public ProtoRepeatedParserTypeAttribute(Type protoReaderType, Type protoWriterType)
        {
            ProtoReaderType = protoReaderType;
            ProtoWriterType = protoWriterType;
        }

        public Type ProtoReaderType { get; }
        public Type ProtoWriterType { get; }
    }

    /// <summary>
    /// Specifies reader and writer types for a repeated collection type.
    /// </summary>
    [ExcludeFromCodeCoverage]
    [AttributeUsage(
        AttributeTargets.Assembly | AttributeTargets.Module | AttributeTargets.Class | AttributeTargets.Struct,
        AllowMultiple = true
    )]
    public sealed class ProtoRepeatedParserTypeMapAttribute : Attribute
    {
        public ProtoRepeatedParserTypeMapAttribute(Type collectionType, Type protoReaderType, Type protoWriterType)
        {
            CollectionType = collectionType;
            ProtoReaderType = protoReaderType;
            ProtoWriterType = protoWriterType;
        }

        public Type CollectionType { get; }
        public Type ProtoReaderType { get; }
        public Type ProtoWriterType { get; }
    }
}

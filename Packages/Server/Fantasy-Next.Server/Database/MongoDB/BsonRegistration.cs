using System.Diagnostics.CodeAnalysis;
using Fantasy.Entitas;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace Fantasy.Database;

/// <summary>
/// 让 MongoDB.Bson 在 Native AOT 下拿得到它需要的序列化器。
/// MongoDB.Bson 默认是"用到时再用反射创建"：按类型上的特性或泛型定义找到序列化器类，再用 Activator 构造。
/// Native AOT 下这些构造函数会被裁剪掉，第一次用到就抛 MissingMethodException。这里用两种办法堵住：
///   能注册的：提前注册实例，它直接从表里取，不走反射。
///   不让注册的（BsonValue 的子类，只能走特性 + Activator）：用 DynamicDependency 告诉裁剪器保留构造函数。
/// </summary>
internal static class BsonRegistration
{
    // Bson 自己的值类型：命令、过滤条件、返回结果都是它们。
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonValueSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonDocumentSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonArraySerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonBinaryDataSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonBooleanSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonDateTimeSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonDecimal128Serializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonDoubleSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonInt32Serializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonInt64Serializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonNullSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonObjectIdSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonRegularExpressionSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonStringSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(BsonTimestampSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(RawBsonDocumentSerializer))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(RawBsonArraySerializer))]
    static BsonRegistration()
    {
        Register(EntityBsonSerializer.Instance);

        // 每次创建反序列化上下文都会取这两个"动态类型"的默认序列化器（BsonDefaults），哪怕后面根本用不到。
        var objectSerializer = new ObjectSerializer();
        Register(objectSerializer);
        Register(new EnumerableInterfaceImplementerSerializer<List<object>, object>(objectSerializer));
        Register(new ExpandoObjectSerializer());
    }

    private static void Register<T>(IBsonSerializer<T> serializer)
    {
        BsonSerializer.TryRegisterSerializer(typeof(T), serializer);
    }

    /// <summary>
    /// 确保注册已经完成。用到 Bson 的入口都先调用它。
    /// </summary>
    public static void Ensure()
    {
    }
}

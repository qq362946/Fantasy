using System;
using System.Collections.Generic;

namespace Fantasy.Entitas
{
    /// <summary>
    /// 每个实体类型一个：按运行时 <see cref="Type"/> 创建实体。
    /// 由源码生成器写出 <c>EntityFactory.Of&lt;T&gt;()</c>：T 在编译期就确定，所以不需要反射（IL2CPP 下也能用），也能走 T 自己的对象池。
    /// </summary>
    public abstract class EntityFactory
    {
        private static readonly Dictionary<Type, EntityFactory> ByType = new Dictionary<Type, EntityFactory>();

        internal readonly Type Type;
        internal readonly RuntimeTypeHandle TypeHandle;
        internal readonly string TypeName;

        /// <summary>
        /// 这个类型是否实现了 <see cref="IMultiComponent"/>。
        /// </summary>
        internal readonly bool IsMulti;

        // 每个类型只在第一次用到时算一次；之后实体身上直接带着工厂，运行中不再查询类型信息。
        private EntityFactory(Type type, bool isMulti)
        {
            Type = type;
            TypeHandle = type.TypeHandle;
            TypeName = type.FullName;
            IsMulti = isMulti;
        }

        internal abstract Entity Create(Scene scene, long id, bool isPool);

        internal static EntityFactory For<T>() where T : Entity, new() => Factory<T>.Instance;

        /// <summary>
        /// 由生成的注册器调用：登记实体类型，之后可以按运行时类型创建它。
        /// </summary>
        public static EntityFactory Of<T>() where T : Entity, new()
        {
            var factory = Factory<T>.Instance;
            Register(factory);
            return factory;
        }

        internal static void Register(EntityFactory factory) => ByType[factory.Type] = factory;

        internal static void Unregister(EntityFactory factory) => ByType.Remove(factory.Type);

        internal static EntityFactory Get(Type type)
        {
            if (ByType.TryGetValue(type, out var factory))
            {
                return factory;
            }

            throw new InvalidOperationException($"{type.FullName} is not a registered Entity type: it must be a non-abstract, non-generic class that inherits Entity, has a public parameterless constructor, and lives in an assembly built with the Fantasy.Entitas source generator.");
        }

        private sealed class Factory<T> : EntityFactory where T : Entity, new()
        {
            public static readonly Factory<T> Instance = new Factory<T>();

            private Factory() : base(typeof(T), typeof(IMultiComponent).IsAssignableFrom(typeof(T))) { }

            internal override Entity Create(Scene scene, long id, bool isPool) => Entity.CreateCore<T>(scene, id, isPool);
        }
    }
}

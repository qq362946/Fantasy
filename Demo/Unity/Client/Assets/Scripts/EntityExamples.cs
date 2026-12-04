using System;
using System.Collections.Generic;
using Fantasy.Entitas;

namespace Fantasy
{
    #region 示例用到的实体和系统

    // 实体只放数据：继承 Entity 就可以，不需要任何特性。
    // 逻辑写在"系统"里：继承 AwakeSystem<T> 等，并且在类上标 [Entity]，没标的系统不会执行。
    // 这个程序集旁边的 csc.rsp 定义了 FANTASY，所以源码生成器会为它生成注册代码，启动时自动注册，不用手写任何初始化。

    public sealed class Hero : Entity
    {
        public string Name;
        public int Level;
    }

    public sealed class HealthComponent : Entity
    {
        public int Hp;
        public int MaxHp;
    }

    public sealed class MoveComponent : Entity
    {
        public float Position;
        public float Velocity;
        // LateUpdate 里记下的位置：这一帧全部 Update 都跑完之后的结果（比如给相机跟随用）。
        public float SyncedPosition;
        public int FixedSteps;
    }

    /// <summary>
    /// 实现 IMultiComponent 的组件，同一个父实体下可以挂多个，各有自己的 Id。
    /// </summary>
    public sealed class BuffComponent : Entity, IMultiComponent
    {
        public string Effect;
    }

    /// <summary>
    /// 保存对另一个实体的引用时用 EntityReference：对方销毁后自动失效，不会拿到一个已经销毁（或被对象池复用）的实体。
    /// </summary>
    public sealed class TargetComponent : Entity
    {
        public EntityReference<Hero> Target;
    }

    /// <summary>
    /// 没有任何系统的实体也可以：只是一份数据。例子里把它挂在 Scene 上。
    /// </summary>
    public sealed class SettingsComponent : Entity
    {
        public string Language;
    }

    /// <summary>
    /// 实体创建完成后执行一次。组件的 Awake 执行时，它已经挂到父实体上了。
    /// </summary>
    [Entity]
    public sealed class HeroAwakeSystem : AwakeSystem<Hero>
    {
        protected override void Awake(Hero self)
        {
            self.Name = "无名";
            self.Level = 1;
            EntityExamples.Events.Add("Hero.Awake");
        }
    }

    [Entity]
    public sealed class HealthComponentAwakeSystem : AwakeSystem<HealthComponent>
    {
        protected override void Awake(HealthComponent self)
        {
            // 可以直接拿到父实体：血量上限跟着英雄等级走。
            self.MaxHp = 100 * self.GetParent<Hero>().Level;
            self.Hp = self.MaxHp;
        }
    }

    /// <summary>
    /// 实体存活期间每帧执行一次。真实项目里这里通常乘 Time.deltaTime，例子为了结果固定，每次走一个 Velocity。
    /// </summary>
    [Entity]
    public sealed class MoveComponentUpdateSystem : UpdateSystem<MoveComponent>
    {
        protected override void Update(MoveComponent self) => self.Position += self.Velocity;
    }

    /// <summary>
    /// 每帧在全部 Update 之后执行一次，对应 Unity 的 LateUpdate。
    /// </summary>
    [Entity]
    public sealed class MoveComponentLateUpdateSystem : LateUpdateSystem<MoveComponent>
    {
        protected override void LateUpdate(MoveComponent self) => self.SyncedPosition = self.Position;
    }

    /// <summary>
    /// 按固定时间步长执行，对应 Unity 的 FixedUpdate。
    /// </summary>
    [Entity]
    public sealed class MoveComponentFixedUpdateSystem : FixedUpdateSystem<MoveComponent>
    {
        protected override void FixedUpdate(MoveComponent self) => self.FixedSteps++;
    }

    /// <summary>
    /// 实体销毁时执行一次：它的组件此时已经销毁，但 Scene、Id、Parent 还在。
    /// 实体默认来自对象池，销毁后实例会被复用，所以要在这里把字段恢复成初始值。
    /// </summary>
    [Entity]
    public sealed class HeroDestroySystem : DestroySystem<Hero>
    {
        protected override void Destroy(Hero self)
        {
            self.Name = null;
            self.Level = 0;
            EntityExamples.Events.Add("Hero.Destroy");
        }
    }

    [Entity]
    public sealed class HealthComponentDestroySystem : DestroySystem<HealthComponent>
    {
        protected override void Destroy(HealthComponent self)
        {
            self.Hp = 0;
            self.MaxHp = 0;
            EntityExamples.Events.Add("HealthComponent.Destroy");
        }
    }

    [Entity]
    public sealed class MoveComponentDestroySystem : DestroySystem<MoveComponent>
    {
        protected override void Destroy(MoveComponent self)
        {
            self.Position = 0;
            self.Velocity = 0;
            self.SyncedPosition = 0;
            self.FixedSteps = 0;
        }
    }

    [Entity]
    public sealed class BuffComponentDestroySystem : DestroySystem<BuffComponent>
    {
        protected override void Destroy(BuffComponent self) => self.Effect = null;
    }

    [Entity]
    public sealed class TargetComponentDestroySystem : DestroySystem<TargetComponent>
    {
        protected override void Destroy(TargetComponent self) => self.Target.Clear();
    }

    #endregion

    /// <summary>
    /// 实体系统（com.fantasy.next.unity.entitas）的用法演示，不需要服务器，也不需要先调用 Client.Start。
    /// 每个例子演示一项功能，结果不符合预期时抛出异常，所以这些例子也被测试直接复用：
    /// EditMode 测试逐个运行它们，PlayMode 测试另外检查运行时的自动驱动。
    ///
    /// 最少要知道的三件事：
    ///   1. Scene 是实体的根，用 Scene.Create() 创建，可以有多个；Scene.Dispose() 销毁它下面的全部实体。
    ///   2. 实体用 Entity.Create&lt;T&gt;(scene) 创建，组件用 entity.AddComponent&lt;T&gt;() 创建；组件本身也是实体。
    ///   3. 运行时 Update / LateUpdate / FixedUpdate 由自动生成的 [Fantasy.Entitas] 物体驱动，不用自己调。
    ///      这里的例子为了结果固定，自己调用 scene.Update() 等方法来模拟一帧。
    /// </summary>
    public static class EntityExamples
    {
        public sealed class Example
        {
            public readonly string Name;
            public readonly string Description;
            public readonly Action<Scene> Run;

            public Example(string name, string description, Action<Scene> run)
            {
                Name = name;
                Description = description;
                Run = run;
            }

            public override string ToString() => Name;
        }

        public static readonly IReadOnlyList<Example> All = new[]
        {
            new Example("创建实体",
                "用 Entity.Create 在 Scene 里创建实体，AwakeSystem 随即执行；每个实体有 Id 和 RuntimeId。",
                CreateEntity),
            new Example("组件",
                "组件也是实体，挂在父实体上：添加、查找、移除，以及从组件里拿到父实体。",
                Components),
            new Example("同类型多个组件",
                "实现 IMultiComponent 的组件可以在同一个父实体下挂多个，用各自的 Id 区分。",
                MultiComponents),
            new Example("Update / LateUpdate / FixedUpdate",
                "三种每帧系统分别对应 Unity 的三个回调；实体销毁后不再执行。",
                UpdateSystems),
            new Example("销毁",
                "销毁实体时它的组件先销毁、DestroySystem 依次执行；实体回到对象池。",
                Destroy),
            new Example("实体引用",
                "用 EntityReference 保存对别的实体的引用：对方销毁后引用自动失效。",
                References),
            new Example("把组件换到另一个实体上",
                "已存在的实体可以从一个父实体取下来，挂到另一个父实体上，不会销毁重建。",
                MoveBetweenParents),
            new Example("Scene",
                "Scene 可以直接挂组件；多个 Scene 互不影响；销毁 Scene 会销毁它下面的全部实体。",
                Scenes),
            new Example("按运行时类型创建",
                "只有 Type 没有泛型参数时（比如按配置表创建）也能创建实体和组件，不使用反射。",
                CreateByType),
        };

        /// <summary>
        /// 每一步的输出。默认写到 Unity Console。
        /// </summary>
        public static Action<string> Output = UnityEngine.Debug.Log;

        /// <summary>
        /// Awake / Destroy 系统执行时记一笔，例子用它核对执行顺序。
        /// </summary>
        public static readonly List<string> Events = new List<string>();

        /// <summary>
        /// 运行一个例子：创建一个独立的 Scene，运行，最后销毁。失败时抛出异常。
        /// </summary>
        public static void Run(Example example)
        {
            Events.Clear();
            var scene = Scene.Create();

            try
            {
                example.Run(scene);
            }
            finally
            {
                scene.Dispose();
            }
        }

        private static void CreateEntity(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            Step($"创建 Hero：Name={hero.Name}，Level={hero.Level}（AwakeSystem 里设置的）");
            Expect("无名", hero.Name, "Awake 应当已经执行");
            Expect(scene, hero.Scene, "实体应当属于创建它的 Scene");

            // Id 用来在业务里标识实体，可以自己指定（比如服务器下发的角色 Id）。
            var withId = Entity.Create<Hero>(scene, 10001);
            Step($"指定 Id 创建：Id={withId.Id}");
            Expect(10001L, withId.Id, "应当使用指定的 Id");

            // RuntimeId 每次创建都不同，销毁后变成 0；可以用它在 Scene 里找回实体。
            Expect(hero, scene.GetEntity<Hero>(hero.RuntimeId), "应当能按 RuntimeId 找到实体");
            Expect(false, hero.RuntimeId == withId.RuntimeId, "两个实体的 RuntimeId 不同");
        }

        private static void Components(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            hero.Level = 3;

            var health = hero.AddComponent<HealthComponent>();
            Step($"添加 HealthComponent：Hp={health.Hp}/{health.MaxHp}（它的 Awake 里读了父实体的 Level）");
            Expect(300, health.MaxHp, "组件 Awake 时应当已经挂到父实体上");

            Expect(true, hero.HasComponent<HealthComponent>(), "HasComponent");
            Expect(health, hero.GetComponent<HealthComponent>(), "GetComponent 应当返回同一个实例");
            Expect(hero, health.GetParent<Hero>(), "GetParent 应当返回父实体");
            // 普通组件和父实体共用同一个 Id。
            Expect(hero.Id, health.Id, "组件的 Id 应当等于父实体的 Id");

            // 同一类型只能挂一个（再 AddComponent 会报错并返回 null）；不确定有没有时用 GetOrAddComponent。
            Expect(health, hero.GetOrAddComponent<HealthComponent>(), "已经有了就返回原来的");
            Expect(true, hero.GetComponent<MoveComponent>() == null, "没有的组件返回 null");

            hero.RemoveComponent<HealthComponent>();
            Step("移除 HealthComponent：组件被销毁");
            Expect(true, health.IsDisposed, "RemoveComponent 默认会销毁组件");
            Expect(false, hero.HasComponent<HealthComponent>(), "移除后应当查不到");
        }

        private static void MultiComponents(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            var poison = hero.AddComponent<BuffComponent>();
            poison.Effect = "中毒";
            var shield = hero.AddComponent<BuffComponent>();
            shield.Effect = "护盾";
            Step($"添加两个 BuffComponent：Id 分别是 {poison.Id} 和 {shield.Id}");

            Expect(false, poison.Id == shield.Id, "多实例组件各有自己的 Id");
            Expect(2, hero.MultiComponents.Count, "MultiComponents 里应当有两个");
            Expect(shield, hero.GetComponent<BuffComponent>(shield.Id), "按 Id 查找");

            hero.RemoveComponent<BuffComponent>(poison.Id);
            Step("按 Id 移除中毒");
            Expect(1, hero.MultiComponents.Count, "应当只剩一个");
            Expect(true, poison.IsDisposed, "被移除的应当已经销毁");
        }

        private static void UpdateSystems(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            // isPool: false：这个例子在销毁之后还要读它的字段。
            var move = hero.AddComponent<MoveComponent>(false);
            move.Velocity = 2;

            // 运行时这三个方法由 [Fantasy.Entitas] 物体在 Unity 的 Update / LateUpdate / FixedUpdate 里调用，这里手动模拟两帧。
            scene.Update();
            scene.Update();
            Step($"两次 Update 之后 Position={move.Position}");
            Expect(4f, move.Position, "UpdateSystem 每次 Update 执行一次");
            Expect(0f, move.SyncedPosition, "还没有 LateUpdate");

            scene.LateUpdate();
            Step($"LateUpdate 之后 SyncedPosition={move.SyncedPosition}");
            Expect(4f, move.SyncedPosition, "LateUpdateSystem 应当看到 Update 之后的位置");

            scene.FixedUpdate();
            Expect(1, move.FixedSteps, "FixedUpdateSystem 每次 FixedUpdate 执行一次");

            // 取下来但不销毁：组件仍然存活，系统照常执行。
            hero.RemoveComponent<MoveComponent>(false);
            scene.Update();
            Expect(6f, move.Position, "只是从父实体取下来的组件仍然在更新");

            move.Dispose();
            scene.FixedUpdate();
            Step("销毁之后不再执行");
            // DestroySystem 已经把 FixedSteps 清成 0；销毁后如果还在执行，这里会是 1。
            Expect(0, move.FixedSteps, "销毁后的实体不应当再执行任何系统");
        }

        private static void Destroy(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            var health = hero.AddComponent<HealthComponent>();
            var runtimeId = hero.RuntimeId;
            Events.Clear();

            hero.Dispose();
            Step($"销毁 Hero，执行顺序：{string.Join(" → ", Events)}");
            Expect("HealthComponent.Destroy → Hero.Destroy", string.Join(" → ", Events), "组件先于父实体销毁");
            Expect(true, hero.IsDisposed && health.IsDisposed, "父实体和组件都应当已经销毁");
            Expect(0L, hero.RuntimeId, "销毁后 RuntimeId 变成 0");
            Expect(true, scene.GetEntity(runtimeId) == null, "Scene 里应当已经找不到它");

            // 重复销毁没有影响。
            hero.Dispose();
            Expect(2, Events.Count, "重复 Dispose 不会再执行 DestroySystem");

            // 默认从对象池创建，销毁后实例会被下一次创建复用，所以销毁之后不要再使用旧的变量。
            // 确实需要一直持有的实体，创建时传 isPool: false。
            var pinned = Entity.Create<Hero>(scene, false);
            pinned.Dispose();
            Step("isPool: false 创建的实体销毁后不回对象池");
        }

        private static void References(Scene scene)
        {
            var hero = Entity.Create<Hero>(scene);
            var enemy = Entity.Create<Hero>(scene);
            enemy.Name = "史莱姆";

            var target = hero.AddComponent<TargetComponent>();
            // 实体可以直接赋给 EntityReference，也可以直接当实体用。
            target.Target = enemy;
            Hero current = target.Target;
            Step($"锁定目标：{current.Name}");
            Expect(enemy, current, "引用应当指向目标");

            enemy.Dispose();
            current = target.Target;
            Step("目标销毁后，引用取出来是 null");
            Expect(true, current == null, "目标销毁后引用应当失效");
            Expect(false, target.Target.IsValid, "IsValid 应当为 false");
        }

        private static void MoveBetweenParents(Scene scene)
        {
            var first = Entity.Create<Hero>(scene);
            var second = Entity.Create<Hero>(scene);
            var move = first.AddComponent<MoveComponent>();
            move.Position = 7;

            // AddComponent(已有的实体)：自动从原来的父实体上取下来。
            var moved = second.AddComponent(move);
            Step("把 MoveComponent 从第一个 Hero 换到第二个 Hero 上");
            Expect(true, moved, "应当成功");
            Expect(false, first.HasComponent<MoveComponent>(), "原来的父实体上应当没有了");
            Expect(move, second.GetComponent<MoveComponent>(), "新的父实体上应当是同一个实例");
            Expect(7f, move.Position, "数据原样保留");
            Expect(second, move.GetParent<Hero>(), "父实体应当是第二个 Hero");

            // 原来的父实体销毁不再影响它。
            first.Dispose();
            Expect(false, move.IsDisposed, "已经换走的组件不随原来的父实体销毁");
        }

        private static void Scenes(Scene scene)
        {
            // Scene 自己也可以挂组件：适合放全局只有一份的东西（比如各种管理器）。
            var settings = scene.AddComponent<SettingsComponent>();
            settings.Language = "zh-CN";
            Expect(settings, scene.GetComponent<SettingsComponent>(), "Scene 上的组件");
            // 组件里用 GetHost<Scene>() 拿到它所挂的 Scene（实体自己的 Scene 属性也是它）。
            Expect(scene, settings.GetHost<Scene>(), "GetHost 应当返回所挂的 Scene");

            // 可以随意创建多个 Scene，比如一个放大厅、一个放战斗；它们互不影响。
            var battle = Scene.Create();
            var hero = Entity.Create<Hero>(battle);
            var move = hero.AddComponent<MoveComponent>();
            move.Velocity = 1;

            scene.Update();
            Expect(0f, move.Position, "更新别的 Scene 不会带动这个 Scene 里的实体");
            battle.Update();
            Expect(1f, move.Position, "更新它自己的 Scene 才会执行");

            battle.Dispose();
            Step("销毁战斗 Scene：它下面的实体全部销毁");
            Expect(true, battle.IsDisposed && hero.IsDisposed && move.IsDisposed, "Scene 销毁时带走全部实体");
            Expect(false, settings.IsDisposed, "另一个 Scene 里的实体不受影响");
        }

        private static void CreateByType(Scene scene)
        {
            // 比如类型来自配置表。继承 Entity 的类都已经被生成器登记，所以这里不走反射，IL2CPP 下也能用。
            var type = typeof(Hero);
            var hero = (Hero)Entity.Create(scene, type);
            Step($"按 Type 创建 {type.Name}：Name={hero.Name}");
            Expect("无名", hero.Name, "按类型创建同样会执行 Awake");

            var component = hero.AddComponent(typeof(HealthComponent));
            Expect(true, component is HealthComponent, "按类型添加组件");
            Expect(component, hero.GetComponent(typeof(HealthComponent)), "按类型查找组件");
        }

        private static void Step(string text) => Output?.Invoke($"  {text}");

        private static void Expect<T>(T expected, T actual, string reason)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception($"{reason}。期望 {expected}，实际 {actual}");
            }
        }
    }
}

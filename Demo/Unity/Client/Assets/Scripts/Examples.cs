using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Fantasy.Handler;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy
{
    /// <summary>
    /// Fantasy 框架功能演示（Unity 版），和 Demo/DotNet/Client/Examples.cs 一一对应，最后多一个 Unity 主线程的例子。
    /// 每个例子演示一项功能：先输出它要演示什么，再逐步输出发送和收到的内容，最后核对结果。
    /// 结果不符合预期时抛出异常，记为失败，所以这些例子也被 PlayMode 测试直接复用。
    ///
    /// 服务器结构（见 Demo/Unity/Server/Fantasy.jsonc）：
    ///   Gate (1)：唯一对客户端开放的 Scene，客户端只连它。
    ///   Map  (2)、Map (4)：两个地图，客户端的漫游消息经 Gate 转发到这里。
    ///
    /// 和 DotNet 版的区别只在写法上：Unity 2022.3 是 C# 9 / .NET Standard 2.1，
    /// 没有 Task.WaitAsync、Channel、集合表达式，这里分别换成了 WithTimeout、PushQueue 和普通的 new。
    /// </summary>
    public static class Examples
    {
        public const string DefaultAddress = "127.0.0.1:20000";
        public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        public sealed class Example
        {
            public readonly string Name;
            public readonly string Description;
            public readonly Func<Session, Task> Run;

            public Example(string name, string description, Func<Session, Task> run)
            {
                Name = name;
                Description = description;
                Run = run;
            }

            public override string ToString() => Name;
        }

        public static readonly IReadOnlyList<Example> All = new[]
        {
            new Example("请求 / 响应",
                "客户端发 C2G_TestRequest，等待 Gate 回复 G2C_TestResponse。这是最常用的 RPC 调用。",
                RequestResponse),
            new Example("单向消息与各种字段类型",
                "发一条带全部字段类型（列表、数组、字典、嵌套对象、枚举键……）的 C2G_TestMessage，再让 Gate 说出它收到了什么，核对序列化有没有丢数据。",
                MessageAllFields),
            new Example("枚举字段",
                "发一条带枚举字段的 C2G_TestEnumMessage，核对枚举值原样到达。",
                EnumMessage),
            new Example("服务器主动推送",
                "让 Gate 主动推一条 G2C_TestEmptyMessage 给客户端，客户端的消息处理器和 session.On 监听都收到它。",
                ServerPush),
            new Example("服务器内部通信 Gate → Map",
                "Gate 用 Scene.PeerMessenger 给 Map 发一条单向消息，再发一个请求并拿到 Map 的回复，转交给客户端。",
                PeerToMap),
            new Example("没有漫游路由时发漫游消息",
                "还没让 Gate 打开到 Map 的路由，就直接发漫游请求 C2M_TestRoamingRequest，应当收到错误码而不是卡住。",
                RoamingWithoutRoute),
            new Example("漫游请求",
                "Gate 为这个连接打开到 Map 2 的漫游路由；之后客户端发 C2M_ 开头的消息，Gate 自动转发给 Map 上的 Terminus。",
                RoamingRequest),
            new Example("漫游单向消息与 Map 推送",
                "发漫游单向消息 C2M_TestRoamingMessage；Map 收到后用 Terminus.SendToClient 推 M2C_TestRoamingPushMessage 回客户端。",
                RoamingMessage),
            new Example("传送：Map 2 → Map 4",
                "让 Terminus 从 Map 2 传送到 Map 4。传送后客户端什么都不用改，照常发漫游消息，消息自动到达 Map 4。",
                Transfer),
            new Example("传送过程中发消息",
                "传送进行中 Gate 会暂停这条路由。这时发出的消息先在 Gate 排队，传送完成后按顺序发往新的 Map 4，一条都不丢。",
                SendDuringTransfer),
            new Example("Unity：await 之后就在主线程",
                "Fantasy 在 Unity 里没有后台线程：RPC 的结果、推送的消息处理器都在主线程上执行，可以直接操作 GameObject，不需要切回主线程。",
                UnityMainThread),
        };

        /// <summary>
        /// 每一步的输出。Demo 界面和测试各自设置；默认写到 Unity Console。
        /// </summary>
        public static Action<string> Output = UnityEngine.Debug.Log;

        private static int _mainThreadId;

        /// <summary>
        /// 等本程序集的协议和消息处理器注册完成，在 Client.Start 之后调用。
        /// Fantasy.Demo 已经在菜单 Fantasy → 程序集注册 里注册（Assets/Fantasy/Resources/FantasySettings.asset），
        /// Client.Start 时会自动执行生成的 Fantasy_Demo_AssemblyInitializer，不需要手动调用。
        /// </summary>
        public static Task Initialize()
        {
            _mainThreadId = Environment.CurrentManagedThreadId;
            return Client.Initialized;
        }

        /// <summary>
        /// 运行一个例子：建立独立的连接，运行，最后断开。失败时抛出异常。
        /// </summary>
        public static async Task Run(Example example, string address = DefaultAddress)
        {
            Step($"连接 Gate {address}");
            var session = await Session.Connect(address, NetworkProtocolType.TCP);

            try
            {
                await WithTimeout(example.Run(session));
            }
            finally
            {
                // 断开连接。Gate 上为它打开的漫游路由也会随之关闭。
                session.Dispose();
            }
        }

        /// <summary>
        /// 代替 .NET 6 的 Task.WaitAsync：超时没完成就抛 TimeoutException。
        /// </summary>
        public static async Task WithTimeout(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Timeout)) != task)
            {
                throw new TimeoutException($"{Timeout.TotalSeconds} 秒内没有完成（期待的消息没有收到）");
            }

            await task;
        }

        #region 基础消息

        private static async Task RequestResponse(Session session)
        {
            Step("→ 发送请求 C2G_TestRequest，Tag = \"echo:你好 Fantasy\"");
            // 生成的扩展方法：session.协议名(字段...)，请求会等待并返回响应。用完响应调用 Dispose 归还对象池，这里用 using。
            using var response = await session.C2G_TestRequest("echo:你好 Fantasy");
            Step($"← 收到响应 G2C_TestResponse，Tag = \"{response.Tag}\"");
            Expect("你好 Fantasy", response.Tag, "Gate 应原样返回参数");
        }

        private static async Task MessageAllFields(Session session)
        {
            Step("→ 发送单向消息 C2G_TestMessage（单向消息没有回复）");
            session.C2G_TestMessage(
                tag: "hello",
                ids: new[] { 1, 2, 3 },
                names: new List<string> { "a", "b" },
                scores: new[] { 1.5f, 2.25f },
                data: new byte[] { 7, 8, 9 },
                model: Model("m"),
                models: new[] { Model("m1"), Model("m2") },
                attributes: new Dictionary<int, int> { [1] = 10, [2] = 20 },
                friendss: new Dictionary<int, TestModel> { [5] = Model("f5") },
                equipments: new Dictionary<PlayerState, long> { [PlayerState.Online] = 100, [PlayerState.Busy] = 200 },
                position: 3.5f);

            // 同一个连接上的消息按发送顺序处理，所以这个请求到达 Gate 时，上面那条消息已经处理完了。
            Step("→ 发送请求 \"result:message\"，让 Gate 说出它收到的每个字段");
            using var response = await session.C2G_TestRequest("result:message");
            Step($"← Gate 收到的内容：{response.Tag}");

            var expected = string.Join(";",
                "tag=hello", "ids=1,2,3", "names=a,b", "scores=1.5,2.25", "data=7,8,9", "model=m", "models=m1,m2",
                "attributes=1:10,2:20", "friends=5:f5", "equipments=Online:100,Busy:200",
                $"position={3.5f.ToString(CultureInfo.InvariantCulture)}");
            Expect(expected, response.Tag, "每个字段都应与发送的值一致");
        }

        private static async Task EnumMessage(Session session)
        {
            Step("→ 发送 C2G_TestEnumMessage：Code = InvalidParameter，Message = \"hi\"，State = Away");
            session.C2G_TestEnumMessage(ErrorCodeEnum.InvalidParameter, "hi", PlayerState.Away);

            Step("→ 发送请求 \"result:enum\"，让 Gate 说出它收到了什么");
            using var response = await session.C2G_TestRequest("result:enum");
            Step($"← Gate 收到的内容：{response.Tag}");
            Expect("InvalidParameter|hi|Away", response.Tag, "枚举值应原样到达");
        }

        private static async Task ServerPush(Session session)
        {
            var push = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            G2C_TestEmptyMessageHandler.Waiter = push;
            // 同一条推送也可以用 session.On 监听，不用写处理器类；两种方式可以同时存在。
            var listened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<Session, G2C_TestEmptyMessage> listener = (s, message) => listened.TrySetResult(true);
            session.On(listener);

            Step("→ 发送请求 \"push\"，Gate 会先推一条消息，再回复");
            using var response = await session.C2G_TestRequest("push");
            Step($"← 收到响应，Tag = \"{response.Tag}\"");

            await push.Task;
            Step("← 消息处理器 G2C_TestEmptyMessageHandler 收到了推送 G2C_TestEmptyMessage");

            // 例子整体有超时保护，监听没被调用时会以 TimeoutException 失败。
            await listened.Task;
            session.Off(listener);
            Step("← session.On 注册的监听也收到了同一条推送");
        }

        private static async Task PeerToMap(Session session)
        {
            Step("→ 发送请求 \"peer:ping\"，Gate 收到后去问 Map");
            using var response = await session.C2G_TestRequest("peer:ping");
            Step($"← 收到 Map 经 Gate 转回的回复：\"{response.Tag}\"");
            Expect("Map:ping", response.Tag, "回复应来自 Map");
        }

        #endregion

        #region 漫游

        private static async Task RoamingWithoutRoute(Session session)
        {
            Step("→ 不打开路由，直接发送漫游请求 C2M_TestRoamingRequest");
            using var response = await session.C2M_TestRoamingRequest("没有路由");
            Step($"← 收到响应，ErrorCode = {response.ErrorCode}");

            if (response.ErrorCode == 0)
            {
                throw new Exception("没有打开路由，漫游请求却返回了成功");
            }

            Step("  返回了错误码，符合预期");
        }

        private static async Task RoamingRequest(Session session)
        {
            var roamingId = await OpenRoaming(session);

            Step("→ 发送漫游请求 C2M_TestRoamingRequest，Tag = \"ping\"");
            using var response = await session.C2M_TestRoamingRequest("ping");
            var (sceneId, id, tag) = ParseRoamingTag(response.Tag);
            Step($"← 收到 Map {sceneId} 的回复：RoamingId = {id}，Tag = \"{tag}\"");

            Expect(0u, response.ErrorCode, "漫游请求应成功");
            Expect("2", sceneId, "路由打开在 Map 2，请求应由 Map 2 处理");
            Expect(roamingId, id, "请求应落在 Gate 为这个连接打开的 Terminus 上");
        }

        private static async Task RoamingMessage(Session session)
        {
            var roamingId = await OpenRoaming(session);
            M2C_TestRoamingPushMessageHandler.Received.Clear();

            Step("→ 发送漫游单向消息 C2M_TestRoamingMessage");
            session.C2M_TestRoamingMessage();

            var push = await M2C_TestRoamingPushMessageHandler.Received.Next();
            var (sceneId, id) = Split2(push);
            Step($"← 收到 Map {sceneId} 推来的 M2C_TestRoamingPushMessage，RoamingId = {id}");
            Expect(roamingId, id, "推送应来自这个连接的 Terminus");
        }

        private static async Task Transfer(Session session)
        {
            await OpenRoaming(session);
            await ExpectRoamingOn(session, "2", "传送前");

            Step("→ 发送漫游请求 \"transfer\"，Map 2 收到后调用 Terminus.Transfer 传送到 Map 4");
            using (var response = await session.C2M_TestRoamingRequest("transfer"))
            {
                Step($"← 传送完成：{response.Tag}，ErrorCode = {response.ErrorCode}");
                Expect(0u, response.ErrorCode, "传送应成功");
            }

            // 客户端完全不用知道传送发生了：还是照常发 C2M_ 消息，Gate 已经把路由指向 Map 4。
            await ExpectRoamingOn(session, "4", "传送后");

            M2C_TestRoamingPushMessageHandler.Received.Clear();
            Step("→ 传送后发送漫游单向消息 C2M_TestRoamingMessage");
            session.C2M_TestRoamingMessage();
            var (sceneId, _) = Split2(await M2C_TestRoamingPushMessageHandler.Received.Next());
            Step($"← 收到 Map {sceneId} 的推送");
            Expect("4", sceneId, "传送后的单向消息应到达 Map 4");
        }

        private static async Task SendDuringTransfer(Session session)
        {
            await OpenRoaming(session);
            M2C_TestRoamingPushMessageHandler.Received.Clear();

            // 不 await：请求发出后先去做别的事，传送结束时再取结果。
            Step("→ 发送漫游请求 \"transfer\"，不等待结果");
            var transfer = session.C2M_TestRoamingRequest("transfer");

            // Map 2 在 OnTransferOut 里先推"传送开始"，再花 1 秒收尾。收到这条推送时，Gate 已经暂停了路由。
            var notice = await M2C_TestRoamingPushMessageHandler.Received.Next();
            Step($"← 收到 Map 推送：\"{notice}\"，此时 Gate 已暂停路由，传送还要约 1 秒");
            Expect("传送开始", notice, "应先收到传送开始的通知");

            Step("→ 传送进行中，连续发送 3 个漫游请求和 1 条漫游单向消息（它们会在 Gate 排队）");
            var completed = new List<string>();
            var requests = new[] { "排队1", "排队2", "排队3" }
                .Select(tag => Track(session.C2M_TestRoamingRequest(tag), completed))
                .ToArray();
            session.C2M_TestRoamingMessage();

            using (var response = await transfer)
            {
                Step($"← 传送完成：{response.Tag}，ErrorCode = {response.ErrorCode}");
                Expect(0u, response.ErrorCode, "传送应成功");
            }

            var results = await Task.WhenAll(requests);
            foreach (var result in results)
            {
                var (sceneId, _, tag) = ParseRoamingTag(result);
                Step($"← \"{tag}\" 由 Map {sceneId} 处理");
                Expect("4", sceneId, $"\"{tag}\" 是传送中发出的，应排队后送到新的 Map 4");
            }

            Step($"  回复到达顺序：{string.Join(" → ", completed)}");
            Expect("排队1,排队2,排队3", string.Join(",", completed), "排队的消息应按发送顺序处理");

            var (pushScene, _) = Split2(await M2C_TestRoamingPushMessageHandler.Received.Next());
            Step($"← 传送中发出的单向消息由 Map {pushScene} 处理");
            Expect("4", pushScene, "传送中发出的单向消息也应送到 Map 4");
        }

        /// <summary>
        /// 让 Gate 为这个连接绑定漫游并打开到 Map 2 的路由，返回 RoamingId。
        /// 真实项目里通常在登录成功后由服务器自己完成，这里为了演示由客户端发命令触发。
        /// </summary>
        private static async FTask<string> OpenRoaming(Session session)
        {
            Step("→ 发送请求 \"roaming-open\"，让 Gate 打开到 Map 2 的漫游路由");
            using var response = await session.C2G_TestRequest("roaming-open");
            Expect(0u, response.ErrorCode, "打开路由应成功");
            Step($"← 路由已打开，RoamingId = {response.Tag}");
            return response.Tag;
        }

        /// <summary>
        /// 发一个漫游请求，核对它由哪个 Map 处理。
        /// </summary>
        private static async FTask ExpectRoamingOn(Session session, string expectedSceneId, string when)
        {
            Step($"→ {when}发送漫游请求 \"where\"");
            using var response = await session.C2M_TestRoamingRequest("where");
            var (sceneId, _, _) = ParseRoamingTag(response.Tag);
            Step($"← 由 Map {sceneId} 处理");
            Expect(expectedSceneId, sceneId, $"{when}请求应由 Map {expectedSceneId} 处理");
        }

        /// <summary>
        /// 等请求完成，按完成的先后把 Tag 记到 completed 里，用来核对顺序。
        /// </summary>
        private static async Task<string> Track(FTask<M2C_TestRoamingResponse> request, List<string> completed)
        {
            using var response = await request;
            Expect(0u, response.ErrorCode, "排队的请求应成功");
            completed.Add(ParseRoamingTag(response.Tag).Tag);
            return response.Tag;
        }

        /// <summary>
        /// Map 的漫游回复格式为 "Map 编号|RoamingId|Tag"。
        /// </summary>
        private static (string SceneId, string RoamingId, string Tag) ParseRoamingTag(string text)
        {
            var parts = text.Split(new[] { '|' }, 3);
            return parts.Length == 3 ? (parts[0], parts[1], parts[2]) : throw new Exception($"无法解析漫游回复 \"{text}\"");
        }

        private static (string, string) Split2(string text)
        {
            var parts = text.Split(new[] { '|' }, 2);
            return parts.Length == 2 ? (parts[0], parts[1]) : throw new Exception($"无法解析推送 \"{text}\"");
        }

        #endregion

        #region Unity

        private static async Task UnityMainThread(Session session)
        {
            var frame = UnityEngine.Time.frameCount;
            Step($"  当前在主线程（线程 {Environment.CurrentManagedThreadId}），第 {frame} 帧");

            Step("→ 发送请求 \"echo:main-thread\" 并等待回复");
            using (var response = await session.C2G_TestRequest("echo:main-thread"))
            {
                Step($"← 收到回复，现在是线程 {Environment.CurrentManagedThreadId}，第 {UnityEngine.Time.frameCount} 帧");
                Expect(_mainThreadId, Environment.CurrentManagedThreadId, "await 之后应仍在主线程");
            }

            // 回复在之后某一帧的 FantasyRuntime.Update 里处理，所以帧号变大了。
            if (UnityEngine.Time.frameCount <= frame)
            {
                throw new Exception("回复应在之后的帧里处理");
            }

            Step("→ 直接在 await 之后创建并销毁一个 GameObject（后台线程上这样做会抛异常）");
            var go = new UnityEngine.GameObject("Fantasy Demo Probe");
            UnityEngine.Object.Destroy(go);

            var push = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            G2C_TestEmptyMessageHandler.Waiter = push;
            Step("→ 发送请求 \"push\"，看推送的消息处理器在哪个线程执行");
            using (await session.C2G_TestRequest("push"))
            {
            }

            await push.Task;
            Step($"← 消息处理器在线程 {G2C_TestEmptyMessageHandler.LastThreadId}、第 {G2C_TestEmptyMessageHandler.LastFrame} 帧执行");
            Expect(_mainThreadId, G2C_TestEmptyMessageHandler.LastThreadId, "消息处理器应在主线程执行");
        }

        #endregion

        private static void Step(string text) => Output?.Invoke($"  {text}");

        private static TestModel Model(string tag)
        {
            var model = TestModel.Create();
            model.Tag = tag;
            return model;
        }

        private static void Expect<T>(T expected, T actual, string reason)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception($"{reason}。期望 {expected}，实际 {actual}");
            }
        }
    }
}

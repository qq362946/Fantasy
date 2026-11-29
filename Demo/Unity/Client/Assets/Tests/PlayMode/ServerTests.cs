using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fantasy.Network;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Fantasy.Tests.TestHelpers;

namespace Fantasy.Tests
{
    /// <summary>
    /// 需要 Demo 服务器的测试：先启动 Demo/Unity/Server，再运行。连不上服务器时这些测试标记为忽略，而不是失败。
    /// 包括 Examples 里的全部例子（和 DotNet 客户端跑的是同一套），以及几个 Unity 下特有的情况。
    /// </summary>
    public class ServerTests
    {
        private const string Address = Examples.DefaultAddress;
        private bool _serverAvailable;

        public static IEnumerable<string> ExampleNames => Examples.All.Select((e, i) => $"{i + 1:00} {e.Name}");

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Client.Start();
            Examples.Output = Debug.Log;
            yield return Wait(Examples.Initialize());

            var probe = Session.Connect(Address, NetworkProtocolType.TCP);
            LogAssert.ignoreFailingMessages = true;
            yield return new WaitUntil(() => probe.IsCompleted);
            LogAssert.ignoreFailingMessages = false;

            _serverAvailable = probe.Status == TaskStatus.RanToCompletion;
            if (_serverAvailable)
            {
                probe.Result.Dispose();
            }
        }

        [TearDown]
        public void TearDown()
        {
            Client.Close();
        }

        private void RequireServer()
        {
            if (!_serverAvailable)
            {
                Assert.Ignore($"连不上 {Address}，先启动 Demo/Unity/Server 再运行这些测试。");
            }
        }

        private static IEnumerator Connect(Action<Session> onConnected, int heartbeatInterval = 2000, int heartbeatTimeout = 8000)
        {
            var connect = Session.Connect(Address, NetworkProtocolType.TCP, 5000, heartbeatInterval, heartbeatTimeout);
            yield return Wait(connect);
            onConnected(connect.Result);
        }

        [UnityTest]
        public IEnumerator Example([ValueSource(nameof(ExampleNames))] string name)
        {
            RequireServer();
            var example = Examples.All[int.Parse(name.Substring(0, 2)) - 1];
            yield return Wait(Examples.Run(example, Address), Examples.Timeout.TotalSeconds + 5);
        }

        /// <summary>
        /// 心跳计时器由 FantasyRuntime.Update 驱动。空闲超过服务器的超时时间（8 秒）后连接仍然可用，说明心跳一直在按帧发送。
        /// </summary>
        [UnityTest]
        public IEnumerator Heartbeat_KeepsIdleConnectionAlive()
        {
            RequireServer();
            Session session = null;
            yield return Connect(s => session = s);

            yield return new WaitForSecondsRealtime(10);
            Assert.IsFalse(session.IsDisposed, "空闲 10 秒后连接不应断开");

            var echo = Echo(session, "still-alive");
            yield return Wait(echo);
            Assert.AreEqual("still-alive", echo.Result);
            session.Dispose();
        }

        /// <summary>
        /// 没有心跳时服务器会因为空闲把连接断开，客户端收到 Disconnected。用来对照上面的测试。
        /// </summary>
        [UnityTest]
        public IEnumerator WithoutHeartbeat_ServerDropsIdleConnection()
        {
            RequireServer();
            Session session = null;
            yield return Connect(s => session = s, heartbeatInterval: 0, heartbeatTimeout: 0);

            var reason = (SessionDisconnectReason?)null;
            session.Disconnected += (_, r) => reason = r;

            var deadline = Time.realtimeSinceStartup + 15;
            yield return new WaitUntil(() => reason != null || Time.realtimeSinceStartup > deadline);

            Assert.IsNotNull(reason, "没有心跳，服务器应在空闲超时后断开连接");
            Assert.AreNotEqual(SessionDisconnectReason.Local, reason.Value);
        }

        /// <summary>
        /// 退出播放模式时会调用 Client.Close：所有连接立即断开，Disconnected 以 Local 原因触发，不用等下一帧。
        /// </summary>
        [UnityTest]
        public IEnumerator ClientClose_DisconnectsEverySession_Immediately()
        {
            RequireServer();
            var sessions = new List<Session>();
            yield return Connect(sessions.Add);
            yield return Connect(sessions.Add);

            var reasons = new List<SessionDisconnectReason>();
            foreach (var session in sessions)
            {
                session.Disconnected += (_, r) => reasons.Add(r);
            }

            Client.Close();

            Assert.IsTrue(sessions.All(s => s.IsDisposed));
            CollectionAssert.AreEqual(new[] { SessionDisconnectReason.Local, SessionDisconnectReason.Local }, reasons);
        }

        /// <summary>
        /// 连接断开时，还在等回复的 RPC 立即失败，而不是一直挂着。
        /// </summary>
        [UnityTest]
        public IEnumerator PendingCall_FailsWhenSessionIsDisposed()
        {
            RequireServer();
            Session session = null;
            yield return Connect(s => session = s);

            var pending = Echo(session, "never");
            session.Dispose();

            Exception error = null;
            yield return WaitFailure(pending, e => error = e, 5);
            Assert.IsInstanceOf<ObjectDisposedException>(error);
        }

        private static async Task<string> Echo(Session session, string text)
        {
            using var response = await session.C2G_TestRequest($"echo:{text}");
            return response.Tag;
        }
    }
}

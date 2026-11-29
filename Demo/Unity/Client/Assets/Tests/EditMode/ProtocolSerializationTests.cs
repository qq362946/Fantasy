using System.Collections.Generic;
using System.IO;
using LightProto;
using NUnit.Framework;

namespace Fantasy.Tests
{
    /// <summary>
    /// 不需要服务器的离线检查：导出的协议在 Unity（C# 9 / .NET Standard 2.1、生成器显式传 ProtoReader / ProtoWriter）下
    /// 能正确序列化，生成的对象池代码在 Dispose 时清理字段并归还。
    /// </summary>
    public class ProtocolSerializationTests
    {
        private static T RoundTrip<T>(T message, IProtoWriter<T> writer, IProtoReader<T> reader)
        {
            using var stream = new MemoryStream();
            Serializer.Serialize(stream, message, writer);
            return Serializer.Deserialize(stream.ToArray(), reader);
        }

        private static TestModel Model(string tag)
        {
            var model = TestModel.Create();
            model.Tag = tag;
            return model;
        }

        [Test]
        public void AllFieldTypes_SurviveRoundTrip()
        {
            var message = C2G_TestMessage.Create();
            message.Tag = "hello";
            message.Ids.AddRange(new[] { 1, 2, 3 });
            message.Names = new List<string> { "a", "b" };
            message.Scores = new[] { 1.5f, 2.25f };
            message.Data = new byte[] { 7, 8, 9 };
            message.Model = Model("m");
            message.Models.Add(Model("m1"));
            message.Models.Add(Model("m2"));
            message.Attributes[1] = 10;
            message.Attributes[2] = 20;
            message.Friendss[5] = Model("f5");
            message.Equipments[PlayerState.Online] = 100;
            message.Equipments[PlayerState.Busy] = 200;
            message.Position = 3.5f;

            var copy = RoundTrip(message, C2G_TestMessage.ProtoWriter, C2G_TestMessage.ProtoReader);

            Assert.AreEqual("hello", copy.Tag);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, copy.Ids);
            CollectionAssert.AreEqual(new[] { "a", "b" }, copy.Names);
            CollectionAssert.AreEqual(new[] { 1.5f, 2.25f }, copy.Scores);
            CollectionAssert.AreEqual(new byte[] { 7, 8, 9 }, copy.Data);
            Assert.AreEqual("m", copy.Model.Tag);
            CollectionAssert.AreEqual(new[] { "m1", "m2" }, copy.Models.ConvertAll(m => m.Tag));
            CollectionAssert.AreEquivalent(new Dictionary<int, int> { [1] = 10, [2] = 20 }, copy.Attributes);
            Assert.AreEqual("f5", copy.Friendss[5].Tag);
            CollectionAssert.AreEquivalent(new Dictionary<PlayerState, long> { [PlayerState.Online] = 100, [PlayerState.Busy] = 200 }, copy.Equipments);
            Assert.AreEqual(3.5f, copy.Position);

            message.Dispose();
        }

        [Test]
        public void EnumFields_SurviveRoundTrip()
        {
            var message = C2G_TestEnumMessage.Create();
            message.Code = ErrorCodeEnum.InvalidParameter;
            message.Message = "hi";
            message.State = PlayerState.Away;

            var copy = RoundTrip(message, C2G_TestEnumMessage.ProtoWriter, C2G_TestEnumMessage.ProtoReader);

            Assert.AreEqual(ErrorCodeEnum.InvalidParameter, copy.Code);
            Assert.AreEqual("hi", copy.Message);
            Assert.AreEqual(PlayerState.Away, copy.State);

            message.Dispose();
        }

        [Test]
        public void EmptyMessage_SurvivesRoundTrip()
        {
            var message = C2G_TestEmptyMessage.Create();
            Assert.IsNotNull(RoundTrip(message, C2G_TestEmptyMessage.ProtoWriter, C2G_TestEmptyMessage.ProtoReader));
            message.Dispose();
        }

        [Test]
        public void Dispose_ClearsFields_AndReturnsToPool()
        {
            var message = C2G_TestMessage.Create();
            message.Tag = "used";
            message.Ids.Add(42);
            message.Attributes[1] = 1;

            message.Dispose();
            Assert.IsFalse(message.IsRented, "Dispose 后应归还到对象池");

            // 对象池是当前线程上的后进先出栈，刚归还的实例会被马上再租出来。
            var again = C2G_TestMessage.Create();
            Assert.AreSame(message, again);
            Assert.IsNull(again.Tag);
            Assert.IsEmpty(again.Ids);
            Assert.IsEmpty(again.Attributes);

            // 重复 Dispose 不会把同一个对象两次放进池里。
            again.Dispose();
            again.Dispose();
            Assert.AreNotSame(C2G_TestMessage.Create(), C2G_TestMessage.Create());
        }
    }
}

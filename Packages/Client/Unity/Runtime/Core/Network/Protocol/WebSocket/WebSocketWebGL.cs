#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;
// ReSharper disable CheckNamespace

namespace Fantasy.Network
{
    /// <summary>
    /// 浏览器 WebSocket 的桥接，对应 Plugins/WebGL/FantasyWebSocket.jslib。
    /// 浏览器只有一个线程，jslib 的回调都在主线程上执行。
    /// </summary>
    internal static class WebSocketWebGL
    {
        private delegate void OpenCallback(int socketId);
        private delegate void MessageCallback(int socketId, IntPtr data, int length);
        private delegate void CloseCallback(int socketId, int code);

        [DllImport("__Internal")]
        private static extern void FantasyWebSocketInit(OpenCallback onOpen, MessageCallback onMessage, CloseCallback onClose);

        [DllImport("__Internal")]
        private static extern int FantasyWebSocketConnect(string url);

        [DllImport("__Internal")]
        private static extern int FantasyWebSocketSend(int socketId, byte[] data, int length);

        [DllImport("__Internal")]
        private static extern void FantasyWebSocketClose(int socketId);

        private static bool _initialized;
        private static readonly Dictionary<int, WebSocketClientNetwork> Networks = new Dictionary<int, WebSocketClientNetwork>();

        /// <summary>
        /// 创建浏览器 WebSocket 并开始连接。返回连接编号，小于等于 0 表示浏览器拒绝创建。
        /// </summary>
        public static int Connect(string url, WebSocketClientNetwork network)
        {
            if (!_initialized)
            {
                FantasyWebSocketInit(OnOpen, OnMessage, OnClose);
                _initialized = true;
            }

            var socketId = FantasyWebSocketConnect(url);

            if (socketId > 0)
            {
                Networks.Add(socketId, network);
            }

            return socketId;
        }

        public static bool Send(int socketId, byte[] data, int length)
        {
            return FantasyWebSocketSend(socketId, data, length) == 0;
        }

        /// <summary>
        /// 主动关闭。之后这个连接的回调都不会再到达 C#。
        /// </summary>
        public static void Close(int socketId)
        {
            Networks.Remove(socketId);
            FantasyWebSocketClose(socketId);
        }

        // 异常不能抛回 JavaScript，否则会中断浏览器的事件处理，所以每个回调都自己接住。

        [MonoPInvokeCallback(typeof(OpenCallback))]
        private static void OnOpen(int socketId)
        {
            try
            {
                if (Networks.TryGetValue(socketId, out var network))
                {
                    network.OnWebGLOpen();
                }
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }

        [MonoPInvokeCallback(typeof(MessageCallback))]
        private static void OnMessage(int socketId, IntPtr data, int length)
        {
            try
            {
                if (Networks.TryGetValue(socketId, out var network))
                {
                    network.OnWebGLMessage(data, length);
                }
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }

        [MonoPInvokeCallback(typeof(CloseCallback))]
        private static void OnClose(int socketId, int code)
        {
            try
            {
                if (Networks.Remove(socketId, out var network))
                {
                    network.OnWebGLClose(code);
                }
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }
}
#endif

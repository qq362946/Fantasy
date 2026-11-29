// Fantasy 的浏览器 WebSocket 桥接，C# 端见 Runtime/Core/Network/Protocol/WebSocket/WebSocketWebGL.cs。
// 只做 Fantasy 用得到的部分：连接、发送二进制、关闭，以及打开、收到消息、关闭三个回调。
var FantasyWebSocketLibrary =
{
    $fantasyWebSocket:
    {
        instances: {},
        lastId: 0,
        onOpen: 0,
        onMessage: 0,
        onClose: 0
    },

    FantasyWebSocketInit: function (onOpen, onMessage, onClose)
    {
        fantasyWebSocket.onOpen = onOpen;
        fantasyWebSocket.onMessage = onMessage;
        fantasyWebSocket.onClose = onClose;
    },

    // 返回连接编号；地址无效或者 https 页面里用 ws:// 时浏览器会直接抛异常，这时返回 -1。
    FantasyWebSocketConnect: function (urlPtr)
    {
        var ws;

        try
        {
            ws = new WebSocket(UTF8ToString(urlPtr));
        }
        catch (e)
        {
            console.error("[Fantasy WebSocket]", e);
            return -1;
        }

        var id = ++fantasyWebSocket.lastId;
        // 收到的二进制直接是 ArrayBuffer，不用再从 Blob 异步读取。
        ws.binaryType = "arraybuffer";
        fantasyWebSocket.instances[id] = ws;

        ws.onopen = function ()
        {
            {{{ makeDynCall('vi', 'fantasyWebSocket.onOpen') }}}(id);
        };

        ws.onmessage = function (ev)
        {
            // 长度 -1 告诉 C# 收到的是文本消息。
            if (!(ev.data instanceof ArrayBuffer))
            {
                {{{ makeDynCall('viii', 'fantasyWebSocket.onMessage') }}}(id, 0, -1);
                return;
            }

            var array = new Uint8Array(ev.data);
            var buffer = _malloc(array.length);
            HEAPU8.set(array, buffer);

            try
            {
                {{{ makeDynCall('viii', 'fantasyWebSocket.onMessage') }}}(id, buffer, array.length);
            }
            finally
            {
                _free(buffer);
            }
        };

        // 连接失败时浏览器先触发 onerror 再触发 onclose，所以只处理 onclose。
        ws.onclose = function (ev)
        {
            delete fantasyWebSocket.instances[id];
            {{{ makeDynCall('vii', 'fantasyWebSocket.onClose') }}}(id, ev.code);
        };

        return id;
    },

    FantasyWebSocketSend: function (id, bufferPtr, length)
    {
        var ws = fantasyWebSocket.instances[id];

        if (!ws || ws.readyState !== 1)
        {
            return -1;
        }

        // slice 会复制一份，之后 C# 可以立刻复用这块内存。
        ws.send(HEAPU8.slice(bufferPtr, bufferPtr + length));
        return 0;
    },

    // C# 主动关闭：之后这个连接的事件都不再回调 C#。
    FantasyWebSocketClose: function (id)
    {
        var ws = fantasyWebSocket.instances[id];

        if (!ws)
        {
            return;
        }

        delete fantasyWebSocket.instances[id];
        ws.onopen = null;
        ws.onmessage = null;
        ws.onclose = null;
        ws.close(1000);
    }
};

autoAddDeps(FantasyWebSocketLibrary, "$fantasyWebSocket");
mergeInto(LibraryManager.library, FantasyWebSocketLibrary);

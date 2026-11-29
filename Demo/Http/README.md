# Fantasy 框架演示（HTTP）

一个只有 HTTP 服务的服务器，演示怎样在 Fantasy 里写 Web 接口（ASP.NET Core 控制器）。
用浏览器或 curl 就能访问，不需要客户端工程。

## 运行

```bash
cd Server && dotnet run
```

然后在另一个终端里：

```bash
curl http://127.0.0.1:20001/api/demo/hello
curl -X POST http://127.0.0.1:20001/api/demo/echo -H "Content-Type: application/json" -d '{"Text":"你好","Repeat":2}'
curl "http://127.0.0.1:20001/api/demo/wait?ms=300"
```

## 文件

| 文件 | 作用 |
|------|------|
| `Server/Fantasy.jsonc` | 一个 Web Scene，`"outer": { "protocol": "HTTP", "port": 20001 }` 让它用 HTTP 对外开放 |
| `Server/Controllers/DemoController.cs` | 三个接口：`hello` 返回对象（JSON），`echo` 接收 JSON 请求体并校验参数，`wait` 用 Scene 的定时器等待 |
| `Server/WebHttpLifecycle.cs` | Web Scene 的 HTTP 配置（`HttpLifecycle`）：注册服务、添加中间件，这里开启了 CORS |

## 要点

- 控制器放在注册到框架的程序集里就会被自动发现，热重载后也会跟着更新；构造函数可以注入所属的 `Scene`。
- Action 都在 Scene 线程上执行，可以直接访问 Scene 的组件、定时器和实体，`await` 之后也还在 Scene 线程上。
- JSON 字段名保持 PascalCase；控制器里没捕获的异常返回 500，并写到 Fantasy 的日志里。
- 每种 Scene 最多一个 `HttpLifecycle`（`[Collectible("Web")]`），中间件的顺序就是在 `OnConfigureApplication` 里添加的顺序；只在启动时执行一次，改了要重启服务器。
- 要从 Web 调用别的 Scene（`scene.Messenger.Call`），要在内网协议的定义里标注 Web 这种 Scene，否则 Web 认不出对方的回复，调用会马上失败并说明原因。

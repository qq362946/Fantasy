using Fantasy.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace Fantasy;

/// <summary>
/// HTTP 示例的控制器（Web Scene，端口见 Fantasy.jsonc）。
/// 控制器放在注册到框架的程序集里就会被自动发现，热重载后也会跟着更新；构造函数可以注入所属的 Scene。
/// Action 都在 Scene 线程上执行，可以直接访问 Scene 的组件、定时器和实体，await 之后也还在 Scene 线程上。
///
/// 试一试：
///   curl http://127.0.0.1:20001/api/demo/hello
///   curl -X POST http://127.0.0.1:20001/api/demo/echo -H "Content-Type: application/json" -d '{"Text":"你好","Repeat":2}'
///   curl "http://127.0.0.1:20001/api/demo/wait?ms=300"
/// </summary>
[ApiController]
[Route("api/demo")]
public sealed class DemoController(Scene scene) : ControllerBase
{
    /// <summary>
    /// GET：返回一个对象，框架按 JSON 输出，字段名保持 PascalCase。
    /// </summary>
    [HttpGet("hello")]
    public object Hello()
    {
        return new { Message = "你好，这里是 Fantasy 的 HTTP 服务", scene.SceneType, scene.SceneConfigId };
    }

    public sealed class EchoRequest
    {
        public string Text { get; set; }
        public int Repeat { get; set; } = 1;
    }

    /// <summary>
    /// POST：请求体是 JSON，自动绑定到 EchoRequest。参数不对时返回 400。
    /// </summary>
    [HttpPost("echo")]
    public IActionResult Echo([FromBody] EchoRequest request)
    {
        if (string.IsNullOrEmpty(request.Text) || request.Repeat is < 1 or > 10)
        {
            return BadRequest("Text 不能为空，Repeat 在 1 到 10 之间");
        }

        return Ok(new { Text = string.Concat(Enumerable.Repeat(request.Text, request.Repeat)) });
    }

    /// <summary>
    /// GET：在 Action 里用 Scene 的定时器等待。await 之后仍在 Scene 线程上，可以接着访问 Scene 的数据。
    /// 要访问别的 Scene（比如 Map），用 scene.PeerMessenger.Call；对应的协议要在协议定义里标注 Web 这种 Scene，否则收不到回复。
    /// </summary>
    [HttpGet("wait")]
    public async FTask<IActionResult> Wait(int ms = 500)
    {
        if (ms is < 0 or > 5000)
        {
            return BadRequest("ms 在 0 到 5000 之间");
        }

        var start = Environment.TickCount64;
        await scene.WaitAsync(ms);
        return Ok(new { Waited = Environment.TickCount64 - start, OnSceneThread = System.Threading.SynchronizationContext.Current == scene.Context });
    }
}

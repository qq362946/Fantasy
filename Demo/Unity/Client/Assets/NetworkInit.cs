using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Fantasy;
using UnityEngine;

/// <summary>
/// Fantasy 网络演示入口（挂在 Assets/Scenes/NetworkExamples 场景里）。实体系统的演示在另一个场景 EntityExamples 里，入口是 EntityInit。
/// 启动客户端，注册生成的协议，然后运行 Examples 里的例子；屏幕上可以单独运行某个例子，并看到每一步的输出。
/// 用法：先启动 Demo/Unity/Server，再在 Unity 里进入播放模式。
/// </summary>
public class NetworkInit : MonoBehaviour
{
    private enum State { Waiting, Running, Passed, Failed }

    [SerializeField] private string address = Examples.DefaultAddress;
    [SerializeField] private bool runAllOnStart = true;
    // WebGL 没有系统字体可以补字，中文要用这里指定的字体（在 Inspector 里拖进来）。
    [SerializeField] private Font font;

    private readonly List<State> _states = new List<State>();
    private readonly List<string> _log = new List<string>();
    private Task _initialize;
    private bool _running;
    private Vector2 _logScroll;
    private Vector2 _listScroll;

    private async void Start()
    {
        Client.Start();
        Examples.Output = Write;

        for (var i = 0; i < Examples.All.Count; i++)
        {
            _states.Add(State.Waiting);
        }

        Write($"{FantasyRuntime.VERSION} 演示，共 {Examples.All.Count} 个例子。服务器：{address}");
        _initialize = Examples.Initialize();

        if (runAllOnStart)
        {
            await RunAll();
        }
    }

    private async Task RunAll()
    {
        var failed = 0;

        for (var i = 0; i < Examples.All.Count; i++)
        {
            if (!await RunOne(i))
            {
                failed++;
            }
        }

        Write("");
        Write(failed == 0 ? "全部例子通过。" : $"有 {failed} 个例子失败。");
    }

    private async Task<bool> RunOne(int index)
    {
        var example = Examples.All[index];
        _running = true;
        _states[index] = State.Running;
        Write("");
        Write($"━━━━ 例子 {index + 1}：{example.Name} ━━━━");
        Write($"说明：{example.Description}");

        try
        {
            await _initialize;
            await Examples.Run(example, address);
            _states[index] = State.Passed;
            Write("结果：✔ 通过");
            return true;
        }
        catch (Exception e)
        {
            _states[index] = State.Failed;
            Write($"结果：✘ 失败，{e.Message}");
            return false;
        }
        finally
        {
            _running = false;
        }
    }

    private void Write(string line)
    {
        _log.Add(line);
        _logScroll.y = float.MaxValue;

        if (line.Length > 0)
        {
            Debug.Log(line);
        }
    }

    #region 界面

    private GUIStyle _wrap;

    private void OnGUI()
    {
        if (font != null)
        {
            GUI.skin.font = font;
        }

        // 按 720p 设计，高分屏上等比放大。
        var scale = Mathf.Max(1f, Screen.height / 720f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        var width = Screen.width / scale;
        var height = Screen.height / scale;
        _wrap ??= new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };

        GUILayout.BeginArea(new Rect(10, 10, width - 20, height - 20));
        GUILayout.Label($"<b>{FantasyRuntime.VERSION}</b>  ·  服务器 {address}", _wrap);

        GUI.enabled = !_running;
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("运行全部例子", GUILayout.Width(140)))
        {
            ResetStates();
            _ = RunAll();
        }

        if (GUILayout.Button("清空输出", GUILayout.Width(100)))
        {
            _log.Clear();
        }

        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();

        // 左侧：例子列表，点击单独运行。
        _listScroll = GUILayout.BeginScrollView(_listScroll, GUI.skin.box, GUILayout.Width(Mathf.Min(320, width * 0.4f)));
        for (var i = 0; i < Examples.All.Count; i++)
        {
            if (GUILayout.Button($"{Mark(_states[i])}  {i + 1}. {Examples.All[i].Name}", GUI.skin.button))
            {
                var index = i;
                _ = RunOne(index);
            }
        }

        GUILayout.EndScrollView();
        GUI.enabled = true;

        // 右侧：输出。
        _logScroll = GUILayout.BeginScrollView(_logScroll, GUI.skin.box);
        var text = new StringBuilder();
        foreach (var line in _log)
        {
            text.AppendLine(Colorize(line));
        }

        GUILayout.Label(text.ToString(), _wrap);
        GUILayout.EndScrollView();

        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void ResetStates()
    {
        for (var i = 0; i < _states.Count; i++)
        {
            _states[i] = State.Waiting;
        }
    }

    private static string Mark(State state)
    {
        switch (state)
        {
            case State.Running: return "…";
            case State.Passed: return "✔";
            case State.Failed: return "✘";
            default: return "·";
        }
    }

    private static string Colorize(string line)
    {
        if (line.StartsWith("结果：✔") || line.StartsWith("全部例子通过"))
        {
            return $"<color=#5fd38d>{line}</color>";
        }

        if (line.StartsWith("结果：✘") || line.StartsWith("有 "))
        {
            return $"<color=#f26b6b>{line}</color>";
        }

        return line.StartsWith("━━━━") ? $"<b>{line}</b>" : line;
    }

    #endregion
}
